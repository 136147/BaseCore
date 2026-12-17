using SqlSugar;

namespace BaseCore.DBCore.Model
{
    /// <summary>
    /// App 更新包 · 版本发布记录
    /// </summary>
    /// <remarks>
    /// 一行 = 一次「某个平台 × 某个渠道 × 某个语义化版本 + 构建号」的发布包。
    /// 移动端（Android apk / iOS / Web 壳）用 <c>POST /api/SysAppRelease/Check</c> 匿名查询「我该不该更新」，
    /// 平台侧用本表维护更新包：上传包体 → 发布 / 下架 → 删除。
    /// <para>
    /// 三条硬规则（服务层落地，见 <c>SysAppReleaseService</c>）：
    /// 1) 同一 <c>Platform + Channel</c> 同时只能有 <b>一条</b> <see cref="ReleaseStatusEnum.Published"/>（发布时把旧的自动改 <see cref="ReleaseStatusEnum.Unpublished"/>）；
    /// 2) 新旧比较必须走语义化版本（<c>NuGetVersion.Parse</c>）：先比 <see cref="Version"/>，再比 <see cref="BuildNo"/>——
    ///    直接比字符串会出现 <c>"1.2.10" &lt; "1.2.9"</c> 这种错；
    /// 3) 渠道语义不同：<see cref="Channel"/> = <c>official</c>（自有渠道）才给直链下载地址，
    ///    <c>appstore</c> / <c>google</c> 这类应用市场渠道只做「有新版本」提示，不给本服务器的包地址。
    /// </para>
    /// <para>
    /// 行是<b>全局行</b>：<c>TenantId</c> 恒为空串（App 更新包属于平台资产，不分租户）。
    /// 唯一索引 <c>index_SYS_APP_RELEASE_Version</c> 保证同一「平台+渠道+版本+构建号」不会重复登记；
    /// 删除是软删（唯一索引仍占位），要重新上架同一版本请编辑原行后重新发布，不要新增一行。
    /// </para>
    /// </remarks>
    [SugarIndex("index_{table}_Version",
        new[] { nameof(SysAppRelease.Platform), nameof(SysAppRelease.Channel), nameof(SysAppRelease.Version), nameof(SysAppRelease.BuildNo) },
        new[] { OrderByType.Asc, OrderByType.Asc, OrderByType.Asc, OrderByType.Asc },
        isUnique: true)]
    [SugarIndex("index_{table}_Platform_Status",
        new[] { nameof(SysAppRelease.Platform), nameof(SysAppRelease.Status) },
        new[] { OrderByType.Asc, OrderByType.Asc },
        false)]
    [SugarTable("SYS_APP_RELEASE", IsCreateTableFiledSort = true)]
    public class SysAppRelease : BaseModel
    {
        /// <summary>
        /// 平台：android / ios / web
        /// </summary>
        /// <remarks>
        /// 用小写英文而不是枚举：客户端上报的就是这几个字面值，存字符串便于接口原样回传与排错
        /// （枚举改名会直接让线上老客户端查不到版本）。取值由服务层与页面下拉共同约束。
        /// </remarks>
        [SugarColumn(ColumnDescription = "平台", IsNullable = false, Length = 20)]
        public string? Platform { get; set; } = string.Empty;

        /// <summary>
        /// 渠道：official（自有包直链）/ appstore / google / 其它
        /// </summary>
        /// <remarks>
        /// 渠道不是「平台」的下级枚举，而是「同一个平台的不同分发出口」：
        /// 自有渠道（official）走本服务的包地址与灰度比例；应用市场渠道由商店自己更新，
        /// 这里只记录版本号用于「有新版本」提示，不给直链（苹果 / 谷歌的包不归我们分发）。
        /// </remarks>
        [SugarColumn(ColumnDescription = "渠道", IsNullable = false, Length = 20)]
        public string? Channel { get; set; } = "official";

        /// <summary>
        /// 语义化版本号（如 1.2.0）
        /// </summary>
        /// <remarks>
        /// 必须能被 <c>NuGetVersion.Parse</c> 解析；比较时按「主.次.修订」数值比，不按字符串比。
        /// </remarks>
        [SugarColumn(ColumnDescription = "版本号", IsNullable = false, Length = 20)]
        public string? Version { get; set; } = string.Empty;

        /// <summary>
        /// 构建号（同一版本号下的递增序号）
        /// </summary>
        /// <remarks>
        /// 移动端常见「版本号不变、只重打一个包」的情况（1.2.0 build 12 → build 13）：
        /// 版本号相同时靠它判新旧，缺了它这类热修包永远提示不了更新。
        /// </remarks>
        [SugarColumn(ColumnDescription = "构建号", IsNullable = false)]
        public int BuildNo { get; set; }

        /// <summary>
        /// 最低支持版本：低于它的客户端强制更新
        /// </summary>
        /// <remarks>
        /// 用于「老接口已下线、旧版本继续用会报错」的场景：一旦客户端的当前版本低于本值，
        /// 无论 <see cref="ForceUpdate"/> 怎么配都按强制更新处理（见 <c>CheckAsync</c> 的 Forced 计算）。
        /// </remarks>
        [SugarColumn(ColumnDescription = "最低支持版本", IsNullable = true, Length = 20)]
        public string? MinSupportVersion { get; set; }

        /// <summary>
        /// 强制更新（不看用户意愿，必须升级才能继续用）
        /// </summary>
        [SugarColumn(ColumnDescription = "强制更新", IsNullable = false)]
        public bool ForceUpdate { get; set; }

        /// <summary>
        /// 灰度百分比（0-100，100 = 全量）
        /// </summary>
        /// <remarks>
        /// 按客户端稳定标识（设备号 / 用户 Id）取模命中，命中才下发更新；不命中就当「没有新版本」。
        /// 目前接口没有客户端标识时按全量处理（见 <c>CheckAsync</c> 注释），字段先落地，避免以后再改表。
        /// </remarks>
        [SugarColumn(ColumnDescription = "灰度百分比", IsNullable = false)]
        public int RolloutPercent { get; set; } = 100;

        /// <summary>
        /// 包体在 SYS_FILE 里的主键
        /// </summary>
        /// <remarks>
        /// 上传走文件服务（<c>IFileService.UploadAsync</c>，bizType = <c>app-release</c>），
        /// 元数据落在 <c>SYS_FILE</c>，这里只存主键 + 冗余一份直链（<see cref="PackageUrl"/>）：
        /// 直链是给客户端直接下载的，不该让移动端为了一个地址再调一次文件接口。
        /// </remarks>
        [SugarColumn(ColumnDescription = "包体文件", IsNullable = true)]
        public decimal? PackageFileId { get; set; }

        /// <summary>
        /// 包体下载地址（冗余自文件服务返回的 Url）
        /// </summary>
        [SugarColumn(ColumnDescription = "包体地址", IsNullable = true, Length = 500)]
        public string? PackageUrl { get; set; }

        /// <summary>
        /// 包体 SHA256（十六进制小写）
        /// </summary>
        /// <remarks>
        /// 客户端下载后校验完整性用：包体一旦被中间人替换，哈希对不上就不能装。
        /// 上传接口边读流边算（<c>IncrementalHash</c> / 单遍 SHA256），不为算哈希把 300MB 再读一遍。
        /// </remarks>
        [SugarColumn(ColumnDescription = "包体SHA256", IsNullable = true, Length = 64)]
        public string? Sha256 { get; set; }

        /// <summary>
        /// 包体大小（字节）
        /// </summary>
        [SugarColumn(ColumnDescription = "包体大小", IsNullable = false)]
        public long SizeBytes { get; set; }

        /// <summary>
        /// 更新说明（客户端「发现新版本」弹窗里显示）
        /// </summary>
        [SugarColumn(ColumnDescription = "更新说明", IsNullable = true, Length = 1000)]
        public string? ReleaseNote { get; set; }

        /// <summary>
        /// 状态：0 草稿 / 1 已发布 / 2 已下架（见 <see cref="ReleaseStatusEnum"/>）
        /// </summary>
        /// <remarks>
        /// 只有 1 会被 <c>Check</c> 命中。发布新版本时旧的 1 自动转 2（保证「当前版本」唯一），
        /// 删除是软删，和这里的状态是两回事：下架可再次发布，删除不再出现在列表里。
        /// </remarks>
        [SugarColumn(ColumnDescription = "状态", IsNullable = false)]
        public int Status { get; set; } = ReleaseStatusEnum.Draft;

        /// <summary>
        /// 发布时间（发布 / 重新发布时刷新）
        /// </summary>
        [SugarColumn(ColumnDescription = "发布时间", IsNullable = true)]
        public DateTime? PublishAt { get; set; }

        /// <summary>
        /// 下载次数（Check 命中时原子 +1）
        /// </summary>
        /// <remarks>
        /// 用 <c>Updateable&lt;SysAppRelease&gt;().SetColumns(x =&gt; x.DownloadCount == x.DownloadCount + 1)</c>
        /// 在数据库里自增，不能「读出来 +1 再写回去」——并发下会丢计数。
        /// </remarks>
        [SugarColumn(ColumnDescription = "下载次数", IsNullable = false)]
        public int DownloadCount { get; set; }
    }

    /// <summary>
    /// App 更新包状态（对应 <see cref="SysAppRelease.Status"/> 的 int 值）
    /// </summary>
    /// <remarks>
    /// 列存 int 而不是枚举：老客户端/外部报表按数字读，加枚举值也不会让库里的历史值失配；
    /// 这里的常量只是给 C# 侧一个可读名字，值和页面下拉一致。
    /// </remarks>
    public static class ReleaseStatusEnum
    {
        /// <summary>草稿：可编辑，Check 不下发</summary>
        public const int Draft = 0;

        /// <summary>已发布：Check 会命中（同平台同渠道唯一）</summary>
        public const int Published = 1;

        /// <summary>已下架：不再下发，可再次发布</summary>
        public const int Unpublished = 2;
    }

    /// <summary>
    /// App 客户端平台取值（对应 <see cref="SysAppRelease.Platform"/>）
    /// </summary>
    public static class AppPlatformCodes
    {
        /// <summary>安卓（apk 直链 / 应用市场）</summary>
        public const string Android = "android";

        /// <summary>iOS（App Store 渠道，一般只做版本提示）</summary>
        public const string Ios = "ios";

        /// <summary>Web / H5 壳（增量包 wgt / zip）</summary>
        public const string Web = "web";

        /// <summary>全部平台取值</summary>
        public static readonly string[] All = [Android, Ios, Web];
    }

    /// <summary>
    /// App 分发渠道取值（对应 <see cref="SysAppRelease.Channel"/>）
    /// </summary>
    public static class AppChannelCodes
    {
        /// <summary>自有渠道：走本服务返回的包直链 + 灰度</summary>
        public const string Official = "official";

        /// <summary>苹果应用商店：只做版本提示，不提供直链</summary>
        public const string AppStore = "appstore";

        /// <summary>谷歌应用商店：只做版本提示，不提供直链</summary>
        public const string Google = "google";

        /// <summary>全部渠道取值</summary>
        public static readonly string[] All = [Official, AppStore, Google];

        /// <summary>
        /// 该渠道是否由本服务分发包体（只有官方渠道给直链）
        /// </summary>
        public static bool IsSelfDistributed(string? channel)
        {
            return string.Equals(channel, Official, StringComparison.OrdinalIgnoreCase);
        }
    }
}
