using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysParamTypeSaveDto : SysParamType
    {

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysParamTypeOutDto : SysParamType
    {

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysParamTypeListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysParamTypeSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysParamTypeSearchDto : BaseSearch
	{

	}




}
