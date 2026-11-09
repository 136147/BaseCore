using SqlSugar;
using System;
using System.Threading.Tasks;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 后台界面「查询设置」：网格上方那组快捷查询控件的用户配置
    /// </summary>
    /// <remarks>
    /// 与 <see cref="UiGridController"/>（列设置）分开：
    /// - 列设置管表格本身（列顺序/显隐/列宽/排序）和表头下那排「搜索行」；
    /// - 本控制器管网格上方那组快捷查询控件（显示哪几个、整组要不要显示）。
    /// 存自己的表 SYS_USER_QUERY_PREF，任何页面按 PageKey 各存一份，互不覆盖。
    /// 动作名写成 Pref / SavePref（不带 Get/List/Add/Upd/Del 前缀），因此只要求登录、不额外要权限码。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "界面查询设置", Description = "后台界面网格上方快捷查询控件的用户配置")]
    public class UiQueryPrefController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>
        /// 读取当前登录用户在该页面的快捷查询配置
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<UiQueryPrefData> Pref(UiQueryPrefRequest request)
        {
            var result = new UiQueryPrefData { PageKey = request?.PageKey ?? string.Empty };
            var userId = HttpContextHelper.UserId;
            if (userId <= 0 || string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return result;
            }

            var pref = await Db.Queryable<SysUserQueryPref>()
                .Where(x => !x.IsDeleted && x.UserId == userId && x.PageKey == request!.PageKey.Trim())
                .FirstAsync();

            if (pref is null)
            {
                return result;
            }

            result.Found = true;
            result.QueryJson = pref.QueryJson;
            return result;
        }

        /// <summary>
        /// 保存当前登录用户在该页面的快捷查询配置（按 用户 + 页面 唯一，存在则覆盖）
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SavePref(UiQueryPrefSave request)
        {
            var userId = HttpContextHelper.UserId;
            if (userId <= 0 || string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return false;
            }

            var pageKey = request!.PageKey.Trim();
            var now = DateTime.Now;
            var tenantId = string.IsNullOrWhiteSpace(HttpContextHelper.TenantId) ? "PLATFORM" : HttpContextHelper.TenantId;

            var existing = await Db.Queryable<SysUserQueryPref>()
                .Where(x => !x.IsDeleted && x.UserId == userId && x.PageKey == pageKey)
                .FirstAsync();

            if (existing is null)
            {
                // 直接 Insertable 不经过 BaseServiceT.InitAdd，雪花号必须自己赋
                var entity = new SysUserQueryPref
                {
                    Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                    UserId = userId,
                    PageKey = pageKey,
                    QueryJson = request.QueryJson,
                    TenantId = tenantId,
                    CreatedId = userId,
                    CreatedTime = now,
                    IsEnabled = true
                };

                return await Db.Insertable(entity).ExecuteCommandAsync() > 0;
            }

            existing.QueryJson = request.QueryJson;
            existing.UpdatedId = userId;
            existing.UpdatedTime = now;

            return await Db.Updateable(existing).ExecuteCommandAsync() > 0;
        }
    }
}
