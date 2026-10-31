using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 接口访问日志记录表
    /// </summary>
    [SugarTable("API_ACCESS_LOG", IsCreateTableFiledSort = true)]
    public class ApiAccessLog : BaseEntity
    {



    }
}
