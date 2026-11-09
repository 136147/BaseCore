using System;

namespace BaseCore.Core.Filter.DuplicateSubmit
{
    /// <summary>
    /// 标记该控制器/动作<b>不参与</b>「在途请求去重」。
    /// </summary>
    /// <remarks>
    /// 全局过滤器 <see cref="DuplicateSubmitFilter"/> 默认对所有写接口（POST/PUT/DELETE/PATCH）生效，
    /// 用来挡住「连点两下」「双击提交」造成的重复写入。
    /// 少数接口确实需要并发发出「同样内容」的请求时才标这个特性，例如：
    /// <list type="bullet">
    /// <item>分片上传/续传：同一路径、同一参数会被并发调用多次；</item>
    /// <item>令牌刷新（<c>/api/Auth/Renew</c>）：并发续期是有意为之，靠服务端自己的闸门收敛。</item>
    /// </list>
    /// </remarks>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = false, Inherited = true)]
    public sealed class DisableDuplicateSubmitAttribute : Attribute
    {
    }
}
