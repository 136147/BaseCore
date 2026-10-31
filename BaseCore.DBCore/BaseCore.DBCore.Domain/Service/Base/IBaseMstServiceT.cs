using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// MstId接口
    /// </summary>
    /// <typeparam name="TDb"></typeparam>
    /// <typeparam name="TSave"></typeparam>
    /// <typeparam name="TObjSave"></typeparam>
    /// <typeparam name="TOut"></typeparam>
    /// <typeparam name="TSearch"></typeparam>
    public interface IBaseMstServiceT<TDb, TSave, TObjSave, TOut, TSearch> : IBaseServiceT<TDb, TObjSave, TOut, TSearch>
        where TDb : BaseMst, new()
        where TSave : BaseMstListSaveDto<TObjSave>, new()
        where TObjSave : BaseMst, new()
        where TOut : BaseMst, new()
        where TSearch : BaseSearch, new()
    {

        /// <summary>
        /// 获取mstId的数据列表
        /// </summary>
        /// <param name="mstId"></param>
        /// <returns></returns>
        Task<List<TOut>> GetByMstId(decimal mstId);

        /// <summary>
        /// 删除mstId的数据列表
        /// </summary>
        /// <param name="mstId"></param>
        /// <returns></returns>
        Task<bool> DelByMstId(decimal mstId);

        /// <summary>
        /// 新增保存数据列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<bool> AddMst(TSave data);

        /// <summary>
        /// 新增保存数据列表，删除旧数据（如果有mstId，对比筛选出不存在当前列表的），并且mstId不为0
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<bool> SaveMst(TSave data);

    }
}
