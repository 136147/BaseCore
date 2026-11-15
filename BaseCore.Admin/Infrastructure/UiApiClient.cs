using System.Collections.Concurrent;
using System.Net.Http.Headers;

namespace BaseCore.Admin.Infrastructure
{
    /// <summary>
    /// 界面调用框架 API 的统一客户端。
    /// </summary>
    /// <remarks>
    /// 三条硬约束：
    /// ① 一律走 HTTP，不注入框架的 Service/SqlSugarClient —— 框架的租户过滤依赖
    ///    <c>App.HttpContext</c>，在 Blazor 交互式渲染里没有 HttpContext，直接查库会跨租户泄漏；
    ///    走 HTTP 能让请求重新回到管道里，<c>JwtHandler</c> 才能做登录校验与权限码校验。
    /// ② 令牌只从服务端 Redis 取，绝不进浏览器脚本。
    /// ③ 令牌续期靠框架回写的响应头（<c>access-token</c> / <c>x-access-token</c>），
    ///    界面无感续期，不需要前端处理刷新逻辑。
    /// </remarks>
    public sealed class UiApiClient(
        IHttpClientFactory HttpClientFactory,
        UiSessionAccessor SessionAccessor,
        UiSessionStore Store,
        UiEndpointResolver EndpointResolver,
        UiSessionEvents SessionEvents,
        UiAlertService Alerts,
        ILogger<UiApiClient> Logger)
    {
        /// <summary>注册在 <c>IHttpClientFactory</c> 的客户端名称</summary>
        public const string HttpClientName = "BaseCore.Admin.Api";

        /// <summary>框架回写的新访问令牌响应头</summary>
        public const string TokenHeader = "access-token";

        /// <summary>框架回写的新刷新令牌响应头</summary>
        public const string RefreshTokenHeader = "x-access-token";

        /// <summary>
        /// 请求时携带刷新令牌用的请求头名。
        /// </summary>
        /// <remarks>
        /// 名字必须是 <c>X-Authorization</c>：框架的
        /// <c>JWTEncryption.AutoRefreshToken</c> 就是从这个头里取刷新令牌
        /// （见 Furion/Furion.Extras.Authentication.JwtBearer/JWTEncryption.cs 的
        /// <c>GetJwtBearerToken(httpContext, "X-Authorization", ...)</c>）。
        /// 不带它时，访问令牌一过期，<c>JwtHandler.HandleAsync</c> 的自动续期必然失败，
        /// 于是每个请求都拿到 403「令牌无效，请登录后访问」。
        /// </remarks>
        public const string RefreshRequestHeader = "X-Authorization";

        /// <summary>
        /// 框架判定“令牌不可用”时的固定消息片段。
        /// </summary>
        /// <remarks>
        /// 只有命中这些片段才清会话；403「禁止访问」（权限不足）不清会话，
        /// 否则用户点一次没有权限的按钮就被踢下线。
        /// </remarks>
        private static readonly string[] TokenRejectedKeywords =
        [
            "令牌无效",
            "Token已过期",
            "无效的Token",
            "授权已失效",
            "未提供访问令牌",
            "未认证或登录已失效",
            "请登录后访问"
        ];

        private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web)
        {
            PropertyNameCaseInsensitive = true
        };

        /// <summary>按会话隔离的续期重试闸门（见 <see cref="RenewalGateAsync"/>）</summary>
        private static readonly ConcurrentDictionary<string, SemaphoreSlim> RenewalGates = new(StringComparer.Ordinal);

        /// <summary>
        /// 「以模板租户身份工作」的开关：有值时随每个请求发 <c>X-Act-Tenant</c> 头
        /// </summary>
        /// <remarks>
        /// 只有平台「基础数据」页会设置它（值为 <c>BASEDATA</c>），用于让服务端把这次请求当成模板租户的请求：
        /// 查询按租户严格过滤、新增的行也落到模板租户。
        /// 页面必须在 <c>DisposeAsync</c> 里清空——否则同一条电路里后续页面会带着这个身份去读写模板租户。
        /// </remarks>
        public string? ActTenantId { get; set; }

        /// <summary>
        /// 身份开关的归属标记：由设置 ActTenantId 的页面自己写入。
        /// 页面 Dispose 时只有归属仍是自己才允许清空，否则「基础数据页之间互相跳转」会把新页面的开关抹掉
        /// （旧组件在新页面 OnInitialized 之后才 Dispose，无脑清空会让列表查成空）。
        /// </summary>
        public string? ActTenantOwner { get; set; }

        /// <summary>
        /// 请求头：把「当前菜单里配置的名称」带给服务端，落进操作日志的「业务模块」列。
        /// </summary>
        /// <remarks>
        /// 服务端只能按控制器名推导「模块」，垃圾站（<c>/api/UiRecycle/*</c>）被所有网格页共用，
        /// 光看模块名看不出这次恢复/永久删除是哪个业务页面做的。菜单名可改、可按租户不同，
        /// 所以由界面在主布局导航时写入（<see cref="MainLayout"/>）并随每个请求带上。
        /// </remarks>
        public const string BizModuleHeader = "X-Op-BizModule";

        /// <summary>
        /// 当前页面的菜单名称（由主布局在导航时写入，随每个请求作为 <see cref="BizModuleHeader"/> 发出）。
        /// </summary>
        public string? BizModule { get; set; }

        /// <summary>
        /// 同一会话里「接口路径 + 请求体」完全相同的在途请求表。
        /// </summary>
        /// <remarks>
        /// 为什么放在客户端这一层：界面上几十个按钮最终都走 <see cref="PostAsync{T}"/>，
        /// 逐个给按钮加 <c>disabled</c> 一定会有漏网的；而且「连点两下」在第一下还没回来时，
        /// 第二下产生的是<b>完全相同</b>的请求，服务端只能靠去重兜底（返回 429）。
        /// 在这里合并成一次调用，用户既不会看到重复的结果，服务端也不会被打两次。
        /// 泛型按 T 分开存，避免不同类型的响应互相干扰。
        /// </remarks>
        private static class InFlight<T>
        {
            /// <summary>key = 身份标记|路径|请求体JSON</summary>
            public static readonly ConcurrentDictionary<string, Task<UiApiResult<T>>> Requests = new(StringComparer.Ordinal);
        }

        /// <summary>
        /// 在途合并的键：租户身份 + 路径 + 请求体。
        /// </summary>
        /// <returns>返回 <c>null</c> 表示这次请求无法序列化、不参与合并</returns>
        private string? BuildInFlightKey(string path, object? body)
        {
            try
            {
                var json = body is null ? string.Empty : JsonSerializer.Serialize(body, JsonOptions);
                return (ActTenantId ?? "-") + "|" + path + "|" + json;
            }
            catch (Exception)
            {
                // 请求体里有不该序列化的东西（流、代理对象）：这次不合并，照常发送
                return null;
            }
        }

        /// <summary>以当前用户身份调用（自动带令牌、自动续期）</summary>
        public async Task<UiApiResult<T>> PostAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default)
        {
            var inFlightKey = BuildInFlightKey(path, body);
            if (inFlightKey is null)
            {
                return await PostCoreAsync<T>(path, body, cancellationToken);
            }

            var requests = InFlight<T>.Requests;
            if (requests.TryGetValue(inFlightKey, out var running) && !running.IsCompleted)
            {
                // 同样的请求正在飞：直接等它的结果，不再重复发一份（这就是「防两次点击」的第一道闸）
                Logger.LogDebug("界面接口 {Path} 已有相同请求在途，复用其结果（防重复提交）", path);
                return await running;
            }

            var task = PostCoreAsync<T>(path, body, cancellationToken);
            requests[inFlightKey] = task;

            try
            {
                return await task;
            }
            finally
            {
                requests.TryRemove(new KeyValuePair<string, Task<UiApiResult<T>>>(inFlightKey, task));
            }
        }

        /// <summary>真正发请求的实现（令牌、续期、401 处理都在这里，不含在途合并）</summary>
        private async Task<UiApiResult<T>> PostCoreAsync<T>(string path, object? body, CancellationToken cancellationToken)
        {
            var session = await SessionAccessor.GetFreshAsync();
            if (session is null || string.IsNullOrWhiteSpace(session.Token))
            {
                // 会话已经不在（服务端会话被清、登出、过期）：直接通知布局弹窗 + 倒计时跳登录页，
                // 而不是让每个页面各自显示一行“登录状态已失效”的红字。
                SessionEvents.NotifyExpired();
                return Unauthorized<T>("登录状态已失效，请重新登录。");
            }

            // 访问令牌临近过期时先主动换令牌：框架的自动续期只在“已过期后的第一个请求”才生效，
            // 那个请求本身仍然是失败的（403），界面表现为“刷新一下就掉登录”。
            session = await EnsureFreshTokenAsync(session, cancellationToken);

            var result = await SendWithSessionAsync<T>(path, body, session, cancellationToken);
            if (result.Code is StatusCodes.Status401Unauthorized or StatusCodes.Status403Forbidden)
            {
                // 令牌被框架判定无效时留下指纹，便于定位“会话里的令牌到底怎么了”。
                Logger.LogWarning("界面调用 {Path} 被拒绝：code={Code} message={Message} token(len={Length}, prefix={Prefix}) refresh(len={RefreshLength})",
                    path, result.Code, result.Message, session.Token.Length, session.Token[..Math.Min(12, session.Token.Length)], session.RefreshToken?.Length ?? 0);
            }

            if (!IsTokenRejected(result))
            {
                return result;
            }

            // 并发续期容错：一个页面往往同时发出多个请求（网格、元数据、偏好、权限），
            // 而服务端的刷新令牌是一次性的（JWTEncryption.Exchange 会把用过的刷新令牌加入黑名单）。
            // 访问令牌一过期，只有抢到刷新令牌的那个请求能换到新令牌，其余都会被判定“令牌无效”。
            // 所以不能一看到 403 就清会话，否则用户会被莫名踢下线。
            // 先重读会话，若别的请求已经换到新令牌，就用新令牌把这次请求重试一遍；
            // 只有重试仍然被判定令牌无效（刷新令牌也过期或被吊销）才真的清会话。
            var gate = await RenewalGateAsync(cancellationToken);
            try
            {
                var current = await SessionAccessor.GetFreshAsync();
                if (current is not null
                    && !string.IsNullOrWhiteSpace(current.Token)
                    && !string.Equals(current.Token, session.Token, StringComparison.Ordinal))
                {
                    var retried = await SendWithSessionAsync<T>(path, body, current, cancellationToken);
                    if (!IsTokenRejected(retried))
                    {
                        return retried;
                    }
                }

                SessionAccessor.Invalidate();
                // 会话真的失效了：广播出去，由布局弹窗提示并在 5 秒后跳登录页，
                // 而不是让每个页面各自显示一行“登录状态已失效”的红字。
                SessionEvents.NotifyExpired();
                return result;
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>在此之前多久开始主动续期</summary>
        private static readonly TimeSpan RenewAheadWindow = TimeSpan.FromMinutes(2);

        /// <summary>
        /// 访问令牌临近过期时先换一对新令牌（主动续期）。
        /// </summary>
        /// <remarks>
        /// 框架的自动续期有两个先天限制：①只在访问令牌已过期时生效，那一次请求本身仍然是失败的；
        /// ②新令牌靠响应头回传，服务端到服务端的调用不一定拿得到。
        /// 所以这里在“距过期不足 2 分钟”时先调一次显式续期接口，把新令牌写回会话；
        /// 之后的请求自然带上新令牌，用户感觉不到过期。
        /// 续期失败不阻断请求：旧令牌还在有效期内，等真的过期了还有 401 兜底那条路。
        /// </remarks>
        private async Task<UiSession> EnsureFreshTokenAsync(UiSession session, CancellationToken cancellationToken)
        {
            if (session.ExpiresAtUtc == default || string.IsNullOrWhiteSpace(session.RefreshToken))
            {
                return session;
            }

            if (session.ExpiresAtUtc - DateTime.UtcNow > RenewAheadWindow)
            {
                return session;
            }

            var gate = await RenewalGateAsync(cancellationToken);
            try
            {
                var current = await SessionAccessor.GetFreshAsync();
                if (current is null || string.IsNullOrWhiteSpace(current.Token))
                {
                    return session;
                }

                // 并发的其它请求已经续期过，直接用最新会话
                if (current.ExpiresAtUtc != default && current.ExpiresAtUtc - DateTime.UtcNow > RenewAheadWindow)
                {
                    return current;
                }

                if (string.IsNullOrWhiteSpace(current.RefreshToken))
                {
                    return current;
                }

                var renewed = await PostAnonymousAsync<JsonElement>("/api/Auth/Renew", new Dictionary<string, object?>
                {
                    ["accessToken"] = current.Token,
                    ["refreshToken"] = current.RefreshToken
                }, cancellationToken);

                if (!renewed.Succeeded
                    || renewed.Data.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
                {
                    return current;
                }

                var token = renewed.Data.TryGetProperty("token", out var tokenValue) ? tokenValue.GetString() : null;
                if (string.IsNullOrWhiteSpace(token))
                {
                    return current;
                }

                var newRefreshToken = renewed.Data.TryGetProperty("refreshToken", out var refreshValue) ? refreshValue.GetString() : null;
                var minutes = renewed.Data.TryGetProperty("expiredTime", out var expireValue) && expireValue.TryGetInt32(out var parsed) ? parsed : 0;

                current.Token = token;
                if (!string.IsNullOrWhiteSpace(newRefreshToken))
                {
                    current.RefreshToken = newRefreshToken;
                }

                current.ExpiresAtUtc = DateTime.UtcNow.AddMinutes(minutes > 0 ? minutes : 10);
                await SessionAccessor.SaveAsync(current);

                Logger.LogInformation("界面令牌已主动续期，新到期时间 {Expires:u}", current.ExpiresAtUtc);
                return current;
            }
            catch (Exception ex)
            {
                // 续期只是优化：失败就继续用旧令牌，真过期了还有 401 → 弹窗 → 登录页那条兜底。
                Logger.LogWarning(ex, "界面令牌主动续期失败，本次请求继续使用旧令牌");
                return session;
            }
            finally
            {
                gate.Release();
            }
        }

        /// <summary>
        /// 同一会话的并发续期重试只能一个一个来：并发重试会把同一个刷新令牌用两次，
        /// 反而把刚换到的新令牌也判成无效。
        /// </summary>
        private async Task<SemaphoreSlim> RenewalGateAsync(CancellationToken cancellationToken)
        {
            var sessionId = await SessionAccessor.GetSessionIdAsync();
            var gate = RenewalGates.GetOrAdd(string.IsNullOrWhiteSpace(sessionId) ? "-" : sessionId, _ => new SemaphoreSlim(1, 1));
            await gate.WaitAsync(cancellationToken);
            return gate;
        }

        /// <summary>用指定会话发一次请求（重试时用最新会话重建请求对象）</summary>
        private async Task<UiApiResult<T>> SendWithSessionAsync<T>(string path, object? body, UiSession session, CancellationToken cancellationToken)
        {
            using var request = BuildRequest(path, body);
            request.Headers.TryAddWithoutValidation("Authorization", ToBearer(session.Token));
            AddRefreshToken(request, session);

            // 平台「基础数据」页按模板租户身份读写（服务端只认 BASEDATA 这一个值）
            if (!string.IsNullOrWhiteSpace(ActTenantId))
            {
                request.Headers.TryAddWithoutValidation("X-Act-Tenant", ActTenantId);
            }

            return await SendAsync<T>(request, cancellationToken);
        }

        /// <summary>匿名调用（登录、验证码等不需要令牌的接口）</summary>
        public async Task<UiApiResult<T>> PostAnonymousAsync<T>(string path, object? body = null, CancellationToken cancellationToken = default)
        {
            using var request = BuildRequest(path, body);
            return await SendAsync<T>(request, cancellationToken);
        }

        /// <summary>
        /// 显式带令牌调用（登录流程中 Cookie 尚未建立时使用：拉导航菜单、读个人资料）。
        /// </summary>
        public async Task<UiApiResult<T>> PostWithTokenAsync<T>(string path, object? body, string token, CancellationToken cancellationToken = default)
        {
            using var request = BuildRequest(path, body);
            request.Headers.TryAddWithoutValidation("Authorization", ToBearer(token));
            return await SendAsync<T>(request, cancellationToken);
        }

        /// <summary>框架的 <c>JwtHandler</c> 会把 <c>Bearer </c> 前缀剥离令牌，这里统一补上</summary>
        private static string ToBearer(string token)
            => token.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase) ? token : "Bearer " + token;

        /// <summary>上传文件（multipart/form-data，其余字段随表单一起提交）</summary>
        public async Task<UiApiResult<T>> PostFormAsync<T>(string path, Dictionary<string, string>? fields, Stream file, string fileName, string? contentType = null, CancellationToken cancellationToken = default)
        {
            var session = await SessionAccessor.GetFreshAsync();
            if (session is null || string.IsNullOrWhiteSpace(session.Token))
            {
                SessionEvents.NotifyExpired();
                return Unauthorized<T>("登录状态已失效，请重新登录。");
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, BuildUri(path));
            AddBizModule(request);
            request.Headers.TryAddWithoutValidation("Authorization", ToBearer(session.Token));
            AddRefreshToken(request, session);

            var multipart = new MultipartFormDataContent();
            foreach (var (key, value) in fields ?? new Dictionary<string, string>())
            {
                multipart.Add(new StringContent(value ?? string.Empty), key);
            }

            var fileContent = new StreamContent(file);
            fileContent.Headers.ContentType = new MediaTypeHeaderValue(contentType ?? "application/octet-stream");
            multipart.Add(fileContent, "file", fileName);
            request.Content = multipart;

            var result = await SendAsync<T>(request, cancellationToken);
            if (IsTokenRejected(result))
            {
                // 上传的请求体是流，不能像普通请求那样重试；只要会话里的令牌已经被
                // 别的请求续期（当前令牌与本次发送的不一样），就不要清会话。
                var current = await SessionAccessor.GetFreshAsync();
                if (current is null || string.Equals(current.Token, session.Token, StringComparison.Ordinal))
                {
                    SessionAccessor.Invalidate();
                    SessionEvents.NotifyExpired();
                }
            }

            return result;
        }

        /// <summary>
        /// 带会话令牌下载文件（POST + 请求体，返回原始字节）。
        /// </summary>
        /// <remarks>
        /// 用于导出 Excel / 下载导入模板：这两个接口返回的是二进制文件，走不了
        /// <see cref="PostAsync{T}"/> 的 JSON 信封。必须用 POST —— 框架的动态 API 约定要求
        /// 所有动作都支持 POST，控制器里也不允许出现 GET 动作（<c>BaseCore.SelfTest</c> 会检查）。
        /// 浏览器里直接 <c>navigate</c> 到 <c>/api/...</c> 会 401（Cookie 身份只在 <c>/admin/**</c> 生效），
        /// 所以由界面层用会话令牌取回字节，再由 <c>/admin/api/transfer/*</c> 代理端点写给浏览器。
        /// </remarks>
        public async Task<UiDownloadResult?> DownloadAsync(string path, object? body = null, CancellationToken cancellationToken = default)
        {
            var (file, _) = await DownloadExAsync(path, body, cancellationToken);
            return file;
        }

        /// <summary>
        /// 与 <see cref="DownloadAsync"/> 相同，但失败时把后端的错误文案一起带回来。
        /// </summary>
        /// <remarks>
        /// 导出这类接口出错时（例如“导出数据超过 5000 行，请先筛选”）后端返回的是框架的 JSON 错误信封，
        /// 如果只返回 <c>null</c>，代理端点只能给浏览器一个空白的 502，用户完全不知道发生了什么。
        /// </remarks>
        public async Task<(UiDownloadResult? File, string? Error)> DownloadExAsync(string path, object? body = null, CancellationToken cancellationToken = default)
        {
            var session = await SessionAccessor.GetFreshAsync();
            if (session is null || string.IsNullOrWhiteSpace(session.Token))
            {
                SessionEvents.NotifyExpired();
                return (null, "登录状态已失效，请重新登录。");
            }

            session = await EnsureFreshTokenAsync(session, cancellationToken);

            using var request = BuildRequest(path, body);
            request.Headers.TryAddWithoutValidation("Authorization", ToBearer(session.Token));
            AddRefreshToken(request, session);

            try
            {
                using var response = await HttpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
                if (!response.IsSuccessStatusCode)
                {
                    // 失败响应也可能带着框架自动续期后的新令牌，先写回会话再返回
                    await CaptureRenewedTokenAsync(response, cancellationToken);
                    var errorText = await ReadErrorTextAsync(response, cancellationToken);
                    Logger.LogWarning("下载 {Path} 失败：status={Status} {Error}", path, (int)response.StatusCode, errorText);
                    return (null, errorText);
                }

                var bytes = await response.Content.ReadAsByteArrayAsync(cancellationToken);
                await CaptureRenewedTokenAsync(response, cancellationToken);
                var disposition = response.Content.Headers.ContentDisposition;
                return (new UiDownloadResult
                {
                    Bytes = bytes,
                    ContentType = response.Content.Headers.ContentType?.MediaType,
                    FileName = disposition?.FileNameStar ?? disposition?.FileName?.Trim('"'),
                }, null);
            }
            catch (HttpRequestException exception)
            {
                Logger.LogError(exception, "下载 {Path} 失败", path);
                return (null, "无法连接后端接口：" + exception.Message);
            }
            catch (TaskCanceledException)
            {
                Logger.LogWarning("下载 {Path} 超时", path);
                return (null, "下载超时，请重试。");
            }
        }

        /// <summary>
        /// 读失败响应的正文并尽量取成一句人话：框架的错误信封是 <c>{"message":"…"}</c>，
        /// 取不到就退回状态码，绝不把整段 HTML/堆栈丢给用户。
        /// </summary>
        private async Task<string?> ReadErrorTextAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            try
            {
                var text = await response.Content.ReadAsStringAsync(cancellationToken);
                if (string.IsNullOrWhiteSpace(text))
                {
                    return $"后端返回 {(int)response.StatusCode}，没有错误说明。";
                }

                using var document = System.Text.Json.JsonDocument.Parse(text);
                if (document.RootElement.TryGetProperty("message", out var message) && message.ValueKind == System.Text.Json.JsonValueKind.String)
                {
                    return message.GetString();
                }

                if (document.RootElement.TryGetProperty("errors", out var errors) && errors.ValueKind == System.Text.Json.JsonValueKind.Array)
                {
                    var list = errors.EnumerateArray()
                        .Where(x => x.ValueKind == System.Text.Json.JsonValueKind.String)
                        .Select(x => x.GetString())
                        .Where(x => !string.IsNullOrWhiteSpace(x))
                        .ToList();
                    if (list.Count > 0)
                    {
                        return string.Join("；", list!);
                    }
                }

                return text.Length > 500 ? text[..500] : text;
            }
            catch (System.Text.Json.JsonException)
            {
                return $"后端返回 {(int)response.StatusCode}，响应内容不是 JSON。";
            }
        }

        /// <summary>带上刷新令牌，让框架能在访问令牌过期时自动续期</summary>
        private static void AddRefreshToken(HttpRequestMessage request, UiSession session)
        {
            if (!string.IsNullOrWhiteSpace(session.RefreshToken))
            {
                request.Headers.TryAddWithoutValidation(RefreshRequestHeader, ToBearer(session.RefreshToken));
            }
        }

        /// <summary>判断响应是否属于“令牌不可用”（需要重新登录），而不是权限不足</summary>
        private static bool IsTokenRejected(UiApiResult result)
        {
            // 401 本身就意味着会话不可用了
            if (result.Code == StatusCodes.Status401Unauthorized)
            {
                return true;
            }

            if (string.IsNullOrWhiteSpace(result.Message))
            {
                return false;
            }

            var messageHitsTokenKeyword = TokenRejectedKeywords.Any(keyword => result.Message.Contains(keyword, StringComparison.OrdinalIgnoreCase));
            if (!messageHitsTokenKeyword)
            {
                return false;
            }

            // 403 不一定是“令牌无效”这一类；其它状态码（历史实现里 `Oops.Oh("无效的Token，请重新登录！")`
            // 会以业务异常码返回）只要消息命中令牌关键词，同样按“需要重新登录”处理——
            // 否则界面只弹一行红字，不会提示并切到登录页。
            return result.Code is StatusCodes.Status403Forbidden
                || result.Code is StatusCodes.Status400BadRequest or StatusCodes.Status500InternalServerError
                || result.Code >= 300;
        }

        private Uri BuildUri(string path)
        {
            var normalized = path.StartsWith('/') ? path : "/" + path;
            return new Uri(EndpointResolver.Resolve() + normalized);
        }

        private HttpRequestMessage BuildRequest(string path, object? body)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, BuildUri(path));
            AddBizModule(request);
            if (body is not null)
            {
                var json = JsonSerializer.Serialize(body, JsonOptions);
                request.Content = new StringContent(json, Encoding.UTF8, "application/json");
            }

            return request;
        }

        /// <summary>把当前页面的菜单名称带在请求头里（服务端据此写操作日志的「业务模块」列）</summary>
        /// <remarks>
        /// 必须百分号编码：菜单名是中文，而 HTTP 头只允许 ASCII，
        /// 直接塞中文会抛 <c>HttpRequestException: Request headers must contain only ASCII characters</c>（实测整个页面接口全挂）。
        /// 服务端用 <c>Uri.UnescapeDataString</c> 还原，见 OperationLogFilter.ResolveBizModule。
        /// </remarks>
        private void AddBizModule(HttpRequestMessage request)
        {
            var bizModule = BizModule?.Trim();
            if (!string.IsNullOrEmpty(bizModule))
            {
                request.Headers.TryAddWithoutValidation(BizModuleHeader, Uri.EscapeDataString(bizModule));
            }
        }

        private async Task<UiApiResult<T>> SendAsync<T>(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            try
            {
                using var response = await HttpClientFactory.CreateClient(HttpClientName).SendAsync(request, cancellationToken);
                var result = await ReadAsync<T>(response, cancellationToken);
                AttachOperationLogId(response, result);

                // 不管这次业务调用成功与否，都要把响应头里的新令牌写回会话。
                // 原因：框架的 JwtHandler 一旦用刷新令牌换过新令牌，旧刷新令牌就已经登记进黑名单
                // （JWTEncryption.Exchange 的行为），而失败响应里同样带着 access-token/x-access-token。
                // 只在成功时抓，会让会话里留下一个已作废的刷新令牌，等访问令牌到期时
                // /api/Auth/Renew 报“刷新令牌已失效，请重新登录”，界面就把用户踢回登录页。
                await CaptureRenewedTokenAsync(response, cancellationToken);

                // 失败统一弹「接口报错」对话框（固定宽度、带消息ID）；
                // 页面里不再各自 Toast.Danger(result.Message) —— 长文案在气泡里会被挤成一大坨。
                NotifyFailure(result);

                return result;
            }
            catch (HttpRequestException exception)
            {
                Logger.LogError(exception, "调用框架接口 {Path} 失败", request.RequestUri);
                return Failed<T>(StatusCodes.Status502BadGateway, "无法连接后端接口：" + exception.Message);
            }
            catch (TaskCanceledException)
            {
                return Failed<T>(StatusCodes.Status408RequestTimeout, "接口调用超时，请稍后重试。");
            }
        }

        /// <summary>
        /// 把服务端回写的「操作日志ID」（响应头 X-Op-Log-Id）带到结果里，并拼进错误文案。
        /// </summary>
        /// <remarks>
        /// 为什么拼进 Message：界面有几十处 <c>Toast.Danger(result.Message)</c>，逐个改容易漏；
        /// 在客户端统一追加一句「日志ID：…（可在操作日志按消息ID查询）」，报错时用户就有一条可查的线索，
        /// 不用再让对方复述“点了哪个按钮、当时是几点”。
        /// </remarks>
        private static void AttachOperationLogId<T>(HttpResponseMessage response, UiApiResult<T> result)
        {
            const string logIdHeader = "X-Op-Log-Id";

            if (result.Succeeded || !response.Headers.TryGetValues(logIdHeader, out var values))
            {
                return;
            }

            var logId = values.FirstOrDefault()?.Trim();
            if (string.IsNullOrWhiteSpace(logId))
            {
                return;
            }

            result.LogId = logId;
            if (result.Message?.Contains(logId, StringComparison.Ordinal) == true)
            {
                return;
            }

            var message = string.IsNullOrWhiteSpace(result.Message) ? "接口调用失败。" : result.Message.Trim();
            result.Message = $"{message}（日志ID：{logId}，可在「操作日志」按消息ID查询）";
        }

        /// <summary>
        /// 失败时弹「接口报错」对话框：消息ID 单独一行，错误原文放进固定宽度的滚动区。
        /// </summary>
        /// <remarks>
        /// 为什么统一在客户端这一层弹：界面有几十处失败分支，逐个改成弹窗既容易漏、口径也不一致。
        /// 401 不弹 —— 那是会话失效流程（“登录已过期”弹窗 + 跳登录页）负责的，这里再弹一个会把它盖住。
        /// </remarks>
        private void NotifyFailure<T>(UiApiResult<T> result)
        {
            if (result.Succeeded
                || result.Code == StatusCodes.Status401Unauthorized
                || result.Code == StatusCodes.Status429TooManyRequests)
            {
                return;
            }

            var message = string.IsNullOrWhiteSpace(result.Message) ? "接口调用失败，请稍后重试。" : result.Message.Trim();

            // 正文不再回显「（日志ID：…）」那句：ID 已经单独显示在对话框的最上面一行
            if (!string.IsNullOrWhiteSpace(result.LogId))
            {
                var tail = $"（日志ID：{result.LogId}，可在「操作日志」按消息ID查询）";
                if (message.EndsWith(tail, StringComparison.Ordinal))
                {
                    message = message[..^tail.Length].Trim();
                }
            }

            Alerts.Show(new UiAlertRequest("接口报错", message, result.LogId));
        }

        private static async Task<UiApiResult<T>> ReadAsync<T>(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            var content = await response.Content.ReadAsStringAsync(cancellationToken);
            if (string.IsNullOrWhiteSpace(content))
            {
                return new UiApiResult<T>
                {
                    Code = (int)response.StatusCode,
                    Succeeded = response.IsSuccessStatusCode,
                    Message = response.ReasonPhrase
                };
            }

            try
            {
                // 先按“信封”解析，Data 用 JsonElement? 承接，再单独转成 T。
                // 不能直接 Deserialize<UiApiResult<T>>：UiApiResult<T>.Data 声明成 T?，
                // 但对无约束泛型 T 来说 T? 不等同于 Nullable<T>——T=bool 时 Data 仍是非空 bool，
                // 遇到失败响应里的 "data":null 会抛
                // “The JSON value could not be converted to System.Boolean”，
                // 结果所有失败响应都被误报成“接口返回非预期格式：{...}”，真实的中文错误反而不见了。
                var envelope = JsonSerializer.Deserialize<UiApiResult<JsonElement?>>(content, JsonOptions);
                if (envelope is null)
                {
                    return Failed<T>((int)response.StatusCode, "接口返回内容无法解析。");
                }

                var data = default(T);
                if (envelope.Data is { } element
                    && element.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined))
                {
                    data = element.Deserialize<T>(JsonOptions);
                }

                return new UiApiResult<T>
                {
                    Code = envelope.Code == 0 ? (int)response.StatusCode : envelope.Code,
                    Succeeded = envelope.Succeeded,
                    Message = envelope.Message,
                    Timestamp = envelope.Timestamp,
                    Extras = envelope.Extras,
                    Data = data
                };
            }
            catch (JsonException)
            {
                return Failed<T>((int)response.StatusCode, "接口返回非预期格式：" + content[..Math.Min(content.Length, 200)]);
            }
        }

        /// <summary>把框架回写的新令牌写回服务端会话（无感续期）</summary>
        private async Task CaptureRenewedTokenAsync(HttpResponseMessage response, CancellationToken cancellationToken)
        {
            var newToken = ReadHeader(response, TokenHeader);
            if (string.IsNullOrWhiteSpace(newToken))
            {
                return;
            }

            var session = await SessionAccessor.GetFreshAsync();
            if (session is null || string.Equals(session.Token, newToken, StringComparison.Ordinal))
            {
                return;
            }

            session.Token = newToken;

            var newRefreshToken = ReadHeader(response, RefreshTokenHeader);
            if (!string.IsNullOrWhiteSpace(newRefreshToken))
            {
                session.RefreshToken = newRefreshToken;
            }

            var sessionId = await SessionAccessor.GetSessionIdAsync();
            if (!string.IsNullOrWhiteSpace(sessionId))
            {
                await Store.SaveAsync(sessionId, session, cancellationToken);
            }
        }

        private static string? ReadHeader(HttpResponseMessage response, string name)
        {
            return response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
        }

        private static UiApiResult<T> Failed<T>(int code, string message)
        {
            return new UiApiResult<T> { Code = code, Succeeded = false, Message = message };
        }

        private static UiApiResult<T> Unauthorized<T>(string message)
        {
            return Failed<T>(StatusCodes.Status401Unauthorized, message);
        }
    }
}
