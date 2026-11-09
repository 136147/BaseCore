
using BaseCore.DBCore.Model.Base;

using Furion;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Security.Claims;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 查询扩展
    /// </summary>
    public static class QueryableBaseOutExtensions
    {
        #region 查询用户扩展

        /// <summary>
        /// 包含用户信息
        /// </summary>
        public static ISugarQueryable<T> AddUser<T>(this ISugarQueryable<T> query)
            where T : BaseModel
        {
            return query.Includes(x => x.CreatedUser)
                .Includes(x => x.UpdatedUser);
        }

        #endregion

        #region 查询禁用启用等扩展

        /// <summary>
        /// 软删除, x别名
        /// </summary>
        public static ISugarQueryable<T> NotDel<T>(this ISugarQueryable<T> query)
            where T : BaseEntity
        {
            return query.Where(x => !x.IsDeleted);
        }

        /// <summary>
        /// 已启用的数据, x别名
        /// </summary>
        public static ISugarQueryable<T> IsActived<T>(this ISugarQueryable<T> query)
            where T : BaseEntity
        {
            return query.Where(x => x.IsEnabled);
        }


        #endregion

        #region Mst扩展

        /// <summary>
        /// 查询MstId条件下的数据, x别名
        /// </summary>
        public static ISugarQueryable<T> WithMstId<T>(this ISugarQueryable<T> query, decimal MstId)
            where T : BaseMst
        {
            return query.NotDel().Where(x => x.MstId == MstId);
        }

        /// <summary>
        /// 软删除, x别名
        /// </summary>
        public static ISugarQueryable<T> NotDelM<T>(this ISugarQueryable<T> query, decimal MstId)
            where T : BaseMst
        {
            return query.Where(x => !x.IsDeleted);
        }

        #endregion

        #region 租户扩展

        /// <summary>
        /// 包含租户过滤, x别名
        /// </summary>
        /// <remarks>
        /// 严格等值：只返回 TenantId 与当前租户完全相同的行。
        /// 注意 TenantId 为 NULL/空串的行是"全局数据"（平台管理员账号、DBInit 种下的内置角色等），
        /// 这里<b>故意</b>不包含它们——把全局数据混进租户查询会把平台管理员账号泄漏给租户管理员。
        /// 已知遗留问题：DBInit 种下的 SysRole（id=1/2）TenantId 为空串，因此租户侧 /api/sysRole/list
        /// 查不到内置角色（登录仍能拿到 roleIds=[1]）。这是历史行为，需要"租户数据 + 全局数据"时
        /// 应单独为该实体提供带全局范围的查询，而不是放松这里的过滤。
        /// </remarks>
        public static ISugarQueryable<T> WithTenant<T>(this ISugarQueryable<T> query, bool Use = true)
            where T : BaseEntity
        {
            if (Use)
            {
                var tenantId = HttpContextHelper.DataTenantId;
                return query.WhereIF(!string.IsNullOrWhiteSpace(tenantId), x => x.TenantId == tenantId);
            }
            else
            {
                return query;
            }
        }

        /// <summary>
        /// 包含租户过滤 + 全局数据, x别名
        /// </summary>
        /// <remarks>
        /// 用于"租户数据 + 全局数据"都要返回的实体（典型：<c>SysRole</c>——DBInit 种下的内置角色
        /// id=1/2 的 TenantId 是空串，表示所有租户都可用）。
        /// 默认<b>不要</b>用它做用户类查询：<c>SysUser</c> 里 TenantId 为空串的是平台管理员账号
        /// （admin/guest/platadmin），混进租户查询就是越权泄漏。是否需要全局范围由各服务显式声明
        /// （<c>BaseServiceT.IncludeGlobalRows</c>），而不是全局放宽。
        /// </remarks>
        public static ISugarQueryable<T> WithTenantOrGlobal<T>(this ISugarQueryable<T> query, bool Use = true)
            where T : BaseEntity
        {
            if (Use)
            {
                var tenantId = HttpContextHelper.DataTenantId;
                return query.WhereIF(!string.IsNullOrWhiteSpace(tenantId),
                    x => x.TenantId == null || x.TenantId == "" || x.TenantId == tenantId);
            }
            else
            {
                return query;
            }
        }

        #endregion

    }

}
