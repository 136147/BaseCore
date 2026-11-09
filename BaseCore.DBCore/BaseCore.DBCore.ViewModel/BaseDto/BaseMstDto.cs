using BaseCore.DBCore.Model.Base;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore
{
    /// <summary>
    /// 保存Dto
    /// </summary>
    public class BaseMstSaveDto : BaseMst
    {

    }

    /// <summary>
    /// List保存Dto
    /// </summary>
    public class BaseMstListSaveDto<T>
        where T : BaseMst
    {

        public decimal MstId { get; set; }

        public List<T> Datas { get; set; } = new List<T>();

    }

    /// <summary>
    /// 输出Dto
    /// </summary>
    public class BaseMstOutDto : BaseMst
    {

    }

	/// <summary>
	/// 查询参数DTO类
	/// </summary>
	public class BaseMstSearchDto : BaseSearch
	{

	}

}
