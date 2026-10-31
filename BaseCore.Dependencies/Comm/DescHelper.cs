using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Reflection;
using System.Text;
using System.Xml;

namespace BaseCore
{
    public static class DescHelper
    {
        private static readonly ConcurrentDictionary<string, string> DescriptionCache = new ConcurrentDictionary<string, string>();

        /// <summary>
        /// 获取常量描述（优先返回Description特性，如果没有则返回XML注释）
        /// </summary>
        /// <typeparam name="TConstant">常量定义类类型</typeparam>
        /// <param name="constantValue">常量值</param>
        /// <returns>描述文本</returns>
        public static string GetDescription<TConstant>(this object constantValue)
        {
            if (constantValue == null) return string.Empty;

            var type = typeof(TConstant);
            var cacheKey = $"{type.FullName}_{constantValue}";

            var result = DescriptionCache.GetOrAdd(cacheKey, key =>
            {
                var field = GetConstantField(type, constantValue);
                if (field == null) return constantValue.ToString() ?? string.Empty;

                // 优先获取Description特性
                var descriptionAttr = field.GetCustomAttribute<DescriptionAttribute>();
                if (descriptionAttr != null && !string.IsNullOrEmpty(descriptionAttr.Description))
                    return descriptionAttr.Description;

                // 如果没有Description，则获取XML注释
                var xmlComment = GetXmlComment(field);
                if (!string.IsNullOrEmpty(xmlComment))
                    return xmlComment;

                // 都没有则返回字段名
                return field.Name;
            });

            return result;
        }

        // <summary>
        /// 根据常量值获取对应的字段信息
        /// </summary>
        private static FieldInfo GetConstantField(Type type, object constantValue)
        {
            var fields = type.GetFields(BindingFlags.Public | BindingFlags.Static);

            foreach (var field in fields)
            {
                var value = field.GetValue(null);
                if (value?.Equals(constantValue) == true)
                    return field;
            }

            return null;
        }

        /// <summary>
        /// 获取字段的XML注释
        /// </summary>
        private static string GetXmlComment(FieldInfo field)
        {
            try
            {
                var ass = field.DeclaringType?.Assembly;
                if (ass == null)
                {
                    return null;
                }
                var xmlDocPath = GetXmlDocumentationPath(ass);
                if (string.IsNullOrEmpty(xmlDocPath) || !System.IO.File.Exists(xmlDocPath))
                    return null;

                var doc = new XmlDocument();
                doc.Load(xmlDocPath);

                var memberName = $"F:{field.DeclaringType?.FullName}.{field.Name}";
                var memberNode = doc.SelectSingleNode($"//member[@name='{memberName}']");

                if (memberNode != null)
                {
                    var summaryNode = memberNode.SelectSingleNode("summary");
                    if (summaryNode != null)
                    {
                        return summaryNode.InnerText.Trim();
                    }
                }
            }
            catch
            {
                // 忽略XML读取错误
            }

            return null;
        }

        /// <summary>
        /// 获取程序集的XML文档路径
        /// </summary>
        private static string GetXmlDocumentationPath(Assembly assembly)
        {
            var assemblyName = assembly.GetName().Name;
            var assemblyLocation = assembly.Location;
            var directory = System.IO.Path.GetDirectoryName(assemblyLocation);
            var xmlPath = System.IO.Path.Combine(directory ?? string.Empty, $"{assemblyName}.xml");

            return xmlPath;
        }

    }
}
