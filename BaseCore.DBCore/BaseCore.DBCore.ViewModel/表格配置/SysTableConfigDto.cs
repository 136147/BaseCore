using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysTableConfigSaveDto : SysTableConfig
	{

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysTableConfigOutDto : SysTableConfig
	{

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysTableConfigListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysTableConfigSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysTableConfigSearchDto : BaseSearch
	{

	}



}
