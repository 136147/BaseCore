using BaseCore.DBCore.ViewModel;
using BaseCore.Redis;
using Furion.DatabaseAccessor;
using Furion.FriendlyException;
using Furion.JsonSerialization;
using Furion.LinqBuilder;
using LogHelper;
using Microsoft.CodeAnalysis;
using NetTaste;
using System.Text.Json;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// SysMenu服务服务
    /// </summary>
    public class SysMenuService(ISysMenuConfigService SysMenuConfigService,
        UserCacheService MenuCacheService,
        ISysRoleUserService SysRoleUserService,
        ISysMenuConfigUserService SysMenuConfigUserService) : BaseMstServiceT<SysMenu, SysMenuListSaveDto<SysMenuSaveDto>, SysMenuSaveDto, SysMenuOutDto, SysMenuSearchDto>
        , ISysMenuService
    {

        /// <summary>
        /// 获取菜单配置的授权码信息
        /// </summary>
        /// <param name="menuIds"></param>
        /// <returns></returns> 
        public async Task<List<string>> GetPermissionCodesByIds(List<decimal> menuIds)
        {
            var result = new List<string>();

            if (menuIds == null || menuIds.Count == 0)
            {
                return result;
            }

            var batchIds = GetBatch(menuIds);
            foreach (var item in batchIds)
            {
                var apiMenus = await Db.Queryable<SysMenu>()
                    .NotDel()
                    .Where(x => x.Type == SysMenuEnum.按钮 && item.Contains(x.Id))
                    .Select(x => x.PermissionCode)
                    .ToListAsync();
            }

            return result;
        }

        /// <summary>
        /// 根据JSON转换成对象，只对第一层数据转换，子对象不转换
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<JsonMenuRepDto> JsonToObj(JsonMenuReqDto data)
        {
            var result = new JsonMenuRepDto();
            if (data == null || data.JsonObj == null)
            {
                return result;
            }
            try
            {
                try
                {
                    // 检查对象是否是内部接口返回的对象，ApiRepData<Object>
                    var recObj = await ConvertEx.ConvertToAsync<ApiRepData<PagedRes<object>>>(data.JsonObj);
                    if (recObj == null)
                    {
                        // 解析 PagedRes<object>
                        var recObjPage = await ConvertEx.ConvertToAsync<PagedRes<object>>(data.JsonObj);

                        if (recObjPage == null)
                        {
                            // 非内部接口返回的对象，按第一层Object处理
                            var iObj = await ConvertEx.ConvertToAsync<object>(data.JsonObj);
                            if (iObj == null)
                            {
                                throw Oops.Oh($"解析失败");
                            }
                            result.FieldInfos = await ConvertEx.GetRetFieldInfos(iObj);
                        }
                        else
                        {
                            if (!recObjPage.Datas.Any())
                            {
                                throw Oops.Oh($"解析失败");
                            }
                            else
                            {
                                result.FieldInfos = await ConvertEx.GetRetFieldInfos(recObjPage.Datas.First());
                            }
                        }
                    }
                    else
                    {

                        // 解析 obj.Data
                        if (recObj.Data == null)
                        {
                            throw Oops.Oh($"解析失败");
                        }

                        if (recObj.Data.Datas != null && recObj.Data.Datas.Any())
                        {
                            result.FieldInfos = await ConvertEx.GetRetFieldInfos(recObj.Data.Datas.First());
                        }
                    }
                }
                catch (Exception)
                {
                    // 非内部接口返回的对象，按第一层Object处理
                    result.FieldInfos = await ConvertEx.GetRetFieldInfos(data.JsonObj);
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex);
                throw Oops.Oh($"解析失败");
            }
            

            return result;
        }

        /// <summary>
        /// 获取所有的自定义类型
        /// </summary>
        /// <returns></returns>
        public async Task<List<MenuFieldTypeDto>> GetAllTypes()
        {
            var result = MenuFieldType.GetAllTypes();

            return await Task.FromResult(result);
        }

        #region 用户-菜单项

        /// <summary>
        /// 用户-菜单配置项
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> SaveUserMenuConfigs(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data)
        {
            await SysMenuConfigUserService.SaveMst(data);

            // 查询改用户-菜单配置项数据
            var menuConfigIds = await SysMenuConfigUserService.GetMenuIdByUserId(UserContextService.UserId, data.MstId);
            if (menuConfigIds.Any())
            {
                var saveCache = await SysMenuConfigService.GetListByIdsAsync(menuConfigIds);
                if (saveCache != null)
                {
                    await MenuCacheService.SetUserMenuCache(UserContextService.TenantId, UserContextService.UserId.ToString(), saveCache);
                }
            }

            return true;
        }

        /// <summary>
        /// 获取某个用户的菜单配置项
        /// </summary>
        /// <param name="menuId"></param>
        /// <returns></returns>
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItemsByUserId(decimal menuId)
        {
            var result = new List<SysMenuConfigOutDto>();

            // 有缓存，优先返回缓存的
            result = await MenuCacheService.GetUserMenuCache<List<SysMenuConfigOutDto>>(UserContextService.TenantId, UserContextService.UserId.ToString());
            if (result != null)
            {
                return result;
            }

            var menuConfigIds = await SysMenuConfigUserService.GetMenuIdByUserId(UserContextService.UserId, menuId);
            if (menuConfigIds.Any())
            {
                result = await SysMenuConfigService.GetListByIdsAsync(menuConfigIds);
            }
            else
            {
                result = await GetMenuConfigItems(menuId);
            }

            return result;
        }

        #endregion

        #region 菜单配置项

        /// <summary>
        /// 菜单配置项
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> SaveMenuConfigs(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data)
        {
            await SysMenuConfigService.SaveMst(data);

            // 查询菜单配置项数据

            var menuConfigIds = await SysMenuConfigUserService.GetMenuIdByUserId(UserContextService.UserId, data.MstId);
            if (menuConfigIds.Any())
            {
                var saveCache = await SysMenuConfigService.GetByMstId(data.MstId);
                if (saveCache != null)
                {
                    await MenuCacheService.SetUserMenuCache(UserContextService.TenantId, UserContextService.UserId.ToString(), saveCache);
                }
            }

                

            return true;
        }

        /// <summary>
        /// 获取菜单的所有配置项
        /// </summary>
        /// <param name="menuId"></param>
        /// <returns></returns>
        public async Task<List<SysMenuConfigOutDto>> GetMenuConfigItems(decimal menuId)
        {
            var result = new List<SysMenuConfigOutDto>();

            // 先查缓存
            result = await MenuCacheService.GetMenuConfigCache<List<SysMenuConfigOutDto>>(HttpContextHelper.TenantId, menuId);
            if (result != null)
            {
                return result;
            }

            result = await SysMenuConfigService.GetByMstId(menuId);

            return result;
        }

        #endregion

    }

    public interface ISysMenuService : IBaseMstServiceT<SysMenu, SysMenuListSaveDto<SysMenuSaveDto>, SysMenuSaveDto, SysMenuOutDto, SysMenuSearchDto>, IBaseServiceT<SysMenu, SysMenuSaveDto, SysMenuOutDto, SysMenuSearchDto>
    {
        /// <summary>
        /// 获取菜单配置的授权码信息
        /// </summary>
        /// <param name="menuIds"></param>
        /// <returns></returns>
        Task<List<string>> GetPermissionCodesByIds(List<decimal> menuIds);

        Task<List<SysMenuConfigOutDto>> GetMenuConfigItems(decimal menuId);

        Task<List<SysMenuConfigOutDto>> GetMenuConfigItemsByUserId(decimal menuId);

        Task<bool> SaveMenuConfigs(SysMenuConfigListSaveDto<SysMenuConfigSaveDto> data);

        Task<bool> SaveUserMenuConfigs(SysMenuConfigUserListSaveDto<SysMenuConfigUserSaveDto> data);

        /// <summary>
        /// 根据JSON转换成对象
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<JsonMenuRepDto> JsonToObj(JsonMenuReqDto data);

        Task<List<MenuFieldTypeDto>> GetAllTypes();
    }

}
