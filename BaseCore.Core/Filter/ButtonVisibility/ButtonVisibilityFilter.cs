using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Model;
using BaseCore.Core.Filter.OperationLog;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace BaseCore.Core.Filter.ButtonVisibility;

/// <summary>
/// 按钮「是否启用」的服务端兜底：菜单管理里把节点停用（或停用它的上级）后，它的接口也一并拒绝。
/// </summary>
/// <remarks>
/// <para>
/// 语义是「功能关掉」，不是「没授权给某人」。普通用户的权限码里本来就已经不含停用的按钮
/// （见 <c>SysMenuService.GetPermissionCodesByIds</c> 的 <c>IsEnabled</c> 过滤与停用子树判定），
/// 但超管直通，所以这里必须再兜一层，否则「停用」对超管等于没关。
/// </para>
/// <para>
/// <b>「是否可见」不在这里拦</b>：它是界面显示开关（关掉 = 前端不渲染这个按钮），
/// 授权与接口照常——真要把功能关掉请用「是否启用 / 停用」。
/// </para>
/// <para>
/// 放在动作过滤器而不是鉴权链路里，是因为 <c>JwtHandler</c> 被 <c>ArchitectureTests.Auth_pipeline_is_cache_only</c>
/// 约定为「只读 Redis 登录缓存、不回查数据库」；这里查库 + 30 秒缓存，改完菜单最多半分钟生效。
/// 查不到按钮、或读库失败都按「启用」处理——宁可多放行一次，也不要因为一次读库异常把整站接口打死。
/// </para>
/// </remarks>
public sealed class ButtonVisibilityFilter : IAsyncActionFilter
{
    /// <summary>权限码 →（是否已被「停用」关掉, 过期时间）</summary>
    private static readonly ConcurrentDictionary<string, (bool Hidden, DateTime ExpireAt)> HiddenCache = new(StringComparer.OrdinalIgnoreCase);

    private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

    /// <inheritdoc />
    public async Task OnActionExecutionAsync(ActionExecutingContext context, ActionExecutionDelegate next)
    {
        if (!await IsButtonHiddenAsync(context.HttpContext))
        {
            await next();
            return;
        }

        context.Result = BuildForbiddenResult(GetRequiredCodes(context.HttpContext));
    }

    /// <summary>本次请求命中的按钮里，是否有已被「停用」的（节点自身或任一祖先 IsEnabled=false）</summary>
    private static async Task<bool> IsButtonHiddenAsync(HttpContext httpContext)
    {
        var wanted = GetRequiredCodes(httpContext);
        if (wanted.Count == 0)
        {
            return false;
        }

        var isPlatform = httpContext.User.HasClaim(TokenEnum.IsPlatformUser, "true");

        try
        {
            var now = DateTime.UtcNow;
            var missing = new List<string>();
            foreach (var code in wanted)
            {
                if (HiddenCache.TryGetValue(KeyOf(isPlatform, code), out var cached) && cached.ExpireAt > now)
                {
                    if (cached.Hidden)
                    {
                        return true;
                    }

                    continue;
                }

                missing.Add(code);
            }

            if (missing.Count == 0)
            {
                return false;
            }

            using var db = ConnInit.GetDbNew();
            // 停用要有「整棵子树」语义：停用父页签 = 它下面的按钮全部失效。
            // 菜单表很小（几百行），一次取全量在内存里算出停用子树，比在 SQL 里递归省事也更快。
            List<MenuNode> nodes;
            if (isPlatform)
            {
                nodes = (await db.Queryable<PlatMenu>().NotDel()
                        .Select(x => new { x.Id, x.MstId, x.IsEnabled, x.Type, x.PermissionCode })
                        .ToListAsync())
                    .Select(x => new MenuNode(x.Id, x.MstId, x.IsEnabled, x.Type, x.PermissionCode))
                    .ToList();
            }
            else
            {
                nodes = (await db.Queryable<SysMenu>().NotDel()
                        .Select(x => new { x.Id, x.MstId, x.IsEnabled, x.Type, x.PermissionCode })
                        .ToListAsync())
                    .Select(x => new MenuNode(x.Id, x.MstId, x.IsEnabled, x.Type, x.PermissionCode))
                    .ToList();
            }

            var hiddenCodes = ResolveDisabledCodes(nodes, missing);

            var hidden = new HashSet<string>(hiddenCodes, StringComparer.OrdinalIgnoreCase);
            var expireAt = DateTime.UtcNow.Add(CacheTtl);
            foreach (var code in missing)
            {
                HiddenCache[KeyOf(isPlatform, code)] = (hidden.Contains(code), expireAt);
            }

            return wanted.Any(hidden.Contains);
        }
        catch (Exception ex)
        {
            // 降级：读不到菜单状态就按「启用」处理，不让一次读库失败阻断整站接口
            Console.WriteLine($"[ButtonVisibility] 读取按钮停用状态失败：{ex.Message}");
            return false;
        }
    }

    /// <summary>本次请求需要的权限码（由 <c>JwtHandler.AuthorizeEndpointAsync</c> 解析后放进 Items）</summary>
    private static List<string> GetRequiredCodes(HttpContext httpContext)
    {
        if (httpContext.Items.TryGetValue(OperationLogFilter.PermissionCodesItemKey, out var value)
            && value is IEnumerable<string> codes)
        {
            return codes.Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }

        return new List<string>();
    }
    private static string KeyOf(bool isPlatform, string code) => (isPlatform ? "plat:" : "sys:") + code;

    /// <summary>菜单节点的最小投影：算停用子树只需要这几列</summary>
    private sealed record MenuNode(decimal Id, decimal MstId, bool IsEnabled, SysMenuEnum Type, string? PermissionCode);

    /// <summary>
    /// 在 <paramref name="wanted"/> 里挑出「自己被停用、或祖先被停用」的按钮权限码。
    /// </summary>
    private static List<string> ResolveDisabledCodes(List<MenuNode> nodes, List<string> wanted)
    {
        var disabled = new HashSet<decimal>(nodes.Where(x => !x.IsEnabled).Select(x => x.Id));
        if (disabled.Count > 0)
        {
            var byParent = nodes.GroupBy(x => x.MstId)
                .ToDictionary(g => g.Key, g => g.Select(x => x.Id).ToList());
            var queue = new Queue<decimal>(disabled);
            while (queue.Count > 0)
            {
                if (!byParent.TryGetValue(queue.Dequeue(), out var children))
                {
                    continue;
                }

                foreach (var child in children)
                {
                    if (disabled.Add(child))
                    {
                        queue.Enqueue(child);
                    }
                }
            }
        }

        var wantedSet = new HashSet<string>(wanted, StringComparer.OrdinalIgnoreCase);
        return nodes
            .Where(x => x.Type == SysMenuEnum.Button
                        && !string.IsNullOrWhiteSpace(x.PermissionCode)
                        && wantedSet.Contains(x.PermissionCode!.Trim())
                        && disabled.Contains(x.Id))
            .Select(x => x.PermissionCode!)
            .ToList();
    }

    /// <summary>按钮被停用时的响应：403 + 统一信封，界面据此提示「该操作已在菜单管理中被停用」</summary>
    private static IActionResult BuildForbiddenResult(IReadOnlyList<string> codes)
    {
        var code = codes.Count > 0 ? codes[0] : string.Empty;
        var message = $"该操作已在菜单管理中被停用：{code}";
        return new ObjectResult(new
        {
            succeeded = false,
            code = StatusCodes.Status403Forbidden,
            message,
            data = (object?)null
        })
        {
            StatusCode = StatusCodes.Status403Forbidden
        };
    }
}
