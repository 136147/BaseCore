using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{


	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysUserConfigSaveDto : SysUserConfig
	{

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysUserConfigOutDto : SysUserConfig
	{

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysUserConfigListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysUserConfigSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysUserConfigSearchDto : BaseSearch
	{

	}




}
