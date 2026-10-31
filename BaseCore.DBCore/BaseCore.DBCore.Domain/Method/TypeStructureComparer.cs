using System;
using System.Collections.Generic;
using System.Reflection;
using System.Text;

namespace BaseCore.DBCore.Domain.Method
{
    public static class TypeStructureComparer
    {
        /// <summary>
        /// 获取类型的所有实例属性（包括继承的）
        /// </summary>
        public static List<PropertyInfo> GetAllProperties(Type type)
        {
            return type.GetProperties(BindingFlags.Public | BindingFlags.NonPublic |
                                      BindingFlags.Instance | BindingFlags.DeclaredOnly)
                .ToList();
        }

        /// <summary>
        /// 获取类型的所有实例字段（包括继承的）
        /// </summary>
        public static List<FieldInfo> GetAllFields(Type type)
        {
            var fields = new List<FieldInfo>();

            // 遍历继承链
            var currentType = type;
            while (currentType != null && currentType != typeof(object))
            {
                var currentFields = currentType.GetFields(BindingFlags.Public | BindingFlags.NonPublic |
                                                          BindingFlags.Instance | BindingFlags.DeclaredOnly);
                fields.AddRange(currentFields);
                currentType = currentType.BaseType;
            }

            return fields;
        }

        /// <summary>
        /// 比较两个类的结构是否一致（属性+字段）
        /// </summary>
        public static bool AreStructuresEqual<T1, T2>()
        {
            return AreStructuresEqual(typeof(T1), typeof(T2));
        }

        public static bool AreStructuresEqual(Type type1, Type type2)
        {
            if (type1 == type2) return true;

            // 比较属性（名称+类型）
            var props1 = GetAllProperties(type1);
            var props2 = GetAllProperties(type2);

            if (props1.Count != props2.Count)
                return false;

            var propComparer = new PropertyEqualityComparer();
            if (!props1.OrderBy(p => p.Name).SequenceEqual(props2.OrderBy(p => p.Name), propComparer))
                return false;

            // 比较字段（名称+类型）
            var fields1 = GetAllFields(type1);
            var fields2 = GetAllFields(type2);

            if (fields1.Count != fields2.Count)
                return false;

            var fieldComparer = new FieldEqualityComparer();
            return fields1.OrderBy(f => f.Name).SequenceEqual(fields2.OrderBy(f => f.Name), fieldComparer);
        }

        // 辅助比较器
        private class PropertyEqualityComparer : IEqualityComparer<PropertyInfo>
        {
            public bool Equals(PropertyInfo? x, PropertyInfo? y)
            {
                if (x == null || y == null) return false;

                return x.Name == y.Name &&
                       x.PropertyType == y.PropertyType &&
                       x.CanRead == y.CanRead &&
                       x.CanWrite == y.CanWrite;
            }

            public int GetHashCode(PropertyInfo obj)
            {
                return HashCode.Combine(obj.Name, obj.PropertyType);
            }
        }

        private class FieldEqualityComparer : IEqualityComparer<FieldInfo>
        {
            public bool Equals(FieldInfo? x, FieldInfo? y)
            {
                if (x == null || y == null) return false;

                return x.Name == y.Name && x.FieldType == y.FieldType;
            }

            public int GetHashCode(FieldInfo obj)
            {
                return HashCode.Combine(obj.Name, obj.FieldType);
            }
        }
    }
}
