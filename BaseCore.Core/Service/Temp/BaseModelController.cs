

using BaseCore.DBCore.Model.Base;
using Microsoft.AspNetCore.Mvc;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Core.Service.Temp
{
    /// <summary>
    /// BaseTemp服务
    /// </summary>
    [ApiDescriptionSettings("服务模块", IgnoreApi = true)]
    public class BaseModelController : IBaseTController<BaseModelSaveDto, BaseModelOutDto, BaseModelSearchDto>
    {
        private readonly BaseModelService BaseModelService;
        public BaseModelController(BaseModelService BaseModelService)
        {
            this.BaseModelService = BaseModelService;
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Add(BaseModelSaveDto data)
        {
            return await BaseModelService.AddAsync(data);
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Dels(List<decimal> ids)
        {
            return await BaseModelService.DelByIdsAsync(ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<BaseModelOutDto> Get(decimal id)
        {
            return await BaseModelService.GetByIdAsync(id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<PagedRes<BaseModelOutDto>> List(BaseModelSearchDto data)
        {
            return await BaseModelService.GetPageListAsync(data);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upd(BaseModelSaveDto data)
        {
            return await BaseModelService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upds(List<BaseModelSaveDto> data)
        {
            return await BaseModelService.UpdsAsync(data);
        }
    }
}
