using Furion.JsonSerialization;
using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;

namespace BaseCore
{
    /// <summary>
    /// 转换扩展
    /// </summary>
    public static class ConvertEx
    {

        public static decimal ToDecimal(this object thisValue)
        {
            decimal result = 0m;
            if (thisValue != null && thisValue != DBNull.Value && decimal.TryParse(thisValue.ToString(), out result))
            {
                return result;
            }

            return 0m;
        }

        public static decimal ToDecimalN(this object? thisValue)
        {
            decimal result = 0m;
            if (thisValue != null && thisValue != DBNull.Value && decimal.TryParse(thisValue.ToString(), out result))
            {
                return result;
            }

            return result;
        }

        /// <summary>
        /// 字符串
        /// </summary>
        /// <param name="thisValue"></param>
        /// <returns></returns>
        public static string ToString(this object thisValue)
        {
            string result = string.Empty;
            if (thisValue != null && thisValue != DBNull.Value)
            {
                result = thisValue.ToString() ?? string.Empty;
                return result;
            }

            return result;
        }

        /// <summary>
        /// 字符串
        /// </summary>
        /// <param name="thisValue"></param>
        /// <returns></returns>
        public static string ToStringN(this object? thisValue)
        {
            string result = string.Empty;
            if (thisValue != null && thisValue != DBNull.Value)
            {
                result = thisValue.ToString() ?? string.Empty;
                return result;
            }

            return result;
        }

        #region JSON

        public static T? ConvertTo<T>(object jsonObj)
        {
            var options = new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true  // 必须显式设置
            };
            try
            {
                if (jsonObj == null)
                    return default;

                // 已经是目标类型
                if (jsonObj is T typed)
                    return typed;

                // 处理字符串
                if (jsonObj is string str)
                {
                    return JSON.Deserialize<T>(str);
                }

                // 处理其他对象：序列化再反序列化
                var json = JSON.Serialize(jsonObj);
                var res = JSON.Deserialize<T>(json);

                return res;
            }
            catch (Exception)
            {
                // Console.WriteLine($"转换失败: {ex.Message}");
                return default;
            }
        }

        // 异步版本
        public static async Task<T> ConvertToAsync<T>(object jsonObj)
        {
            return await Task.Run(() => ConvertTo<T>(jsonObj));
        }


        public static string GetJsonElementType(JsonElement element)
        {
            return element.ValueKind switch
            {
                JsonValueKind.Object => "object",
                JsonValueKind.Array => "array",
                JsonValueKind.String => "string",
                JsonValueKind.Number => GetNumberType(element),
                JsonValueKind.True => "boolean",
                JsonValueKind.False => "boolean",
                JsonValueKind.Null => "string",
                _ => "unknown"
            };
        }

        public static string GetNumberType(JsonElement element)
        {
            if (element.TryGetInt32(out _)) return "integer";
            if (element.TryGetInt64(out _)) return "long";
            if (element.TryGetDecimal(out _)) return "decimal";
            if (element.TryGetDouble(out _)) return "double";
            return "number";
        }

        public static string GetJTokenType(Newtonsoft.Json.Linq.JToken token)
        {
            return token.Type switch
            {
                Newtonsoft.Json.Linq.JTokenType.Object => "object",
                Newtonsoft.Json.Linq.JTokenType.Array => "array",
                Newtonsoft.Json.Linq.JTokenType.String => "string",
                Newtonsoft.Json.Linq.JTokenType.Integer => "integer",
                Newtonsoft.Json.Linq.JTokenType.Float => "float",
                Newtonsoft.Json.Linq.JTokenType.Boolean => "boolean",
                Newtonsoft.Json.Linq.JTokenType.Null => "null",
                _ => "unknown"
            };
        }

        public static async Task<List<ObjFieldInfo>> GetRetFieldInfos(object obj)
        {
            var result = new List<ObjFieldInfo>();

            try
            {
                // 处理 JsonElement 类型
                if (obj is JsonElement jsonElement)
                {
                    if (jsonElement.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var property in jsonElement.EnumerateObject())
                        {
                            result.Add(new ObjFieldInfo
                            {
                                FieldName = property.Name,
                                FieldType = GetJsonElementTypeWithTimeCheck(property.Name, property.Value)
                            });
                        }
                    }
                }
                // 处理 Newtonsoft JObject
                else if (obj is Newtonsoft.Json.Linq.JObject jObject)
                {
                    foreach (var property in jObject.Properties())
                    {
                        result.Add(new ObjFieldInfo
                        {
                            FieldName = property.Name,
                            FieldType = GetJTokenTypeWithTimeCheck(property.Name, property.Value)
                        });
                    }
                }
                // 处理 Dictionary
                else if (obj is IDictionary<string, object> dictionary)
                {
                    foreach (var kvp in dictionary)
                    {
                        string fieldType = kvp.Value?.GetType().Name ?? "null";
                        fieldType = CheckAndGetTimeType(fieldType, kvp.Key, kvp.Value);
                        result.Add(new ObjFieldInfo
                        {
                            FieldName = kvp.Key,
                            FieldType = fieldType
                        });
                    }
                }
                // 处理 ExpandoObject
                else if (obj is System.Dynamic.ExpandoObject expando)
                {
                    if (expando != null)
                    {
                        var dict = (IDictionary<string, object?>)expando;
                        foreach (var kvp in dict)
                        {
                            string fieldType = kvp.Value?.GetType().Name ?? "null";
                            fieldType = CheckAndGetTimeType(fieldType, kvp.Key, kvp.Value);
                            result.Add(new ObjFieldInfo
                            {
                                FieldName = kvp.Key,
                                FieldType = fieldType
                            });
                        }
                    }
                }
                // 处理普通对象（通过反射）
                else if (obj != null)
                {
                    var properties = obj.GetType().GetProperties();
                    foreach (var prop in properties)
                    {
                        string fieldType = prop.PropertyType.Name;
                        fieldType = CheckAndGetTimeType(fieldType, prop.Name, prop.GetValue(obj));
                        result.Add(new ObjFieldInfo
                        {
                            FieldName = prop.Name,
                            FieldType = fieldType
                        });
                    }
                }
            }
            catch (Exception ex)
            {
                // 记录异常日志
                Console.WriteLine($"解析对象失败: {ex.Message}");
            }

            return await Task.FromResult(result);
        }

        // 辅助方法：检查字段是否为时间类型
        private static string CheckAndGetTimeType(string originalType, string fieldName, object? fieldValue)
        {
            // 如果已经是时间相关类型，直接返回
            if (originalType.Contains("DateTime") ||
                originalType.Contains("TimeOnly") ||
                originalType.Contains("DateOnly") ||
                originalType == "DateTimeOffset")
            {
                return "datetime";
            }

            // 检查字段名是否包含时间相关关键字
            if (IsTimeFieldName(fieldName))
            {
                return "datetime";
            }

            // 检查字段名是否包含时间相关关键字
            if (IsNumberFieldName(fieldName))
            {
                return "integer";
            }

            // 检查值是否为时间字符串（如 "2024-01-01 12:00:00" 格式）
            if (fieldValue is string strValue && IsDateTimeString(strValue))
            {
                return "datetime";
            }

            return originalType;
        }

        // 检查字段名是否包含时间相关关键字
        private static bool IsTimeFieldName(string fieldName)
        {
            if (string.IsNullOrEmpty(fieldName)) return false;

            var timeKeywords = new[] { "time", "date", "createdtime", "updatedtime", "modified",
                               "addtime", "updatetime", "datetime", "timestamp",
                               "birth", "birthday", "deadline", "expire", "start",
                               "end", "begin", "finish", "publish" };

            var lowerName = fieldName.ToLower();
            return timeKeywords.Any(keyword => lowerName.Contains(keyword));
        }

        // 检查字段名是否包含数字相关关键字
        private static bool IsNumberFieldName(string fieldName)
        {
            if (string.IsNullOrEmpty(fieldName)) return false;

            var timeKeywords = new[] { "phone" };

            var lowerName = fieldName.ToLower();
            return timeKeywords.Any(keyword => lowerName.Contains(keyword));
        }

        // 检查字符串是否为有效的日期时间格式
        private static bool IsDateTimeString(string value)
        {
            if (string.IsNullOrEmpty(value)) return false;

            // 常见日期时间格式
            string[] dateFormats = new[]
            {
                "yyyy-MM-dd HH:mm:ss",
                "yyyy-MM-dd HH:mm:ss.fff",
                "yyyy-MM-ddTHH:mm:ss",
                "yyyy-MM-ddTHH:mm:ss.fffZ",
                "yyyy/MM/dd HH:mm:ss",
                "yyyy-MM-dd",
                "yyyy/MM/dd",
                "dd/MM/yyyy HH:mm:ss",
                "dd-MM-yyyy HH:mm:ss",
                "M/d/yyyy h:mm:ss tt",
                "yyyy-MM-dd HH:mm",
                "yyyyMMddHHmmss"
            };

            return DateTime.TryParseExact(value, dateFormats,
                System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out _);
        }

        // 带时间检查的 JsonElement 类型获取
        private static string GetJsonElementTypeWithTimeCheck(string fieldName, JsonElement element)
        {
            string baseType = GetJsonElementType(element);

            // 如果是字符串类型，检查是否为时间格式
            if (baseType == "string" && element.ValueKind == JsonValueKind.String)
            {
                string strValue = element.GetString() ?? "";
                if (IsDateTimeString(strValue))
                {
                    return "datetime";
                }
            }

            // 检查字段名
            if (IsTimeFieldName(fieldName))
            {
                return "datetime";
            }

            // 检查字段名是否包含时间相关关键字
            if (IsNumberFieldName(fieldName))
            {
                return "integer";
            }

            return baseType;
        }

        // 带时间检查的 JToken 类型获取
        private static string GetJTokenTypeWithTimeCheck(string fieldName, Newtonsoft.Json.Linq.JToken token)
        {
            string baseType = GetJTokenType(token);

            // 如果是字符串类型，检查是否为时间格式
            if (baseType == "string" && token.Type == Newtonsoft.Json.Linq.JTokenType.String)
            {
                string strValue = token.ToString();
                if (IsDateTimeString(strValue))
                {
                    return "datetime";
                }
            }

            // 检查字段名
            if (IsTimeFieldName(fieldName))
            {
                return "datetime";
            }

            // 检查字段名是否包含时间相关关键字
            if (IsNumberFieldName(fieldName))
            {
                return "integer";
            }

            return baseType;
        }

        #endregion


    }
}
