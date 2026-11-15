using BaseCore.DBCore.Model;
using Furion.DependencyInjection;
using Mapster;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 应用配置服务 — 前端服务（内部/外部）的增删改查
    /// </summary>
    /// <remarks>
    /// 规则：
    /// <list type="number">
    /// <item>Code 必填、去空格，租户内唯一（菜单表用 AppCode 引用它）；</item>
    /// <item>内部前端地址是相对前缀（可空 = 当前站点），外部前端必须是 http(s) 绝对地址；</item>
    /// <item>默认应用（local）不允许删除，也不允许被删除它的时候菜单还挂着引用；</item>
    /// <item>任意应用只要还有菜单引用（AppCode 命中），就不允许删除，避免菜单打开变成空白。</item>
    /// </list>
    /// </remarks>
    [Injection(Proxy = typeof(DlsTranProxy))]
    public class SysAppService : BaseServiceT<SysApp, SysAppSaveDto, SysAppOutDto, SysAppSearchDto>, ISysAppService
    {
        /// <summary>
        /// 新增前校验
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysAppSaveDto data)
        {
            var error = Normalize(data);
            if (error is not null)
            {
                return (false, error);
            }

            var exists = await Db.Queryable<SysApp>()
                .Where(x => x.Code == data.Code)
                .WithTenant()
                .NotDel()
                .AnyAsync();

            return exists ? (false, $"应用编码 {data.Code} 已存在！") : (true, string.Empty);
        }

        /// <summary>
        /// 修改前校验
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysAppSaveDto data)
        {
            var old = await Db.Queryable<SysApp>().NotDel().WithTenant().Where(x => x.Id == data.Id).FirstAsync();
            if (old is null)
            {
                return (false, "应用配置不存在或已删除！");
            }

            // 修改是「整行更新」：请求里没带编码/名称时沿用旧值（编码本来也不允许被置空）
            if (string.IsNullOrWhiteSpace(data.Code))
            {
                data.Code = old.Code;
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                data.Name = old.Name;
            }

            if (old.IsDefault && !string.Equals(old.Code, data.Code, StringComparison.Ordinal))
            {
                return (false, "默认应用不允许修改编码！");
            }

            var error = Normalize(data);
            if (error is not null)
            {
                return (false, error);
            }

            var duplicated = await Db.Queryable<SysApp>()
                .NotDel()
                .WithTenant()
                .AnyAsync(x => x.Id != data.Id && x.Code == data.Code);

            if (duplicated)
            {
                return (false, $"应用编码 {data.Code} 已存在！");
            }

            // 编码被改掉时，已引用它的菜单会失效，直接拦住
            if (!string.Equals(old.Code, data.Code, StringComparison.Ordinal))
            {
                var usedByMenu = await Db.Queryable<SysMenu>().NotDel().AnyAsync(x => x.AppCode == old.Code)
                    || await Db.Queryable<PlatMenu>().NotDel().AnyAsync(x => x.AppCode == old.Code);
                if (usedByMenu)
                {
                    return (false, $"应用 {old.Code} 已被菜单引用，不允许修改编码！");
                }
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改：布尔列显式回写
        /// </summary>
        /// <remarks>
        /// 基类是补丁语义（<c>IgnoreColumns(ignoreAllNullColumns: true, ignoreAllDefaultValue: true)</c>），
        /// 于是「把 isEnabled 改成 false」「把 isDefault 改成 false」这类更新会被当成“没填”而丢掉 ——
        /// 禁用应用永远禁不掉。这里对这两列做显式 SetColumns：
        /// 前端应用配置页是整行提交（表单带全字段），所以不会被误关。
        /// </remarks>
        public override async Task<bool> UpdAsync(SysAppSaveDto data)
        {
            var result = await base.UpdAsync(data);

            await DbNow.Updateable<SysApp>()
                .SetColumns(x => x.IsEnabled == data.IsEnabled)
                .SetColumns(x => x.IsDefault == data.IsDefault)
                .Where(x => x.Id == data.Id)
                .ExecuteCommandAsync();

            return result;
        }

        /// <summary>
        /// 删除前校验：默认应用、被菜单引用的应用都不允许删
        /// </summary>
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var apps = await Db.Queryable<SysApp>().NotDel().WithTenant().In(x => x.Id, ids).ToListAsync();
            if (apps.Count == 0)
            {
                return (false, "应用配置不存在或已删除！");
            }

            var defaults = apps.Where(x => x.IsDefault).Select(x => x.Code).ToList();
            if (defaults.Count > 0)
            {
                return (false, $"默认应用（{string.Join(",", defaults)}）不允许删除！");
            }

            var codes = apps.Select(x => x.Code ?? string.Empty).Where(x => x.Length > 0).ToList();
            var usedCodes = new List<string>();

            if (codes.Count > 0)
            {
                usedCodes = await Db.Queryable<SysMenu>().NotDel().In(x => x.AppCode, codes).Select(x => x.AppCode ?? string.Empty).ToListAsync();
                usedCodes.AddRange(await Db.Queryable<PlatMenu>().NotDel().In(x => x.AppCode, codes).Select(x => x.AppCode ?? string.Empty).ToListAsync());
            }

            if (usedCodes.Count > 0)
            {
                return (false, $"应用（{string.Join(",", usedCodes.Distinct())}）已被菜单引用，请先调整菜单的所属应用！");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 规范化并校验字段
        /// </summary>
        private static string? Normalize(SysAppSaveDto data)
        {
            data.Code = data.Code?.Trim().ToLowerInvariant();
            data.Name = data.Name?.Trim();
            data.Url = data.Url?.Trim();
            data.HomePath = data.HomePath?.Trim();
            data.Description = data.Description?.Trim();

            if (!string.IsNullOrEmpty(data.HomePath))
            {
                // 主页路径会拼在「应用地址」后面当 302/跳转目标（登录页只带应用编码，落点由这里决定），
                // 所以只接受站内相对路径：拒绝 http:// 绝对地址、//evil.com、/\evil.com 与反斜杠。
                if (!data.HomePath.StartsWith('/')
                    || data.HomePath.StartsWith("//", StringComparison.Ordinal)
                    || data.HomePath.StartsWith("/\\", StringComparison.Ordinal))
                {
                    return "主页路径必须是站内相对路径（以 / 开头，如 /print、/jobs）！";
                }

                if (data.HomePath.Contains("://", StringComparison.Ordinal)
                    || data.HomePath.Contains('\\')
                    || data.HomePath.Contains('\r')
                    || data.HomePath.Contains('\n'))
                {
                    return "主页路径不能是完整网址，也不能包含反斜杠或换行！";
                }

                if (data.HomePath.Length > 300)
                {
                    return "主页路径最长 300 个字符！";
                }
            }

            if (string.IsNullOrWhiteSpace(data.Code))
            {
                return "应用编码不能为空！";
            }

            if (data.Code.Length > 20)
            {
                return "应用编码最长 20 个字符！";
            }

            if (!Regex.IsMatch(data.Code, "^[a-z0-9][a-z0-9_\\-]*$"))
            {
                return "应用编码只能是小写字母、数字、下划线或中划线，且以字母/数字开头！";
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                data.Name = data.Code;
            }

            if (data.AppType == SysAppTypeEnum.External)
            {
                if (string.IsNullOrWhiteSpace(data.Url))
                {
                    return "外部前端必须填写应用地址（http:// 或 https:// 开头的绝对地址）！";
                }

                if (!Uri.TryCreate(data.Url, UriKind.Absolute, out var uri)
                    || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
                {
                    return "外部前端的应用地址必须是 http:// 或 https:// 开头的绝对地址！";
                }
            }
            else if (!string.IsNullOrWhiteSpace(data.Url)
                     && !data.Url.StartsWith('/'))
            {
                return "内部前端的应用地址是相对前缀，必须以 / 开头（留空表示当前站点）！";
            }

            return null;
        }
    }

    /// <summary>
    /// 应用配置服务接口
    /// </summary>
    public interface ISysAppService : IBaseServiceT<SysApp, SysAppSaveDto, SysAppOutDto, SysAppSearchDto>
    {
    }
}
