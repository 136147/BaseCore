using BaseCore.DBCore.Model;
using BaseCore.Redis;
using BaseCore.Redis.Domain;
using Furion;
using Furion.FriendlyException;
using Mapster;
using Microsoft.AspNetCore.Components;
using SqlSugar;
using StackExchange.Redis;
using System;
using System.Collections.Generic;
using System.Text;
using Yitter.IdGenerator;
using Furion.DependencyInjection;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// SysNumberRule服务 — 流水号规则管理 + 分布式流水号生成
    /// </summary>
    [Injection(Proxy = typeof(DlsTranProxy))]
    public class SysNumberRuleService(SequenceService SequenceService): BaseServiceT<SysNumberRule, SysNumberRuleSaveDto, SysNumberRuleOutDto, SysNumberRuleSearchDto>, ISysNumberRuleService
    {

        protected override async Task<(bool, string)> AddCheckBefore(SysNumberRuleSaveDto data)
        {
            var exists = await Db.Queryable<SysNumberRule>()
                .Where(x => x.Code == data.Code)
                .WithTenant()
                .NotDel()
                .AnyAsync();

            if (exists)
            {
                return (false, $"规则编码 {data.Code} 已存在！");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 根据规则编码生成流水号（分布式并发安全）
        ///
        /// 并发保障：
        ///   - 外层：[DlsTranLock("NumberGen:{ruleCode}:{TenantId}")] 按 编号+租户 串行化请求
        ///   - 内层：Redis Lua 脚本原子执行 INCRBY + EXPIRE
        ///   - 溢出校验：SequenceDigit 范围检查，超出提示用户修改规则
        ///   - 不依赖 SysNumberLog 获取序号，SysNumberLog 仅作审计日志
        ///
        /// Key 设计（按重置类型分区）：
        ///   Daily:   number:seq:{tenant}:{code}:{yyyyMMdd}
        ///   Monthly: number:seq:{tenant}:{code}:{yyyyMM}
        ///   Yearly:  number:seq:{tenant}:{code}:{yyyy}
        ///   None:    number:seq:{tenant}:{code}
        /// </summary>
        /// <param name="code">规则编码</param>
        /// <param name="count">生成数量，默认1</param>
        /// <returns>生成的流水号列表</returns>
        [DlsTranLock(key: "NumberDls服务内部:{data.Code}:{TenantId}", Tran = true, Wait = true)]
        public async Task<NumberSequenceOutDto> GenerateAsync(NumberSequenceReqDto data)
        {
            var result = new NumberSequenceOutDto();
            var count = data.Count;
            var code = data.Code;
            if (data.Count < 1)
            {
                throw Oops.Oh("生成数量必须大于0！");
            }

            // 1. 查询规则
            var rule = await Db.Queryable<SysNumberRule>()
                .Where(x => x.Code == data.Code)
                .NotDel()
                .WithTenant()
                .IsActived()
                .FirstAsync();

            if (rule == null)
            {
                throw Oops.Oh($"流水号规则 {code} 不存在！");
            }

            var now = Db.GetDate();
            var tenantId = HttpContextHelper.TenantId;

            // 2. 构建 Redis Key（按重置类型决定日期粒度）
            var datePart = GetDatePart(now, rule.ResetType, rule.DateFormat ?? "yyyyMMdd");
            var redisKey = $"number:seq:{tenantId}:{code}:{datePart}";

            // 3. 溢出校验：当前序号 + 生成数量是否超过 SequenceDigit 允许的最大值
            var maxSeq = (long)Math.Pow(10, rule.SequenceDigit) - 1;
            var redisValue = await SequenceService.GetStringAsync(redisKey);
            var currentRaw = (long)redisValue.ToDecimalN();
            var projectedEnd = currentRaw + count + rule.StartSequence - 1;
            if (projectedEnd > maxSeq)
            {
                throw Oops.Oh(
                    $"流水号超出范围！当前序号 {currentRaw + rule.StartSequence - 1}，" +
                    $"本次请求 {count} 个，预计到达 {projectedEnd}，" +
                    $"最大允许 {maxSeq}。请修改规则 （流水号位数）或 （重置类型）！");
            }

            // 4. Lua 脚本原子执行 INCRBY + EXPIRE
            var endSeqRaw = await SequenceService.IncrWithExpireAsync(redisKey, count, GetTtlSeconds(rule.ResetType));

            // 5. 计算实际序号（考虑 StartSequence 偏移）
            // rawEndSeq 是纯 INCRBY 结果（从1开始），需加上 StartSequence-1 的偏移
            var startSeq = endSeqRaw - count + rule.StartSequence;

            // 6. 构建流水号列表
            var dateStr = now.ToString(rule.DateFormat ?? "yyyyMMdd");
            var prefix = $"{rule.Prefix}{dateStr}{rule.Suffix}";
            var numbers = new List<string>(count);
            for (var i = 0; i < count; i++)
            {
                numbers.Add($"{prefix}{(startSeq + i).ToString().PadLeft(rule.SequenceDigit, '0')}");
            }

            var lastNumber = numbers[^1];

            // 7. 记录审计日志到 SysNumberLog
            var logEntity = new SysNumberLog
            {
                Id = YitIdHelper.NextId(),
                RuleCode = code,
                StartNumber = numbers[0],
                EndNumber = lastNumber,
                Nums = count,
                CreatedId = UserContextService.UserId,
                TenantId = tenantId,
            };
            await DbNow.Insertable(logEntity).ExecuteCommandAsync();

            // 8. 回写规则表（LastNumber + NowSeq，用于展示和 Redis 故障时的降级恢复）
            await DbNow.Updateable<SysNumberRule>()
                .SetColumns(x => new SysNumberRule
                {
                    LastNumber = lastNumber,
                    NowSeq = (int)endSeqRaw,
                })
                .Where(x => x.Code == code)
                .ExecuteCommandAsync();

            result.Code = code;
            result.Count = count;
            result.StartSeq = startSeq;
            result.StartNumber = numbers[0];
            result.EndNumber = lastNumber;
            result.Numbers = numbers;

            return result;
        }

        /// <summary>
        /// 根据重置类型获取 Redis Key 中的日期部分
        /// </summary>
        private static string GetDatePart(DateTime now, ResetTypeEnum resetType, string dateFormat)
        {
            return resetType switch
            {
                ResetTypeEnum.Daily => now.ToString("yyyyMMdd"),
                ResetTypeEnum.Monthly => now.ToString("yyyyMM"),
                ResetTypeEnum.Yearly => now.ToString("yyyy"),
                _ => dateFormat  // None: 永不重置，使用固定后缀
            };
        }

        /// <summary>
        /// Redis Key 的 TTL（秒），略大于重置周期，留缓冲防时区偏差
        /// </summary>
        private static int GetTtlSeconds(ResetTypeEnum resetType)
        {
            return resetType switch
            {
                ResetTypeEnum.Daily => 172800,       // 2 天
                ResetTypeEnum.Monthly => 2764800,    // 32 天
                ResetTypeEnum.Yearly => 31708800,    // 367 天
                _ => 0                               // 不过期
            };
        }
    }

    /// <summary>
    /// 流水号服务
    /// </summary>
    public interface ISysNumberRuleService  : IBaseServiceT<SysNumberRule, SysNumberRuleSaveDto, SysNumberRuleOutDto, SysNumberRuleSearchDto>
    {
        [DlsTranLock(key: "NumberDls:{data.Code}:{TenantId}", Tran = true)]
        Task<NumberSequenceOutDto> GenerateAsync(NumberSequenceReqDto data);
        // 其他需要对外暴露的方法也可以在此声明
    }

}
