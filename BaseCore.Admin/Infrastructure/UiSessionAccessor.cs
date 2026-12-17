namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 当前请求/电路上的界面会话访问器（Scoped）。
    /// </summary>
    /// <remarks>
    /// 会话 ID 来自 Cookie 写入的 Claim（<see cref="UiClaims.SessionId"/>），真正的令牌在 Redis。
    /// 每次组件事件都读 Redis 太浪费，所以这里做了一层作用域内缓存：
    /// 一个 Blazor Server 电路（或一次 SSR 请求）内只读一次，登出/续期时由 <see cref="Invalidate"/> 主动失效。
    /// </remarks>
    public sealed class UiSessionAccessor(
        UiSessionStore Store,
        AuthenticationStateProvider AuthenticationStateProvider,
        IHttpContextAccessor HttpContextAccessor,
        PersistentComponentState PersistentState,
        ILogger<UiSessionAccessor> Logger)
    {
        /// <summary>预渲染 → 交互式电路传递会话 ID 时用的持久化状态键</summary>
        private const string SessionIdStateKey = "BaseCore.Admin.SessionId";

        private UiSession? _session;
        private string? _sessionId;
        private bool _loaded;
        private bool _persistRegistered;

        /// <summary>当前会话 ID（未登录返回 null）</summary>
        public async Task<string?> GetSessionIdAsync()
        {
            // 已经解析过就直接复用：PersistentComponentState.TryTakeFromJson 是「取一次就没了」，
            // 若每次都重新解析，第二次起就会拿到 null，表现为“界面里第一个请求正常、之后全 401”。
            if (!string.IsNullOrWhiteSpace(_sessionId))
            {
                return _sessionId;
            }

            // ⓪ 交互式电路阶段：HttpContextAccessor 能拿到 HttpContext，但它是电路创建时那个
            //    「无身份」的上下文（实测 HttpContext != null、IsAuthenticated == false、Claims 为空），
            //    AuthenticationStateProvider 同样拿不到登录身份。所以会话 ID 必须由预渲染阶段经
            //    PersistentComponentState 带进电路，否则界面里所有接口调用都会被判成未登录。
            if (PersistentState.TryTakeFromJson<string>(SessionIdStateKey, out var persisted)
                && !string.IsNullOrWhiteSpace(persisted))
            {
                _sessionId = persisted;
                return persisted;
            }

            // ① 有 HttpContext 时优先用它：登录/登出端点、静态 SSR 阶段都走这里，
            //    而且 ServerAuthenticationStateProvider 在非 Razor 组件的 DI 作用域里会直接抛异常。
            var httpContext = HttpContextAccessor.HttpContext;
            var fromHttp = httpContext?.User?.FindFirst(UiClaims.SessionId)?.Value;
            if (!string.IsNullOrWhiteSpace(fromHttp))
            {
                // 预渲染阶段把会话 ID 交给即将启动的交互式电路。
                RegisterPersist(fromHttp);
                _sessionId = fromHttp;
                return fromHttp;
            }

            // ② 交互式渲染阶段没有 HttpContext，只能从组件的认证状态里拿
            try
            {
                var state = await AuthenticationStateProvider.GetAuthenticationStateAsync();
                var sid = state.User?.FindFirst(UiClaims.SessionId)?.Value;
                if (string.IsNullOrWhiteSpace(sid))
                {
                    Logger.LogDebug(
                        "界面会话诊断：认证状态里没有 {Claim}。HttpContext={(HasHttpContext)}, IsAuthenticated={(IsAuthenticated)}, Claims=[{Claims}]",
                        UiClaims.SessionId,
                        httpContext is not null,
                        state.User?.Identity?.IsAuthenticated,
                        string.Join(",", state.User?.Claims.Select(c => c.Type) ?? Array.Empty<string>()));
                }
                _sessionId = string.IsNullOrWhiteSpace(sid) ? null : sid;
                return sid;
            }
            catch (InvalidOperationException ex)
            {
                Logger.LogDebug(ex, "界面会话诊断：AuthenticationStateProvider 在此作用域不可用（HttpContext={HasHttpContext}）", httpContext is not null);
                return null;
            }
            catch (Exception ex)
            {
                Logger.LogError(ex, "界面会话诊断：读取认证状态失败（HttpContext={HasHttpContext}）", httpContext is not null);
                return null;
            }
        }

        /// <summary>取当前会话（已登录但会话过期时返回 null）</summary>
        public async Task<UiSession?> GetAsync()
        {
            if (_loaded && _session is not null)
            {
                return _session;
            }

            // 只有“成功拿到会话”才记为已加载：预渲染阶段的页面作用域可能既没有 HttpContext、
            // 也拿不到组件认证状态（此时 Session 为 null），若把 null 也缓存下来，
            // 交互式电路里的同一次调用就会一直返回 null，表现为“登录后所有列表都 401”。
            var sessionId = await GetSessionIdAsync();
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                Logger.LogWarning("BCSESS GetAsync 无会话 id");
                return null;
            }

            _session = await Store.GetAsync(sessionId);
            _loaded = true;
            return _session;
        }

        /// <summary>
        /// 从存储里重新读一次会话（不吃电路内缓存）。
        /// </summary>
        /// <remarks>
        /// 令牌续期会改写别的请求/别的电路里的会话副本；如果继续用 <see cref="GetAsync"/> 的电路内缓存，
        /// 就会拿着“已过期的访问令牌 + 已被用掉的刷新令牌”去请求，服务端只能回 403「令牌无效」，
        /// 界面再据此判定登录失效——这正是“登录后没多久就提示令牌失效”的根因之一。
        /// 每次发接口请求前用这个方法取一次最新会话（一次 Redis GET 的成本，远低于一次失败的接口调用）。
        /// </remarks>
        public async Task<UiSession?> GetFreshAsync()
        {
            var sessionId = await GetSessionIdAsync();
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return null;
            }

            var session = await Store.GetAsync(sessionId);
            if (session is not null)
            {
                _session = session;
                _loaded = true;
            }

            return session;
        }

        /// <summary>写入会话（登录、刷新令牌后调用）</summary>
        public async Task SaveAsync(UiSession session)
        {
            var sessionId = await GetSessionIdAsync();
            if (string.IsNullOrWhiteSpace(sessionId))
            {
                return;
            }

            _session = session;
            _loaded = true;
            await Store.SaveAsync(sessionId, session);
        }

        /// <summary>丢弃缓存（登出、会话失效后调用）</summary>
        public void Invalidate()
        {
            _session = null;
            _loaded = false;
        }

        /// <summary>
        /// 预渲染阶段登记持久化：把会话 ID 写进页面状态，交互式电路启动后取回。
        /// </summary>
        private void RegisterPersist(string sessionId)
        {
            if (_persistRegistered)
            {
                return;
            }

            _persistRegistered = true;
            try
            {
                PersistentState.RegisterOnPersisting(() =>
                {
                    PersistentState.PersistAsJson(SessionIdStateKey, sessionId);
                    return Task.CompletedTask;
                });
            }
            catch (InvalidOperationException ex)
            {
                // 不在预渲染阶段（例如登录/登出这种纯 HTTP 端点）时不允许登记，忽略即可。
                Logger.LogDebug(ex, "界面会话：当前作用域不支持持久化组件状态，跳过会话 ID 传递。");
            }
        }
    }
}
