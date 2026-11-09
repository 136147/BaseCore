using BaseCore.DBCore.Model.Base;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Core.Service.Temp
{
    /// <summary>
    /// BaseMstTemp服务
    /// </summary>
    [ApiDescriptionSettings("BaseMstTemp服务", IgnoreApi = true)]
    public class BaseMstController : IBaseMstTController<BaseMstListSaveDto<BaseMstSaveDto>, BaseMstSaveDto, BaseMstOutDto, BaseMstSearchDto>
    {
        private readonly BaseMstService BaseMstService;

        public BaseMstController(BaseMstService BaseMstService)
        {
            this.BaseMstService = BaseMstService;
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Add(BaseMstSaveDto data)
        {
            return await BaseMstService.AddAsync(data);
        }

        /// <summary>
        /// 删除某个MstId下的数据
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> DelByMstId(MstIdRequest request)
        {
            return await BaseMstService.DelByMstId(request.MstId);
        }

        /// <summary>
        /// 保存列表，包括新增删除修改
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<List<BaseMstOutDto>> GetByMstId(MstIdRequest request)
        {
            return await BaseMstService.GetByMstId(request.MstId);
        }

        /// <summary>
        /// 保存列表，包括新增删除修改
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SaveMst(BaseMstListSaveDto<BaseMstSaveDto> data)
        {
            return await BaseMstService.SaveMst(data);
        }

        /// <summary>
        /// 新增列表
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> AddMst(BaseMstListSaveDto<BaseMstSaveDto> data)
        {
            return await BaseMstService.AddMst(data);
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await BaseMstService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="request">request body</param>
        /// <returns></returns>
        [HttpPost]
        public async Task<BaseMstOutDto> Get(IdRequest request)
        {
            return await BaseMstService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<PagedRes<BaseMstOutDto>> List(BaseMstSearchDto data)
        {
            return await BaseMstService.GetPageListAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upd(BaseMstSaveDto data)
        {
            return await BaseMstService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<BaseMstSaveDto> data)
        {
            return await BaseMstService.UpdsAsync(data.Datas);
        }

    }
}
