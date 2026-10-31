using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;

namespace BaseCore.DBCore.Method
{
    public class ModelAssemblyLoader
    {
        /// <summary>
        /// 获取所有 .model.dll 文件的命名空间列表
        /// </summary>
        /// <param name="directoryPath">要扫描的目录路径（默认为当前程序集所在目录）</param>
        /// <returns>命名空间列表</returns>
        public static List<string> GetModelNamespaces(string? directoryPath = null)
        {
            if (string.IsNullOrEmpty(directoryPath))
            {
                directoryPath = AppDomain.CurrentDomain.BaseDirectory;
            }

            var namespaces = new List<string>();
            var modelDlls = Directory.GetFiles(directoryPath, "*.model.dll", SearchOption.TopDirectoryOnly);

            foreach (var dllPath in modelDlls)
            {
                try
                {
                    var assembly = Assembly.LoadFrom(dllPath);
                    var types = assembly.GetTypes();
                    var assemblyNamespaces = types.Select(t => t.Namespace)
                                                   .Where(ns => !string.IsNullOrEmpty(ns))
                                                   .Select(ns => ns ?? string.Empty)
                                                   .Distinct();
                    namespaces.AddRange(assemblyNamespaces);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"加载程序集失败: {dllPath}, 错误: {ex.Message}");
                }
            }

            return [.. namespaces.Distinct()];
        }

        /// <summary>
        /// 获取所有 .model.dll 文件的程序集列表
        /// </summary>
        /// <param name="directoryPath">要扫描的目录路径（默认为当前程序集所在目录）</param>
        /// <returns>程序集列表</returns>
        public static List<Assembly> GetModelAssemblies(string? directoryPath = null)
        {
            if (string.IsNullOrEmpty(directoryPath))
            {
                directoryPath = AppDomain.CurrentDomain.BaseDirectory;
            }

            var assemblies = new List<Assembly>();
            var modelDlls = Directory.GetFiles(directoryPath, "*.model.dll", SearchOption.TopDirectoryOnly);

            var allModels = modelDlls;

            foreach (var dllPath in allModels)
            {
                try
                {
                    var assembly = Assembly.LoadFrom(dllPath);
                    assemblies.Add(assembly);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"加载程序集失败: {dllPath}, 错误: {ex.Message}");
                }
            }

            return assemblies;
        }

        /// <summary>
        /// 同时获取命名空间列表和程序集列表
        /// </summary>
        public static (List<string> Namespaces, List<Assembly> Assemblies) GetModelNamespacesAndAssemblies(string? directoryPath = null)
        {
            if (string.IsNullOrEmpty(directoryPath))
            {
                directoryPath = AppDomain.CurrentDomain.BaseDirectory;
            }

            var namespaces = new List<string>();
            var assemblies = new List<Assembly>();
            var modelDlls = Directory.GetFiles(directoryPath, "*.model.dll", SearchOption.TopDirectoryOnly);

            foreach (var dllPath in modelDlls)
            {
                try
                {
                    var assembly = Assembly.LoadFrom(dllPath);
                    assemblies.Add(assembly);

                    var types = assembly.GetTypes();
                    var assemblyNamespaces = types.Select(t => t.Namespace)
                                                   .Where(ns => !string.IsNullOrEmpty(ns))
                                                   .Select(ns => ns ?? string.Empty)
                                                   .Distinct();
                    namespaces.AddRange(assemblyNamespaces);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"加载程序集失败: {dllPath}, 错误: {ex.Message}");
                }
            }

            return (namespaces.Distinct().ToList(), assemblies);
        }
    }
}
