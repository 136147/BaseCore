namespace BaseCore.DBCore.ViewModel
{
    #region App 版本更新 · 更新包

    /// <summary>更新包出参</summary>
    /// <remarks>
    /// 表和出参同构：列表把 <c>PackageUrl</c> 一起带回来，页面「下载」按钮直接用，不必再调一次接口。
    /// 派生字段没有联表名称可带，所以不额外加列。
    /// </remarks>
    public class SysAppReleaseOutDto : SysAppRelease
    {
    }

    /// <summary>更新包入参（新增 / 修改）</summary>
    /// <remarks>
    /// 直接继承实体：新增时页面只填元数据，包体走独立的 <c>UploadPackage</c> 接口先上传，
    /// 拿到 <c>fileId/url/sha256/sizeBytes</c> 再随本对象一起保存。
    /// </remarks>
    public class SysAppReleaseSaveDto : SysAppRelease
    {
    }

    /// <summary>更新包查询</summary>
    /// <remarks>
    /// <c>Platform</c>/<c>Channel</c>/<c>Status</c> 是页面表头下拉的专用筛选（空 = 全部），
    /// <c>Keyword</c> 由快捷模糊框（<c>filedName = keyword</c>）经 <c>TakeKeywordParam()</c> 摘出来，
    /// 在服务里模糊匹配「版本号 / 更新说明 / 包地址」。
    /// </remarks>
    public class SysAppReleaseSearchDto : BaseSearch
    {
        /// <summary>平台（空 = 全部）</summary>
        public string? Platform { get; set; }

        /// <summary>渠道（空 = 全部）</summary>
        public string? Channel { get; set; }

        /// <summary>状态（null = 全部；取值见 <see cref="ReleaseStatusEnum"/>）</summary>
        public int? Status { get; set; }
    }

    /// <summary>发布 / 下架请求</summary>
    public class AppReleasePublishRequest
    {
        /// <summary>更新包主键</summary>
        public decimal Id { get; set; }

        /// <summary>true = 发布（同平台同渠道旧的已发布自动下架）；false = 下架</summary>
        public bool Publish { get; set; }
    }

    /// <summary>上传更新包结果</summary>
    /// <remarks>
    /// 上传接口只负责把包体落到文件服务并算好校验信息，<b>不建业务行</b>：
    /// 页面拿到这四个值后填进表单，用户点保存才真正入库（避免「选了文件没保存」留下一堆孤儿记录）。
    /// </remarks>
    public class AppReleaseUploadResult
    {
        /// <summary>SYS_FILE 主键</summary>
        public decimal FileId { get; set; }

        /// <summary>下载地址</summary>
        public string? Url { get; set; }

        /// <summary>SHA256（十六进制小写）</summary>
        public string? Sha256 { get; set; }

        /// <summary>包体大小（字节）</summary>
        public long SizeBytes { get; set; }
    }

    #endregion

    #region App 版本更新 · 客户端版本检查

    /// <summary>客户端版本检查请求（匿名接口入参）</summary>
    /// <remarks>
    /// 字段名与移动端 SDK 对齐（<c>platform/channel/currentVersion/buildNo</c>），
    /// 缺省值刻意宽松：<c>channel</c> 不传按 <c>official</c> 处理，<c>buildNo</c> 不传按 0 处理。
    /// </remarks>
    public class AppVersionCheckReq
    {
        /// <summary>平台：android / ios / web</summary>
        public string? Platform { get; set; }

        /// <summary>渠道：official / appstore / google（不传 = official）</summary>
        public string? Channel { get; set; }

        /// <summary>客户端当前版本号（如 1.0.0）</summary>
        public string? CurrentVersion { get; set; }

        /// <summary>客户端当前构建号（不传 = 0）</summary>
        public int BuildNo { get; set; }

        /// <summary>
        /// 客户端标识（设备号 / 安装 Id，可选）。
        /// 只用于灰度分桶（<c>RolloutPercent &lt; 100</c>）：同样的标识每次落同一个桶，客户端才不会「这次有更新、下次又没了」。
        /// 不传时无法稳定分桶，灰度按命中处理（等同放行），否则灰度配置会把所有老客户端挡在旧版本。
        /// </summary>
        public string? ClientKey { get; set; }
    }

    /// <summary>客户端版本检查结果</summary>
    /// <remarks>
    /// 无更新时只回 <see cref="HasUpdate"/> = false（其它字段留空），客户端不需要判空分支；
    /// 有更新时一次给全：版本/构建号/更新说明/强制标记/下载地址/哈希/大小。
    /// <para>
    /// <see cref="UpdateType"/> 是给客户端做文案与交互分支的枚举字符串：
    /// <c>none</c>（无更新）/ <c>optional</c>（可选更新，可以「稍后」）/ <c>forced</c>（强制更新，必须升级）/
    /// <c>store</c>（应用市场渠道：只提示去商店更新，<b>没有</b>直链）。
    /// </para>
    /// </remarks>
    public class AppVersionCheckResult
    {
        /// <summary>是否有新版本</summary>
        public bool HasUpdate { get; set; }

        /// <summary>是否强制更新</summary>
        public bool Forced { get; set; }

        /// <summary>最新版本号</summary>
        public string? LatestVersion { get; set; }

        /// <summary>最新构建号</summary>
        public int LatestBuildNo { get; set; }

        /// <summary>最低支持版本</summary>
        public string? MinSupportVersion { get; set; }

        /// <summary>更新说明</summary>
        public string? ReleaseNote { get; set; }

        /// <summary>发布时间</summary>
        public DateTime? PublishAt { get; set; }

        /// <summary>下载地址（应用市场渠道为空）</summary>
        public string? DownloadUrl { get; set; }

        /// <summary>包体 SHA256</summary>
        public string? Sha256 { get; set; }

        /// <summary>包体大小（字节）</summary>
        public long SizeBytes { get; set; }

        /// <summary>更新类型：none / optional / forced / store</summary>
        public string? UpdateType { get; set; }
    }

    /// <summary>更新类型取值（对应 <see cref="AppVersionCheckResult.UpdateType"/>）</summary>
    public static class AppUpdateTypeCodes
    {
        /// <summary>没有新版本</summary>
        public const string None = "none";

        /// <summary>可选更新</summary>
        public const string Optional = "optional";

        /// <summary>强制更新</summary>
        public const string Forced = "forced";

        /// <summary>应用市场渠道：只提示，去商店更新</summary>
        public const string Store = "store";
    }

    #endregion
}
