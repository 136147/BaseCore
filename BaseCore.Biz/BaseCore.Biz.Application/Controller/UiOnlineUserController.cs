using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using Furion.FriendlyException;
using Microsoft.Extensions.DependencyInjection;
using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 在线用户：平台看平台自己的在线用户（SYS_ONLINE.TENANTID = PLATFORM），租户看本租户的在线用户。
    /// </summary>
    /// <remarks>
    /// 作用域由登录身份决定，不由界面传参决定：
    /// ①平台管理员（IsPlatformUser=true）默认 PLATFORM，平台「基础数据」页带 X-Act-Tenant=BASEDATA 时是模板租户；
    /// ②租户用户只能看到自己租户的行——不用请求头，避免伪造 X-Act-Tenant 越权看别家的在线用户。
    ///
    /// 强制下线 = 在线行置下线 + 作废该账号在「本租户 + 该设备类型」下的登录缓存（含会话段的所有会话），
    /// 被下线的浏览器下一次接口调用就会 401，管理后台的会话轮询会把界面切到登录页。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "在线用户", Description = "查看在线用户与强制下线")]
    public class UiOnlineUserController(ISqlSugarClient Db, LoginCacheService LoginCacheService, IServiceProvider Provider) : IDynamicApiController
    {
        /// <summary>
        /// 当前作用域的在线用户（分页：默认每页 15 条，最多 200 条）
        /// </summary>
        [HttpPost]
        public async Task<UiOnlineUserPageOutDto> List(UiOnlineUserQueryDto? request = null)
        {
            request ??= new UiOnlineUserQueryDto();
            // 标准网格组件（EntityCrud）下发的是框架统一的 queryParams.filedParams（列名 + 条件类型），
            // 这里翻成本接口的强类型条件，这样在线用户页可以直接用通用网格，而不用再养一套自己的查询。
            ApplyFiledParams(request);
            var scope = CurrentScope();

            var pageIndex = request.PageIndex <= 0 ? 1 : request.PageIndex;
            var pageSize = request.PageSize <= 0 ? 15 : Math.Min(request.PageSize, 200);

            // 自愈：老版本把「设备索引 2 小时就过期 / 索引还没写好」误判成「已登出」，
            // 把正常在线的行置成了 Offline，而这一行再也不会自己回到 Online，
            // 用户明明还在用，在线用户页却一条都没有。查询时顺手把这类行修回来。
            await ReviveMisjudgedRowsAsync(scope);

            var rows = await Db.Queryable<SysOnline>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.OnlineStatus == OnlineStatusEnum.Online && x.TenantId == scope)
                .OrderBy(x => x.LoginTime, OrderByType.Desc)
                .ToListAsync();

            if (rows.Count == 0)
            {
                return new UiOnlineUserPageOutDto { PageIndex = 1, PageSize = pageSize };
            }

            // SYS_ONLINE 只有 UserId：账号 / 姓名要回 SYS_USER 取（平台管理员的用户行也在这张表，TENANTID=PLATFORM）
            var userIds = rows.Where(x => x.UserId is > 0).Select(x => x.UserId!.Value).Distinct().ToList();
            var users = userIds.Count == 0
                ? []
                : await Db.Queryable<SysUser>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted && userIds.Contains(x.Id))
                    .ToListAsync();
            var userMap = users.ToDictionary(x => x.Id, x => x);

            var keyword = request.Keyword?.Trim();
            // 查询行（表头下那一排查询框）的逐字段条件：与关键字不同，这几个是「各查各的」，
            // 有值才参与过滤，空值等于不限制
            var accountFilter = NormalizeFilter(request.Account);
            var userNameFilter = NormalizeFilter(request.UserName);
            var ipFilter = NormalizeFilter(request.ClientIp);
            var deviceIdFilter = NormalizeFilter(request.DeviceId);
            var deviceTypeFilter = request.DeviceType;
            // 令牌条件：只比对开头（管理员通常只粘贴令牌前几十位），完整令牌同样命中
            var tokenFilter = NormalizeFilter(request.Token);
            // 手动加出来的列（浏览器信息 / 地理位置 / 会话标识 / 刷新令牌）也给条件，
            // 不然「列设置」里能勾查询、框里输了却不过滤，等于骗人
            var userAgentFilter = NormalizeFilter(request.UserAgent);
            var locationFilter = NormalizeFilter(request.Location);
            var sessionIdFilter = NormalizeFilter(request.SessionId);
            var refreshTokenFilter = NormalizeFilter(request.RefreshToken);
            // 时间列的条件一律是 [from, to)：按日期查当天 = from 当天零点、to 次日零点
            var loginFrom = request.LoginTimeFrom;
            var loginTo = request.LoginTimeTo;
            var activeFrom = request.LastActiveFrom;
            var activeTo = request.LastActiveTo;
            var filtered = new List<UiOnlineUserOutDto>(rows.Count);
            foreach (var row in rows)
            {
                userMap.TryGetValue(row.UserId ?? 0, out var user);

                if (!string.IsNullOrWhiteSpace(keyword))
                {
                    var hit = (user?.UserCode?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (user?.UserName?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (row.ClientIp?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false)
                        || (row.DeviceId?.Contains(keyword, StringComparison.OrdinalIgnoreCase) ?? false);
                    if (!hit)
                    {
                        continue;
                    }
                }

                if (accountFilter is not null && !(user?.UserCode?.Contains(accountFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }

                if (userNameFilter is not null && !(user?.UserName?.Contains(userNameFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }

                if (ipFilter is not null && !(row.ClientIp?.Contains(ipFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }

                if (deviceIdFilter is not null && !(row.DeviceId?.Contains(deviceIdFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }

                if (deviceTypeFilter is { } wantedType && row.DeviceType != wantedType)
                {
                    continue;
                }

                // 按令牌查：JWT 的头部（前 24 个字符，含 alg/typ）每个令牌都一样，前缀匹配会把所有会话都命中，
                // 所以统一走 TokenMatches：完整令牌 / 中间一段 / 直接粘贴列表里的掩码（前 14 位…后 6 位）都能定位。
                if (tokenFilter is not null && !TokenMatches(row.Token, tokenFilter))
                {
                    continue;
                }

                // 手动列的条件：与上面几个文本条件同一口径（包含匹配、忽略大小写），空值不限制
                if (userAgentFilter is not null
                    && !(row.UserAgent?.Contains(userAgentFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }

                if (locationFilter is not null
                    && !(row.Location?.Contains(locationFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }

                if (sessionIdFilter is not null
                    && !(row.SessionId?.Contains(sessionIdFilter, StringComparison.OrdinalIgnoreCase) ?? false))
                {
                    continue;
                }

                if (refreshTokenFilter is not null && !TokenMatches(row.RefreshToken, refreshTokenFilter))
                {
                    continue;
                }

                // 时间列：登录时间 / 最后活跃（列表按登录时间倒序，所以这两列以前不给查，
                // 现在列设置里能勾「查询」，查询行给日期框：单日=当天，范围=起止两天都含）
                if (!InRange(row.LoginTime == default ? null : row.LoginTime, loginFrom, loginTo))
                {
                    continue;
                }

                if (!InRange(row.LastActiveTime, activeFrom, activeTo))
                {
                    continue;
                }

                filtered.Add(new UiOnlineUserOutDto
                {
                    Id = row.Id,
                    UserId = row.UserId,
                    Account = user?.UserCode,
                    UserName = user?.UserName,
                    TenantId = row.TenantId,
                    DeviceType = row.DeviceType,
                    DeviceTypeText = DeviceTypeText(row.DeviceType),
                    LoginTime = row.LoginTime == default ? null : row.LoginTime,
                    LastActiveTime = row.LastActiveTime,
                    ClientIp = row.ClientIp,
                    UserAgent = row.UserAgent,
                    Location = row.Location,
                    SessionId = row.SessionId,
                    DeviceId = row.DeviceId,
                    UiSessionId = row.UiSessionId,
                    Token = MaskToken(row.Token),
                    RefreshToken = MaskToken(row.RefreshToken)
                });
            }

            // 幽灵行清理：浏览器早就关了、界面会话也过期了，但 SYS_ONLINE 这一行还挂着 Online。
            // 判定优先看「这一行自己的界面会话」UISESSIONID（登录时写入、与设备索引无关）：
            // 设备索引会被同设备下一次登录覆盖，昨天那行去查索引只会读到今天的活会话，永远清不掉。
            // 老数据没有 UISESSIONID 的才回落到设备索引三态（false=死、null=无法判定）。
            // 取不到实现（宿主没接管理界面）时跳过，行为与从前一致。
            var probe = Provider.GetService<IUiOnlineSessionProbe>();
            if (probe is not null && filtered.Count > 0)
            {
                // 判活顺序：界面会话 → 设备索引 → 登录缓存（见 IsRowAliveByCacheAsync 的说明）。
                var aliveFlags = await Task.WhenAll(filtered.Select(x => IsRowAliveByCacheAsync(probe, x)));
                var deadIds = new List<decimal>();
                for (var i = 0; i < filtered.Count; i++)
                {
                    if (aliveFlags[i] == false)
                    {
                        deadIds.Add(filtered[i].Id);
                    }
                }

                if (deadIds.Count > 0)
                {
                    await Db.Updateable<SysOnline>()
                        .SetColumns(x => new SysOnline { OnlineStatus = OnlineStatusEnum.Offline })
                        .Where(x => deadIds.Contains(x.Id) && x.OnlineStatus == OnlineStatusEnum.Online)
                        .ExecuteCommandAsync();

                    filtered = filtered.Where(x => !deadIds.Contains(x.Id)).ToList();
                }
            }

            var totalCount = filtered.Count;
            var totalPages = pageSize <= 0 ? 0 : (int)Math.Ceiling(totalCount / (double)pageSize);
            if (totalPages > 0 && pageIndex > totalPages)
            {
                pageIndex = totalPages;
            }

            var pageRows = filtered.Skip((pageIndex - 1) * pageSize).Take(pageSize).ToList();

            // 「过期时间」= 这条界面对话还能活多久（空闲超时口径），只给当页算：
            // 整表可能几百行，每行打一次 Redis 不值得；翻页时再算当页即可。
            await FillSessionExpireAsync(pageRows);

            return new UiOnlineUserPageOutDto
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = totalCount,
                TotalPages = totalPages,
                Datas = pageRows
            };
        }

        /// <summary>
        /// 给当页在线行回填「过期时间」：优先读界面会话（<c>UiSession:{sid}</c>）的滑动过期时间，
        /// 取不到（老数据没有 SessionId、或没接管理界面）再退回登录缓存的剩余有效期。
        /// </summary>
        private async Task FillSessionExpireAsync(List<UiOnlineUserOutDto> rows)
        {
            if (rows.Count == 0)
            {
                return;
            }

            var probe = Provider.GetService<IUiOnlineSessionProbe>();
            var expires = await Task.WhenAll(rows.Select(x => ResolveSessionExpireTimeAsync(probe, x)));
            var now = DateTime.Now;
            for (var i = 0; i < rows.Count; i++)
            {
                rows[i].SessionExpireTime = expires[i];
                // 剩余时长（分钟，向上取整）：过期时间只是给人看的绝对时刻，管理员通常问的是「还能挂多久」
                rows[i].SessionRemainingMinutes = expires[i] is null
                    ? null
                    : (int?)Math.Max(0, Math.Ceiling((expires[i]!.Value - now).TotalMinutes));
            }
        }

        /// <summary>
        /// 强制下线：在线行置下线 + 作废该账号在本租户、该设备类型下的登录会话
        /// </summary>
        [HttpPost]
        public async Task<bool> Offline(UiOnlineUserOfflineDto request)
        {
            var scope = CurrentScope();

            var row = await Db.Queryable<SysOnline>()
                .ForPlatform()
                .Where(x => x.Id == request.Id && !x.IsDeleted)
                .FirstAsync();

            if (row is null)
            {
                throw Oops.Oh("在线记录不存在，可能已经下线了。");
            }

            if (!string.Equals(row.TenantId, scope, StringComparison.OrdinalIgnoreCase))
            {
                throw Oops.Oh("没有权限操作其它租户的在线用户。");
            }

            // 同步在线行：标离线 + 记下线时间 + 清掉令牌。
            // 令牌留着没有意义（缓存已作废，它再也换不到新令牌），留着反而让「在线用户」里
            // 还能按令牌查到一条已经下线的会话，容易误判。
            var now = Db.GetDate();
            await Db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline
                {
                    OnlineStatus = OnlineStatusEnum.Offline,
                    LogoutTime = now,
                    // 实体上这两个是 string（不可空列），清空写成空串：MaskToken 会把空串当没值显示成「—」
                    Token = string.Empty,
                    RefreshToken = string.Empty
                })
                .Where(x => x.Id == row.Id)
                .ExecuteCommandAsync();

            // 只删登录缓存：被下线的浏览器下一次请求就会拿到 401，界面随之退出
            if (row.UserId is > 0 && !string.IsNullOrWhiteSpace(row.TenantId))
            {
                await LoginCacheService.RevokeUserSessionsAsync(row.TenantId!, row.UserId!.Value, row.DeviceType, null);

                // 光删缓存不够：被踢的页面要等下一次接口调用（刷新/查询/轮询）拿 401 才会跳登录页，
                // 用户看到的现象就是「强制下线了但对方没反应」。这里再走界面工程的 SignalR 推送出口，
                // 该账号在本租户下的所有在线页面立刻弹「已被管理员强制下线」。
                // 推送器由 Web 宿主注册（IUiForceLogoutPusher），取不到就退回只删缓存的老行为。
                var pusher = Provider.GetService<IUiForceLogoutPusher>();
                if (pusher is not null)
                {
                    await pusher.KickUserAsync(row.TenantId!, row.UserId!.Value, "账号已被管理员强制下线，本页即将退出。");
                }
            }

            return true;
        }

        /// <summary>
        /// 当前作用域：平台身份 PLATFORM（基础数据页按 X-Act-Tenant 走模板租户），租户身份固定为本租户
        /// </summary>
        private static string CurrentScope()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatformUser)
            {
                var tenantCode = HttpContextHelper.TenantId;
                if (string.IsNullOrWhiteSpace(tenantCode))
                {
                    throw Oops.Oh("当前登录身份没有租户上下文，无法查看在线用户。");
                }

                return tenantCode!;
            }

            var actTenant = HttpContextHelper.ActTenantId;
            return string.IsNullOrWhiteSpace(actTenant) ? "PLATFORM" : actTenant!;
        }

        /// <summary>
        /// 把被误标成「离线」的在线行改回在线。
        /// </summary>
        /// <remarks>
        /// 判定条件很保守，只认「界面上确实还挂着活会话」这一条：
        /// 设备索引存在、且它指向的界面会话还在。管理员强制下线 / 正常登出都会解绑设备索引，
        /// 所以不会把真正已下线的行又拉回来。
        /// </remarks>
        private async Task ReviveMisjudgedRowsAsync(string scope)
        {
            var probe = Provider.GetService<IUiOnlineSessionProbe>();
            if (probe is null)
            {
                // 宿主没接管理界面（没有界面会话可查）：保持原行为，不动数据
                return;
            }

            var offlined = await Db.Queryable<SysOnline>()
                .ForPlatform()
                .Where(x => !x.IsDeleted
                    && x.TenantId == scope
                    && x.OnlineStatus == OnlineStatusEnum.Offline
                    && ((x.UiSessionId != null && x.UiSessionId != "")
                        || (x.DeviceId != null && x.DeviceId != ""))
                    && x.LogoutTime == null
                    && x.LoginTime > DateTime.Now.AddDays(-7))
                .OrderBy(x => x.LoginTime, OrderByType.Desc)
                .Take(50)
                .ToListAsync();
            if (offlined.Count == 0)
            {
                return;
            }

            var reviveIds = new List<decimal>();
            foreach (var item in offlined)
            {
                if (await IsRowAliveAsync(probe, item.UiSessionId, item.DeviceId) == true)
                {
                    reviveIds.Add(item.Id);
                }
            }

            if (reviveIds.Count == 0)
            {
                return;
            }

            await Db.Updateable<SysOnline>()
                .SetColumns(x => new SysOnline { OnlineStatus = OnlineStatusEnum.Online })
                .Where(x => reviveIds.Contains(x.Id))
                .ExecuteCommandAsync();
        }

        /// <summary>
        /// 判定一条在线记录的界面会话是否还活着（true=活、false=死、null=无法判定）。
        /// </summary>
        /// <remarks>
        /// 优先看这一行自己的 <see cref="SysOnline.UiSessionId"/>（登录时写入）：
        /// 设备索引 <c>UiDevice:{deviceId}</c> 会被同设备下一次登录覆盖，
        /// 用它判定「昨天那行今天还在不在」只会读到今天的活会话，永远判不死。
        /// 老数据没有 UiSessionId 的、以及纯接口登录的行才回落到设备索引三态。
        /// </remarks>
        private static async Task<bool?> IsRowAliveAsync(IUiOnlineSessionProbe probe, string? uiSessionId, string? deviceId)
        {
            if (!string.IsNullOrWhiteSpace(uiSessionId))
            {
                return await probe.IsSessionActiveAsync(uiSessionId);
            }

            return await probe.IsDeviceActiveAsync(deviceId);
        }

        /// <summary>
        /// 判活（带登录缓存兜底）：界面会话 / 设备索引都判不了时，按登录缓存是否还在来判。
        /// </summary>
        /// <remarks>
        /// 手机 App 与外部接口客户端也会上报 <c>deviceid</c>（设备单点登录要用），但它们从不写
        /// <c>UiSession:</c> / <c>UiDevice:</c>，于是 <see cref="IsRowAliveAsync"/> 对这类行永远返回
        /// <c>null</c>（无法判定 → 保留），退出登录之后那一行就一直挂在在线列表里。
        /// 登录缓存（<c>LoginCache:{租户}:{用户}:{设备类型}:{会话}</c>）就是令牌本身的生命周期：
        /// 登出、被挤下线、空闲超时、Redis 键过期，缓存都会没；缓存没了就不用再等它自己过期。
        /// 反过来缓存还在就绝不判死——App 被强杀后令牌依然有效，用户重开就还是同一个人在线。
        /// </remarks>
        private async Task<bool?> IsRowAliveByCacheAsync(IUiOnlineSessionProbe probe, UiOnlineUserOutDto row)
        {
            var bySession = await IsRowAliveAsync(probe, row.UiSessionId, row.DeviceId);
            if (bySession is not null)
            {
                return bySession;
            }

            // 租户/用户/会话段缺一就拼不出登录缓存键：判不了，保留这一行（与从前一致）
            if (string.IsNullOrWhiteSpace(row.TenantId) || (row.UserId ?? 0) <= 0 || string.IsNullOrWhiteSpace(row.SessionId))
            {
                return null;
            }

            var expireAt = LoginCacheService.GetSessionExpireAt(row.TenantId!, row.UserId!.Value, row.DeviceType, row.SessionId);
            return expireAt is not null;
        }

        /// <summary>
        /// 令牌掩码：保留前 14 位与后 6 位，中间省略（完整令牌只存库、不下发到浏览器）
        /// </summary>
        private static string? MaskToken(string? token)
        {
            if (string.IsNullOrWhiteSpace(token))
            {
                return null;
            }

            var value = token.Trim();
            return value.Length <= 24 ? value : $"{value[..14]}…{value[^6..]}";
        }

        /// <summary>
        /// 令牌匹配：完整令牌 / 中间任意一段 / 直接粘贴列表里看到的掩码（「前 14 位…后 6 位」）。
        /// 不用前缀匹配——JWT 的头部（alg/typ）和 payload 开头的 claim URI 区在多份令牌之间是相同的，
        /// 前缀或过短片段会同时命中一批会话；掩码则按「开头 + 结尾」两头卡。
        /// </summary>
        private static bool TokenMatches(string? token, string? filter)
        {
            if (string.IsNullOrWhiteSpace(token) || string.IsNullOrWhiteSpace(filter))
            {
                return false;
            }

            var value = token.Trim();
            var keyword = filter.Trim();

            var ellipsis = keyword.IndexOf('…');
            if (ellipsis < 0)
            {
                return value.Contains(keyword, StringComparison.Ordinal);
            }

            var head = keyword[..ellipsis].Trim();
            var tail = keyword[(ellipsis + 1)..].Trim();
            if (head.Length == 0 && tail.Length == 0)
            {
                return false;
            }

            var headOk = head.Length == 0 || value.StartsWith(head, StringComparison.Ordinal);
            var tailOk = tail.Length == 0 || value.EndsWith(tail, StringComparison.Ordinal);
            return headOk && tailOk;
        }

        /// <summary>
        /// 查询行里的文本条件：去空格，空串当「不限制」（返回 null）
        /// </summary>
        private static string? NormalizeFilter(string? value)
            => string.IsNullOrWhiteSpace(value) ? null : value.Trim();

        /// <summary>
        /// 把框架标准列表的 <c>queryParams.filedParams</c> 翻成本接口的强类型查询条件
        /// </summary>
        /// <remarks>
        /// 通用网格（EntityCrud）不知道自己驱动的是哪个接口，只会按约定下发
        /// <c>{ filedName, filedValue, conditionalType }</c>：文本条件 conditionalType=Like(1)、
        /// 下拉条件 Equal(0)、时间列按日期/范围是 RangeDate(17)，值形如
        /// <c>yyyy-MM-dd HH:mm:ss|yyyy-MM-dd HH:mm:ss</c>（单边可以是空串）。
        /// 这里把它写成和手写查询同一套字段，于是「表格上的查询行」「网格上面的快捷查询」
        /// 「列设置里勾了查询的列」全都不用再单独适配。
        /// </remarks>
        private static void ApplyFiledParams(UiOnlineUserQueryDto request)
        {
            var parameters = request.QueryParams?.FiledParams;
            if (parameters is null || parameters.Count == 0)
            {
                return;
            }

            foreach (var parameter in parameters)
            {
                var name = parameter.FiledName?.Trim();
                if (string.IsNullOrWhiteSpace(name))
                {
                    continue;
                }

                var value = parameter.FiledValue?.Trim();
                if (string.IsNullOrWhiteSpace(value))
                {
                    continue;
                }

                switch (name.ToLowerInvariant())
                {
                    case "keyword":
                        request.Keyword = value;
                        break;
                    case "account":
                        request.Account = value;
                        break;
                    case "username":
                        request.UserName = value;
                        break;
                    case "clientip":
                    case "ip":
                        request.ClientIp = value;
                        break;
                    case "deviceid":
                        request.DeviceId = value;
                        break;
                    case "devicetype":
                    case "devicetypetext":
                        // 设备类型列显示的是文案、值是数字：两种名字都收，只认得出数字的
                        if (int.TryParse(value, out var deviceType) && Enum.IsDefined(typeof(DeviceTypeEnum), deviceType))
                        {
                            request.DeviceType = (DeviceTypeEnum)deviceType;
                        }

                        break;
                    case "token":
                        request.Token = value;
                        break;
                    case "refreshtoken":
                        request.RefreshToken = value;
                        break;
                    case "useragent":
                        request.UserAgent = value;
                        break;
                    case "location":
                        request.Location = value;
                        break;
                    case "sessionid":
                        request.SessionId = value;
                        break;
                    case "logintime":
                        ReadDateRange(parameter, out var loginFrom, out var loginTo);
                        request.LoginTimeFrom = loginFrom;
                        request.LoginTimeTo = loginTo;
                        break;
                    case "lastactivetime":
                        ReadDateRange(parameter, out var activeFrom, out var activeTo);
                        request.LastActiveFrom = activeFrom;
                        request.LastActiveTo = activeTo;
                        break;
                }
            }
        }

        /// <summary>
        /// 读时间列条件：RangeDate 的「from|to」或单日（<c>yyyy-MM-dd</c>，按一整天算）
        /// </summary>
        private static void ReadDateRange(FiledParam parameter, out DateTime? from, out DateTime? to)
        {
            from = null;
            to = null;

            var value = parameter.FiledValue?.Trim();
            if (string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            var parts = value.Split('|', StringSplitOptions.TrimEntries);
            var start = parts.Length > 0 ? ParseDate(parts[0]) : null;
            var end = parts.Length > 1 ? ParseDate(parts[1]) : null;

            // 只有一个值：按「当天」处理（from=当天零点、to=次日零点），和查询行里单日选择一致
            if (parts.Length == 1 && start is { } single)
            {
                from = single;
                to = single.AddDays(1);
                return;
            }

            from = start;
            to = end;
        }

        /// <summary>宽松解析日期/时间串（只有日期时按当天零点）</summary>
        private static DateTime? ParseDate(string? value)
            => DateTime.TryParse(value, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.None, out var parsed)
                ? parsed
                : null;

        /// <summary>
        /// 时间列的条件判定：区间是 [from, to)。
        /// 两头都不给就是不限制；给了条件但这一行时间为空，算不命中。
        /// to 用「不含」是因为按日期查当天要包含一整天：from=当天零点、to=次日零点。
        /// </summary>
        private static bool InRange(DateTime? value, DateTime? from, DateTime? to)
        {
            if (from is null && to is null)
            {
                return true;
            }

            if (value is null || value == default)
            {
                return false;
            }

            if (from is { } min && value.Value < min)
            {
                return false;
            }

            if (to is { } max && value.Value >= max)
            {
                return false;
            }

            return true;
        }

        /// <summary>
        /// 会话的过期时间 = 登录缓存（Redis）这条会话的剩余有效期换算成的绝对时间。
        /// 登录缓存是滑动过期的：只要还在调接口，TTL 就一直往后推，所以这一列始终等于「最后一次活动 + 空闲时限」；
        /// 键已经不在了（登出 / 被挤下线 / 空闲超时）返回 null，界面显示成「已失效」。
        /// </summary>
        /// <summary>
        /// 解析一行的「过期时间」：优先界面会话的滑动过期时间，退回登录缓存的剩余有效期
        /// </summary>
        private async Task<DateTime?> ResolveSessionExpireTimeAsync(IUiOnlineSessionProbe? probe, UiOnlineUserOutDto row)
        {
            try
            {
                // 有新数据（登录时写入的界面会话 id）就以它为准：它与设备、与谁后登录都无关。
                if (probe is not null && !string.IsNullOrWhiteSpace(row.UiSessionId))
                {
                    return await probe.GetSessionExpireAtBySessionIdAsync(row.UiSessionId);
                }

                // 老数据没有界面会话 id：才回落到设备索引（浏览器界面登录的 UiSession 滑动 TTL）。
                // 注意：设备索引命中不了有两种情况，必须分开处理——
                //   ① 界面会话已经没了（空闲超时/被踢/Redis 重建）：下面回落到登录缓存通常也是空的，显示“—”；
                //   ② 压根不是界面登录：手机 App / 外部系统现在也会上报 DeviceId（设备单点登录要用），
                //      但它们从来不写 UiSession 与 UiDevice，设备索引永远是空 —— 以前这里直接 return null，
                //      结果这类在线行的「过期时间 / 剩余时长」永远是空的。它们只有令牌生命周期，回落到登录缓存即可。
                if (probe is not null && !string.IsNullOrWhiteSpace(row.DeviceId))
                {
                    var fromDevice = await probe.GetSessionExpireAtAsync(row.DeviceId);
                    if (fromDevice is not null)
                    {
                        return fromDevice;
                    }
                }

                if (string.IsNullOrWhiteSpace(row.TenantId) || (row.UserId ?? 0) <= 0)
                {
                    return null;
                }

                // 没有界面会话（App / 纯接口登录，或界面会话已失效）：看登录缓存的剩余有效期（令牌生命周期）
                return LoginCacheService.GetSessionExpireAt(row.TenantId!, row.UserId!.Value, row.DeviceType, row.SessionId);
            }
            catch
            {
                // 过期时间只是辅助信息，Redis 抖动不该让整页列表失败
                return null;
            }
        }

        /// <summary>
        /// 设备类型说明（列表展示用）
        /// </summary>
        private static string DeviceTypeText(DeviceTypeEnum deviceType) => deviceType switch
        {
            DeviceTypeEnum.Web => "网页端",
            DeviceTypeEnum.Ios => "iOS端",
            DeviceTypeEnum.Android => "Android端",
            DeviceTypeEnum.Pc => "PC客户端",
            DeviceTypeEnum.TV => "TV客户端",
            DeviceTypeEnum.PAD => "PAD客户端",
            DeviceTypeEnum.Sys => "后台管理端",
            _ => deviceType.ToString()
        };
    }
}
