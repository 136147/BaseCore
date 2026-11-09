using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysMenuConfigSaveDto : SysMenuConfig
	{

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysMenuConfigOutDto : SysMenuConfig
	{

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysMenuConfigListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysMenuConfigSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysMenuConfigSearchDto : BaseSearch
	{

	}



}
