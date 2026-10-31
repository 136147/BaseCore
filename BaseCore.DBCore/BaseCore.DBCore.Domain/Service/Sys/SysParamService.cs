using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Domain
{

	/// <summary>
	/// 数据字典服务服务
	/// </summary>
	public class SysParamService : BaseMstServiceT<SysParam, SysParamListSaveDto<SysParamSaveDto>, SysParamSaveDto, SysParamOutDto, SysParamSearchDto>, ISysParamService
    {
		public SysParamService()
		{

		}

	}

	public interface ISysParamService : IBaseMstServiceT<SysParam, SysParamListSaveDto<SysParamSaveDto>, SysParamSaveDto, SysParamOutDto, SysParamSearchDto>, IBaseServiceT<SysParam, SysParamSaveDto, SysParamOutDto, SysParamSearchDto>
    {
    }

}
