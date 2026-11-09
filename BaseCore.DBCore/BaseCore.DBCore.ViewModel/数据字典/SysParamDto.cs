
using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{

    /// <summary>
    /// 保存Dto
    /// </summary>
    public class SysParamSaveDto : SysParam
    {

    }

    /// <summary>
    /// 输出Dto
    /// </summary>
    public class SysParamOutDto : SysParam
    {

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysParamListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysParamSaveDto
    {

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysParamSearchDto : BaseSearch
    {

	}

}
