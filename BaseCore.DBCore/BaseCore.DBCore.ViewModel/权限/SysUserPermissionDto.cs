using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysUserPermissionSaveDto : SysUserPermission
	{

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysUserPermissionOutDto : SysUserPermission
	{

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysUserPermissionListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysUserPermissionSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysUserPermissionSearchDto : BaseSearch
	{

	}



}
