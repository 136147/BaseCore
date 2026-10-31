using Swashbuckle.AspNetCore.SwaggerGen;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Text;

namespace BaseCore.DBCore.ViewModel
{
    public class JsonMenuReqDto
    {
        /// <summary>
        /// JSON对象
        /// </summary>
        public object JsonObj { get; set; }

    }

    public class JsonMenuRepDto
    {
        public List<ObjFieldInfo> FieldInfos { get; set; } = [];
    }

    public class ObjFieldInfo
    {
        /// <summary>
        /// 字段名称
        /// </summary>
        public string FieldName { get; set; }

        /// <summary>
        /// 字段类型
        /// </summary>
        public string FieldType { get; set; }


        /// <summary>
        /// 字段类型名称
        /// </summary>
        public string FieldDesc { get; set; }

    }

    public class MenuFieldTypeDto
    {

        /// <summary>
        /// 字段类型
        /// </summary>
        public string FieldType { get; set; }


        /// <summary>
        /// 字段类型名称
        /// </summary>
        public string FieldDesc { get; set; }

    }

    /// <summary>
    /// 内部菜单的数据结构定义
    /// </summary>
    public class MenuFieldType
    {
        // 基础类型
        /// <summary>
        /// 字符串
        /// </summary>
        [Description("字符串")]
        public const string String = "string";
        // 基础类型
        /// <summary>
        /// 枚举
        /// </summary>
        [Description("枚举")]
        public const string Enum = "enum";

        /// <summary>
        /// 整型
        /// </summary>
        [Description("整型")]
        public const string Int = "int";
        /// <summary>
        /// 长整型
        /// </summary>
        [Description("长整型")]
        public const string Long = "long";
        /// <summary>
        /// 数字
        /// </summary>
        [Description("数字")]
        public const string Decimal = "decimal";
        /// <summary>
        /// 双精度
        /// </summary>
        [Description("双精度")]
        public const string Double = "double";
        /// <summary>
        /// 浮点
        /// </summary>
        [Description("浮点")]
        public const string Float = "float";
        /// <summary>
        /// 布尔
        /// </summary>
        [Description("布尔")]
        public const string Bool = "bool";
        /// <summary>
        /// 布尔2
        /// </summary>
        [Description("布尔2")]
        public const string Boolean = "boolean";

        // 时间类型
        /// <summary>
        /// 时间
        /// </summary>
        [Description("时间")]
        public const string DateTime = "datetime";
        /// <summary>
        /// 日期
        /// </summary>
        [Description("日期")]
        public const string Date = "date";
        /// <summary>
        /// 时分秒
        /// </summary>
        [Description("时分秒")]
        public const string Time = "time";

        // 复杂类型
        public const string Object = "object";
        public const string Array = "array";
        public const string Null = "null";

        // 其他
        public const string Unknown = "unknown";

        /// <summary>
        /// 获取所有自定义类型
        /// </summary>
        /// <returns></returns>
        public static List<MenuFieldTypeDto> GetAllTypes()
        {
            var result = new List<MenuFieldTypeDto>();
            result.Add(new MenuFieldTypeDto { FieldType = String, FieldDesc = String.GetDescription<MenuFieldType>() });
            result.Add(new MenuFieldTypeDto { FieldType = Decimal, FieldDesc = Decimal.GetDescription<MenuFieldType>() });
            result.Add(new MenuFieldTypeDto { FieldType = Bool, FieldDesc = Bool.GetDescription<MenuFieldType>() });
            result.Add(new MenuFieldTypeDto { FieldType = DateTime, FieldDesc = DateTime.GetDescription<MenuFieldType>() });
            result.Add(new MenuFieldTypeDto { FieldType = Date, FieldDesc = Date.GetDescription<MenuFieldType>() });
            result.Add(new MenuFieldTypeDto { FieldType = Time, FieldDesc = Time.GetDescription<MenuFieldType>() });
            result.Add(new MenuFieldTypeDto { FieldType = Enum, FieldDesc = Enum.GetDescription<MenuFieldType>() });

            return result;
        }

    }

}
