using BaseCore.DBCore.Domain;
using Furion.DependencyInjection;

namespace BaseCore
{
    public interface IBaseServiceT<TDb, TSave, TOut, TSearch> : IScoped
        where TDb : BaseEntity, new()
        where TSave : BaseEntity, new()
        where TOut : BaseEntity, new()
        where TSearch : BaseSearch, new()
    {

        /// <summary>
        /// 主DB
        /// </summary>
        ISqlSugarClient Db { get; set; }

        #region 新增

        Task<bool> AddAsync(TSave data);

        Task<decimal> AddRtIdAsync(TSave data);

        Task<bool> Adds(List<TSave> data);

        #endregion

        #region 修改

        /// <summary>
        /// 更新
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<bool> UpdAsync(TSave data);

        Task<bool> UpdsAsync(List<TSave> data);

        #endregion

        #region 删除

        /// <summary>
        /// 删除
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        Task<bool> DelByIdsAsync(List<decimal> ids);

        #endregion

        #region 查询

        Task<TOut> GetByIdAsync(decimal id);

        Task<List<TOut>> GetListAsync(TSearch data = default!, bool withTenant = true);

        Task<PagedRes<TOut>> GetPageListAsync(TSearch data, bool withTenant = true);

        Task<List<TOut>> GetListByIdsAsync(List<decimal> ids, bool withTenant = true);

        #endregion

    }
}
