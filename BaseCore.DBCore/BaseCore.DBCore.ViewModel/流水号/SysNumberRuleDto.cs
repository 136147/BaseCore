using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{

    /// <summary>
    /// 输出Dto
    /// </summary>
    public class SysNumberRuleOutDto : SysNumberRule
    {

    }

	/// <summary>
	/// 保存Dto
	/// </summary>
	public class SysNumberRuleSaveDto : SysNumberRule
	{
	}

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class SysNumberRuleSearchDto : BaseSearch
    {

	}

	/// <summary>
	/// 启用 / 停用请求（规则停用后不再参与取号，历史数据保留）
	/// </summary>
	public class SysNumberRuleSetStatusRequest
	{
		/// <summary>
		/// 规则主键
		/// </summary>
		public decimal Id { get; set; }

		/// <summary>
		/// 是否启用
		/// </summary>
		public bool Enabled { get; set; }
	}



}
