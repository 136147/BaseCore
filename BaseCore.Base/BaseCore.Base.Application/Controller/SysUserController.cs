using Furion.DynamicApiController;
using Furion.FriendlyException;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Mvc;
using System.Reflection;

namespace BaseCore.Base.Application.Controller
{
    /// <summary>
    /// 用户信息
    /// </summary>
    [ApiDescriptionSettings("系统服务", Tag = "用户信息", Description = "用户信息")]
    public class SysUserController(ISysUserService SysUserService) : IBaseTController<SysUserSaveDto, SysUserOutDto, SysUserSearchDto>
    {

        /// <summary>
        /// 新增
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysUserSaveDto data)
        {
            return await SysUserService.AddAsync(data);
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        /// <param name="ids"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Dels(List<decimal> ids)
        {
            return await SysUserService.DelByIdsAsync(ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        /// <param name="id"></param>
        /// <returns></returns>
        [HttpGet]
        public async Task<SysUserOutDto> Get(decimal id)
        {
            return await SysUserService.GetByIdAsync(id);
        }

        /// <summary>
        /// 分页数据
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<PagedRes<SysUserOutDto>> List(SysUserSearchDto data)
        {
            return await SysUserService.GetPageListAsync(data, false);
        }

        /// <summary>
        /// 修改单个
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upd(SysUserSaveDto data)
        {
            return await SysUserService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> Upds(List<SysUserSaveDto> data)
        {
            return await SysUserService.UpdsAsync(data);
        }

        /// <summary>
        /// 获取待审核的用户列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<PagedRes<SysUserOutDto>> GetWaitAudits(SysUserSearchDto data)
        {
            return await SysUserService.GetWaitAudits(data);
        }

    }

}
