using Furion;
using Microsoft.Extensions.Configuration;

namespace BaseCore
{
    /// <summary>
    /// 配置读取的<b>唯一入口</b>。
    /// <para>
    /// 历史上各处直接调 Furion 的 <c>App.GetConfig&lt;T&gt;(path)</c>（自有代码 45 处）：它每次都会走一遍
    /// Furion 的配置后置处理，且在没有宿主的场景（控制台自检、设计时、装配早期）会抛空引用。
    /// 这里统一改为读 <see cref="App.Configuration"/>（同样是 <c>IConfiguration</c> 语义），并做三件事：
    /// </para>
    /// <list type="number">
    /// <item>配置不存在时返回 <c>default</c>，由调用方给默认值（不再依赖 Furion 的异常语义）；</item>
    /// <item>宿主未初始化时静默返回 <c>default</c>，让自检工具能安全地反射调用这些 Helper；</item>
    /// <item>未来换配置源（Consul/Nacos/环境变量前缀）只需改这一个文件。</item>
    /// </list>
    /// </summary>
    public static class ConfigAccessor
    {
        /// <summary>
        /// 读取配置节点并绑定为 <typeparamref name="T"/>；节点不存在或绑定失败返回 <c>default(T)</c>。
        /// <para>与旧写法 <c>App.GetConfig&lt;T&gt;(path)</c> 保持同一个调用形状，便于逐处替换。</para>
        /// </summary>
        public static T Get<T>(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return default!;
            }

            try
            {
                var configuration = App.Configuration;
                if (configuration is null)
                {
                    return default!;
                }

                var section = configuration.GetSection(path);
                return section.Exists() ? section.Get<T>()! : default!;
            }
            catch
            {
                // 宿主未初始化 / 配置源异常：返回默认值，让调用方走自己的兜底分支。
                return default!;
            }
        }

        /// <summary>
        /// 读取配置节点；缺失时返回 <paramref name="fallback"/>。
        /// </summary>
        public static T Get<T>(string path, T fallback)
        {
            var value = Get<T>(path);
            return value is null ? fallback : value;
        }

        /// <summary>
        /// 读取字符串配置；缺失或为空白时返回 <paramref name="fallback"/>。
        /// </summary>
        public static string GetString(string path, string fallback)
        {
            var value = Get<string>(path);
            return string.IsNullOrWhiteSpace(value) ? fallback : value;
        }
    }
}
