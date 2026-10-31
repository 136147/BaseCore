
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
        public static ISugarQueryable<T> WithTenant<T>(this ISugarQueryable<T> query, bool Use = true)
            where T : BaseEntity
        {
            if (Use)
            {
                var tenantId = HttpContextHelper.TenantId;
                return query.WhereIF(!string.IsNullOrWhiteSpace(tenantId), x => x.TenantId == tenantId);
            }
            else
            {
                return query;
            }
        }

        #endregion

    }

}
