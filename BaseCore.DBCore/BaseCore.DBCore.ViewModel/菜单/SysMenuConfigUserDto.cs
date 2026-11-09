using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysMenuConfigUserSaveDto : SysMenuConfigUser
	{

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysMenuConfigUserOutDto : SysMenuConfigUser
	{

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysMenuConfigUserListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysMenuConfigUserSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysMenuConfigUserSearchDto : BaseSearch
	{

	}



}
