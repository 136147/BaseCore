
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
        /// <param name="id"></param>
        /// <returns></returns>
        [HttpGet]
        Task<TOut> Get(decimal id);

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
        Task<bool> Upds(List<TSave> data);

        /// <summary>
        /// 删除
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpPost]
        Task<bool> Dels(List<decimal> ids);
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
        /// <param name="mstId"></param>
        /// <returns></returns>
        [HttpGet]
        Task<List<TOut>> GetByMstId(decimal mstId);

        /// <summary>
        /// 删除mstId的数据列表
        /// </summary>
        /// <param name="mstId"></param>
        /// <returns></returns>
        [HttpGet]
        Task<bool> DelByMstId(decimal mstId);

    }

}
