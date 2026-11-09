
using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysOrgSaveDto : SysOrg
    {

	}

	/// <summary>
	/// 输出Dto
	/// </summary>
	public class SysOrgOutDto : SysOrg
    {

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysOrgListSaveDto<T> : BaseMstListSaveDto<T>
		where T : SysOrgSaveDto
	{

	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysOrgSearchDto : BaseSearch
	{

	}

}
