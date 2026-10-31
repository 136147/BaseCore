using BaseCore.DBCore.Model.Base;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// 数据字典类型表，树状结构，父子关系，父级为分类，子级为具体的字典项
    /// </summary>
    [SugarTable("SYS_PARAM_TYPE", IsCreateTableFiledSort = true)]
    public class SysParamType : BaseMstCode
    {

         

    }
}
