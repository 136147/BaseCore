using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Model;
using Furion;
using SqlSugar;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;

namespace BaseCore
{
    /// <summary>
    /// 当前请求生效的数据范围快照
    /// </summary>
    /// <remarks>
    /// 「生效」= 服务层真正要套过滤。为 false 表示不限制（未登录 / 平台管理员 / 超管 / 并集里含「全部」/ 用户与角色都没设置）。
    /// 用户级与角色级是<b>并行叠加</b>：两个来源的范围取并集，例如用户=组织、角色=本人 → 组织数据 ∪ 本人数据，
    /// 所以快照里同时保留 <see cref="Org"/> 与 <see cref="Self"/> 两个开关，而不是压成单一“最宽范围”。
    /// </remarks>
    public sealed class DataScopeSnapshot
    {
        /// <summary>是否要套范围过滤</summary>
        public bool Apply { get; init; }

        /// <summary>并集里是否含「本组织及下级」</summary>
        public bool Org { get; init; }

        /// <summary>并集里是否含「仅本人」</summary>
        public bool Self { get; init; }

        /// <summary>来源清单（用户级 / 角色级），便于排查「为什么看到这些行」</summary>
        public bool FromUser { get; init; }

        /// <summary>当前用户ID（「仅本人」用它匹配 CreatedId）</summary>
        public decimal UserId { get; init; }

        /// <summary>当前用户所属组织（0=未挂组织）</summary>
        public decimal OrgId { get; init; }

        /// <summary>「组织」范围下可见的组织ID集合（含本组织及所有下级）</summary>
        public IReadOnlyList<decimal> OrgIds { get; init; } = Array.Empty<decimal>();

        /// <summary>跳过或生效的原因，便于排查「为什么看不到数据」</summary>
        public string Reason { get; init; } = string.Empty;
    }

    /// <summary>
    /// 数据范围解析：把「登录用户 → 角色数据范围并集 → 可见组织集合」算出来，供查询管线使用
    /// </summary>
    /// <remarks>
    /// 设计要点（本实现的取舍，均有注释说明原因）：
    /// 1) **用户级与角色级并行**：SYS_USER.DATASCOPE 与 SYS_ROLE.DATASCOPE 两个来源的范围<b>取并集</b>，
    ///    例如用户=组织、角色=本人 → 组织数据与本人数据一起返回；用户不设置（0）时只看角色，
    ///    这样既能“按角色批量配”，也能“给个别用户单独加一档”，且不会互相覆盖。
    /// 2) **查询时解析，不写进令牌**：短 TTL 缓存（30 秒），改了角色范围/用户范围/用户组织后很快生效，
    ///    不需要重新登录，也不用担心「令牌里的旧范围」造成越权。
    /// 3) **跳过条件明确**：未登录、无用户、平台身份、超级管理员角色、并集里含「全部」、两个来源都没设置
    ///    —— 一律不加条件，保证平台管理、后台任务、登录前查询的行为与升级前完全一致。
    /// 4) **只做查询侧**：写操作越权（拿到 :upd 码改别组织行）不在本次范围，后续按方案第 3 步补。
    /// </remarks>
    public static class DataScopeContext
    {
        /// <summary>缓存时长：够短能及时生效，够长避免每页列表都查角色和组织</summary>
        private static readonly TimeSpan CacheTtl = TimeSpan.FromSeconds(30);

        /// <summary>
        /// 系统/主数据实体清单：这些表<b>永不</b>套数据范围
        /// </summary>
        /// <remarks>
        /// 原因：数据范围是“业务数据的可见性约束”，而系统表是登录后完成任何操作的前提——
        /// 一旦按组织过滤，一个「组织」范围的管理员会连自己的角色、菜单、字典、组织树都看不全，界面直接坏掉。
        /// 把清单集中放在这里（而不是给 15 个 Service 各写一遍 <c>IgnoreDataScope =&gt; true</c>），
        /// 是为了只有一处可审计的地方；个别 Service 仍可用 <c>IgnoreDataScope</c> 单独开关。
        /// </remarks>
        private static readonly HashSet<string> SystemEntityNames = new(StringComparer.OrdinalIgnoreCase)
        {
            nameof(SysUser), nameof(SysRole), nameof(SysRoleUser), nameof(SysRolePermission), nameof(SysUserPermission),
            nameof(SysOrg), nameof(SysMenu), nameof(SysMenuConfig), nameof(SysMenuConfigUser),
            nameof(SysParam), nameof(SysParamType), nameof(SysConfig),
            nameof(SysTenant), nameof(SysTenantUser), nameof(SysOnline),
            nameof(SysOperationLog), nameof(ApiAccessLog), nameof(SysBranding), nameof(SysUserGridPref),
            nameof(PlatMenu), nameof(PlatRole), nameof(PlatRoleUser), nameof(PlatRolePermission), nameof(PlatConfig),
        };

        /// <summary>
        /// 该实体是否属于“系统/主数据”，从而不参与数据范围过滤
        /// </summary>
        public static bool IsSystemEntity(Type entityType) => SystemEntityNames.Contains(entityType.Name);

        private static readonly ConcurrentDictionary<string, (DateTime ExpireAt, DataScopeSnapshot Snapshot)> Cache = new();

        /// <summary>
        /// 清空缓存（角色范围 / 用户组织 / 组织层级发生变更时调用）
        /// </summary>
        public static void InvalidateAll() => Cache.Clear();

        /// <summary>
        /// 解析当前请求的生效数据范围（带缓存）
        /// </summary>
        public static DataScopeSnapshot Resolve(ISqlSugarClient db)
        {
            var user = App.User;
            if (user?.Identity is not { IsAuthenticated: true })
            {
                return Skip("未登录");
            }

            var userId = HttpContextHelper.UserId;
            if (userId <= 0)
            {
                return Skip("无用户");
            }

            // 平台管理员本来就在“跨租户维护基础数据”，套组织范围只会把页面清空
            if (user.HasClaim(TokenEnum.IsPlatformUser, "true"))
            {
                return Skip("平台身份");
            }

            var tenantId = HttpContextHelper.DataTenantId;
            var key = $"{tenantId}|{userId}";

            if (Cache.TryGetValue(key, out var hit) && hit.ExpireAt > DateTime.UtcNow)
            {
                return hit.Snapshot;
            }

            var snapshot = Build(db, tenantId, userId);
            Cache[key] = (DateTime.UtcNow.Add(CacheTtl), snapshot);

            return snapshot;
        }

        private static DataScopeSnapshot Build(ISqlSugarClient db, string tenantId, decimal userId)
        {
            // 先取用户自身的组织与用户级数据范围：用户级（SYS_USER.DATASCOPE）与角色级并行生效，取并集
            var me = db.Queryable<SysUser>()
                .ForPlatform()
                .Where(x => x.Id == userId)
                .Select(x => new { x.OrgId, x.DataScope })
                .First();

            var scopes = new HashSet<DataScopeType>();
            if (me is not null && (me.DataScope == 1 || me.DataScope == 2 || me.DataScope == 4))
            {
                scopes.Add((DataScopeType)me.DataScope);
            }

            var fromUser = scopes.Count > 0;

            // 角色可能是租户自建的（TenantId=租户），也可能是内置全局角色（TenantId=""），
            // 令牌里的 roleIds 已经限定为“本人的角色”，这里按主键取即可，所以 ClearFilter 忽略租户过滤。
            var roleIds = HttpContextHelper.RoleIds;
            if (roleIds.Count > 0)
            {
                var roles = db.Queryable<SysRole>()
                    .ForPlatform()
                    .Where(x => !x.IsDeleted && roleIds.Contains(x.Id))
                    .Select(x => new { x.Id, x.IsSuperAdmin, x.DataScope })
                    .ToList();

                if (roles.Any(x => x.IsSuperAdmin))
                {
                    return Skip("超级管理员");
                }

                foreach (var role in roles)
                {
                    if (role.DataScope == DataScopeType.All || role.DataScope == DataScopeType.Org || role.DataScope == DataScopeType.Self)
                    {
                        scopes.Add(role.DataScope);
                    }
                }
            }

            if (scopes.Contains(DataScopeType.All))
            {
                return Skip("范围=全部");
            }

            if (scopes.Count == 0)
            {
                return Skip("未设置数据范围");
            }

            var orgId = me?.OrgId ?? 0;
            var org = scopes.Contains(DataScopeType.Org);
            var self = scopes.Contains(DataScopeType.Self);
            var orgIds = org ? ResolveOrgSubtree(db, orgId) : Array.Empty<decimal>();

            var parts = new List<string>();
            if (fromUser)
            {
                parts.Add("用户级");
            }

            parts.Add($"来源={string.Join('+', scopes.Select(x => x.ToString()))}");

            return new DataScopeSnapshot
            {
                Apply = true,
                Org = org,
                Self = self,
                FromUser = fromUser,
                UserId = userId,
                OrgId = orgId,
                OrgIds = orgIds,
                Reason = string.Join(" ", parts),
            };
        }

        /// <summary>
        /// 按 SYS_ORG.ORGPATH 展开“本组织及所有下级”的 Id 集合
        /// </summary>
        /// <remarks>
        /// 组织树通常只有几十行，先取出路径再做前缀匹配，比给每张业务表写 LIKE 子查询便宜得多；
        /// 路径形如 <c>/A/FFF</c>，下级判定是 <c>path == 本组织path</c> 或 <c>path 以 "本组织path/" 开头</c>。
        /// </remarks>
        private static IReadOnlyList<decimal> ResolveOrgSubtree(ISqlSugarClient db, decimal orgId)
        {
            if (orgId <= 0)
            {
                return Array.Empty<decimal>();
            }

            var selfPath = db.Queryable<SysOrg>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.Id == orgId)
                .Select(x => x.OrgPath)
                .First();

            if (string.IsNullOrWhiteSpace(selfPath))
            {
                // 组织行存在但路径为空（历史数据）：至少把本组织算进去，避免“什么都看不到”
                return new List<decimal> { orgId };
            }

            var prefix = selfPath.TrimEnd('/') + "/";
            var ids = db.Queryable<SysOrg>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && (x.OrgPath == selfPath || (x.OrgPath != null && x.OrgPath.StartsWith(prefix))))
                .Select(x => x.Id)
                .ToList();

            if (!ids.Contains(orgId))
            {
                ids.Add(orgId);
            }

            return ids;
        }

        private static DataScopeSnapshot Skip(string reason) => new() { Apply = false, Reason = reason };

        /// <summary>
        /// 当前请求生效的租户编码
        /// </summary>
        /// <remarks>
        /// 基础数据页会带 <c>X-Act-Tenant</c> 以模板租户身份写入，此时归属应以「数据租户」为准，
        /// 它没有指定时就是令牌里的租户，与令牌 claim 保持一致。
        /// </remarks>
        public static string ResolveTenantId() =>
            string.IsNullOrWhiteSpace(HttpContextHelper.DataTenantId)
                ? HttpContextHelper.TenantId
                : HttpContextHelper.DataTenantId;

        /// <summary>
        /// 新增数据时的默认归属组织：当前用户所属组织 → 本租户顶层组织（<c>ORGLEVEL=1</c>）→ 0
        /// </summary>
        /// <remarks>
        /// 用途：新建的业务行不再一律写 <c>OrgId=0</c>。0 的语义是「租户公共数据」（所有组织范围都能看到），
        /// 只应留给历史存量行与确实没有组织的内部写入；正常从界面新增时，数据应该落在创建人的组织下，
        /// 这样「组织 A 的运维建的数据」默认只对 A 及其下级可见，不会一建出来就是全租户公共的。
        /// <para>用户本人没挂组织（例如平台账号/历史账号）时退化到本租户顶层组织，避免跨租户借用别的租户的组织 Id。</para>
        /// </remarks>
        public static decimal ResolveDefaultOrgId(ISqlSugarClient db)
        {
            var userId = HttpContextHelper.UserId;
            if (userId > 0)
            {
                var orgId = db.Queryable<SysUser>()
                    .ForPlatform()
                    .Where(x => x.Id == userId && !x.IsDeleted)
                    .Select(x => x.OrgId)
                    .First();

                if (orgId > 0)
                {
                    return orgId;
                }
            }

            return ResolveTopOrgId(db, ResolveTenantId());
        }

        /// <summary>
        /// 本租户的顶层组织 Id（<c>ORGLEVEL=1</c>，多行时取 Id 最小的一条）
        /// </summary>
        /// <remarks>没有建组织时返回 0（此时等价于租户公共数据），不会去借用别的租户的组织行。</remarks>
        public static decimal ResolveTopOrgId(ISqlSugarClient db, string tenantId)
        {
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return 0;
            }

            return db.Queryable<SysOrg>()
                .ForPlatform()
                .Where(x => !x.IsDeleted && x.TenantId == tenantId && x.OrgLevel == 1)
                .OrderBy(x => x.Id)
                .Select(x => x.Id)
                .First();
        }
    }
}
