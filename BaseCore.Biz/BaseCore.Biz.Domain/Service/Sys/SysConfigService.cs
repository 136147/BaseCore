using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// SysConfig服务
    /// </summary>
    public class SysConfigService : BaseServiceT<SysConfig, SysConfigSaveDto, SysConfigOutDto, SysConfigSearchDto>, ISysConfigService
    {
        public SysConfigService()
        {

        }

        /// <summary>
        /// 获取列表
        /// 原实现是一个空的占位方法（直接返回空集合），导致界面“系统配置”永远 0 条。
        /// 这里交回基类：基类会带租户范围、软删除过滤与分页条件。
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public override async Task<List<SysConfigOutDto>> GetListAsync(SysConfigSearchDto data, bool withTenant = true)
        {
            return await base.GetListAsync(data, withTenant);
        }

        /// <summary>
        /// 新增前的业务处理：
        /// 1. 编码必填、去空格；
        /// 2. 未删除的同编码记录直接拒绝（给明确文案，而不是抛数据库唯一约束原文）；
        /// 3. 同编码记录如果是“软删除”留下的，SQL 唯一索引仍占着该编码，这里直接把这行恢复并回填，
        ///    避免出现 “23505: duplicate key value violates unique constraint index_sys_config_code”。
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysConfigSaveDto data)
        {
            data.Code = data.Code?.Trim();
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return (false, "配置编码不能为空！");
            }

            var code = data.Code;
            var alive = await Db.Queryable<SysConfig>()
                .NotDel()
                .Where(x => x.Code == code)
                .AnyAsync();

            if (alive)
            {
                return (false, $"配置编码 {code} 已存在！");
            }

            var removed = await Db.Queryable<SysConfig>()
                .Where(x => x.Code == code && x.IsDeleted)
                .OrderBy(x => x.Id, OrderByType.Desc)
                .FirstAsync();

            if (removed is not null)
            {
                removed.IsDeleted = false;
                removed.Name = string.IsNullOrWhiteSpace(data.Name) ? removed.Name : data.Name;
                removed.Value = data.Value ?? removed.Value;
                removed.IsEnabled = data.IsEnabled;
                if (string.IsNullOrWhiteSpace(removed.TenantId))
                {
                    removed.TenantId = HttpContextHelper.TenantId;
                }

                await DbNow.Updateable(removed).ExecuteCommandAsync();

                return (false, $"配置编码 {code} 曾被删除（仍占用唯一索引），已自动恢复该记录，请刷新列表后编辑。");
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                data.Name = code;
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改前的业务处理：编码唯一性校验（排除自身），避免改出重复编码直接撞数据库唯一索引
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysConfigSaveDto data)
        {
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return (true, string.Empty);
            }

            var code = data.Code.Trim();
            var duplicated = await Db.Queryable<SysConfig>()
                .NotDel()
                .Where(x => x.Id != data.Id && x.Code == code)
                .AnyAsync();

            return duplicated ? (false, $"配置编码 {code} 已存在！") : (true, string.Empty);
        }

    }

    public interface ISysConfigService : IBaseServiceT<SysConfig, SysConfigSaveDto, SysConfigOutDto, SysConfigSearchDto>
    {
    }


}
