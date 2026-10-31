using BaseCore.DBCore.ViewModel;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{


    /// <summary>
    /// 菜单配置项服务
    /// </summary>
    public class SysMenuConfigService : BaseMstServiceT<SysMenuConfig, SysMenuConfigListSaveDto<SysMenuConfigSaveDto>, SysMenuConfigSaveDto, SysMenuConfigOutDto, SysMenuConfigSearchDto>
		, ISysMenuConfigService
	{
		public SysMenuConfigService()
		{

		}




	}
	public interface ISysMenuConfigService : IBaseMstServiceT<SysMenuConfig, SysMenuConfigListSaveDto<SysMenuConfigSaveDto>, SysMenuConfigSaveDto, SysMenuConfigOutDto, SysMenuConfigSearchDto>
	{

	}


}
