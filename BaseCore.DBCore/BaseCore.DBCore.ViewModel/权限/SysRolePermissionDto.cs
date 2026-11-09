using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysRolePermissionSaveDto : SysRolePermission
	{

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysRolePermissionOutDto : SysRolePermission
	{

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysRolePermissionListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysRolePermissionSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysRolePermissionSearchDto : BaseSearch
	{

	}



}
