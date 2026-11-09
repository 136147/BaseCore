
using BaseCore.DBCore.Model.Base;
using Furion.DatabaseAccessor;
using Furion.DynamicApiController;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 基础CURD接口
    /// </summary>
    public interface IBaseTController<TSave, TOut, TSearch> : IDynamicApiController
        where TSave : class, new()
        where TOut : class, new()
        where TSearch : class, new()
    {
        /// <summary>
        /// 修改
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        Task<bool> Add(TSave data);

        /// <summary>
        /// 获取单条数据
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        Task<TOut> Get(IdRequest request);

        /// <summary>
        /// 分页数据
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        Task<PagedRes<TOut>> List(TSearch data);

        /// <summary>
        /// 修改
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        Task<bool> Upd(TSave data);

        /// <summary>
        /// 修改批量
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        Task<bool> Upds(UpdsRequest<TSave> data);

        /// <summary>
        /// 删除
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        Task<bool> Dels(IdsRequest request);
    }

    /// <summary>
    /// MST基础CURD接口
    /// </summary>
    public interface IBaseMstTController<TSave, TObjSave, TOut, TSearch> : IBaseTController<TObjSave, TOut, TSearch>
        where TSave : BaseMstListSaveDto<TObjSave>, new()
        where TObjSave : BaseMst, new()
        where TOut : class, new()
        where TSearch : BaseSearch, new()
    {
        /// <summary>
        /// 添加MST列表
        /// </summary>
        /// <returns></returns>
        [HttpPost]
        Task<bool> AddMst(TSave data);

        /// <summary>
        /// 添加MST列表-带保存删除修改
        /// </summary>
        /// <returns></returns>
        [HttpPost]
        Task<bool> SaveMst(TSave data);

        /// <summary>
        /// 获取mstId的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        Task<List<TOut>> GetByMstId(MstIdRequest request);

        /// <summary>
        /// 删除mstId的数据列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        Task<bool> DelByMstId(MstIdRequest request);

    }

}
