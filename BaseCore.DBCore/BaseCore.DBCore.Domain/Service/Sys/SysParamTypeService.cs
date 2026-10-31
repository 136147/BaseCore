using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 数据字典类型服务
    /// </summary>
    public class SysParamTypeService : BaseMstServiceT<SysParamType, SysParamTypeListSaveDto<SysParamTypeSaveDto>, SysParamTypeSaveDto, SysParamTypeOutDto, SysParamTypeSearchDto>, ISysParamTypeService
    {
		public SysParamTypeService()
		{

		}

	}

	public interface ISysParamTypeService : IBaseMstServiceT<SysParamType, SysParamTypeListSaveDto<SysParamTypeSaveDto>, SysParamTypeSaveDto, SysParamTypeOutDto, SysParamTypeSearchDto>, IBaseServiceT<SysParamType, SysParamTypeSaveDto, SysParamTypeOutDto, SysParamTypeSearchDto>
    {
    }

}
