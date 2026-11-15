using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysMenuSaveDto : SysMenu
    {

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysMenuOutDto : SysMenu
    {

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysMenuListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysMenuSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysMenuSearchDto : BaseSearch
	{

	}

	/// <summary>
	/// 菜单-启用/停用参数
	/// </summary>
	public class SysMenuSetStatusRequest
	{
		/// <summary>菜单主键</summary>
		public decimal Id { get; set; }

		/// <summary>是否启用</summary>
		public bool Enabled { get; set; }
	}

}
