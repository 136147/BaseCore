using BaseCore.Files.Domain;
using Furion.FriendlyException;
using NuGet.Versioning;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// App 更新包（SYS_APP_RELEASE）与版本检查服务。
    /// <para>平台侧：维护 apk / ipa / zip / wgt 更新包，发布与下架；同一 platform + channel 同时只保留一条「当前版本」（Status=1）。</para>
    /// <para>App 侧：匿名调用 <see cref="CheckAsync"/> 拿到是否有新版本、是否强制更新以及下载地址。</para>
    /// </summary>
    /// <remarks>
    /// 几个容易踩的点：
    /// <list type="number">
    /// <item>版本比较必须用 <see cref="NuGetVersion"/>：字符串比较会把 "1.2.10" 判成小于 "1.2.9"，
    /// BuildNo 只有在 Version 相等时才有意义，两者顺序不能颠倒。</item>
    /// <item><see cref="CheckAsync"/> 是匿名接口，没有登录态/租户上下文，实体上的全局过滤器（软删、租户）
    /// 可能把行整个滤掉，所以查询显式 <c>IgnoreAllFilters()</c> 并自己判 <c>!IsDeleted</c>。</item>
    /// <item>唯一索引 (Platform,Channel,Version,BuildNo) 对软删除行同样生效，查重时不能再叠加 <c>!IsDeleted</c>，
    /// 否则「删掉再新建同版本」会在数据库层撞 23505。</item>
    /// </list>
    /// </remarks>
    public class SysAppReleaseService
        : BaseServiceT<SysAppRelease, SysAppReleaseSaveDto, SysAppReleaseOutDto, SysAppReleaseSearchDto>,
            ISysAppReleaseService, ITransient
    {
        /// <summary>允许上传的更新包后缀（安卓安装包 / iOS 安装包 / 通用压缩包 / 快应用包）。</summary>
        public static readonly string[] AllowedPackageExtensions = [".apk", ".ipa", ".zip", ".wgt"];

        /// <summary>更新包大小上限：300MB。</summary>
        public const long MaxPackageBytes = 300L * 1024 * 1024;

        /// <summary>文件服务里的业务类型，便于在「文件管理」里筛出更新包。</summary>
        private const string PackageBizType = "app-release";

        private readonly IFileService FileService;

        public SysAppReleaseService(IFileService fileService)
        {
            FileService = fileService;
        }

        /// <summary>更新包是平台级公共数据，不分租户。</summary>
        protected override bool IncludeGlobalRows => true;

        /// <summary>新增时按全局行落库（不写租户归属）。</summary>
        protected override bool GlobalRowOnAdd => true;

        /// <summary>平台管理员维护，不受数据范围（部门/个人）限制。</summary>
        protected override bool IgnoreDataScope => true;

        #region 列表

        /// <inheritdoc />
        public override async Task<PagedRes<SysAppReleaseOutDto>> GetPageListAsync(SysAppReleaseSearchDto data, bool withTenant = true)
        {
            data ??= new SysAppReleaseSearchDto();
            var keyword = data.TakeKeywordParam();

            var query = ApplyDataScope(ApplyTenantScope(DbNow.Queryable<SysAppRelease>().NotDel(), withTenant))
                // 单表查询：表头条件全是 WhereIF（可能一个都不命中），这里本来就没有联表，不需要恒成立条件兜底
                .WhereIF(!string.IsNullOrWhiteSpace(data.Platform), x => x.Platform == data.Platform)
                .WhereIF(!string.IsNullOrWhiteSpace(data.Channel), x => x.Channel == data.Channel)
                .WhereIF(data.Status.HasValue, x => x.Status == data.Status!.Value)
                .WhereIF(!string.IsNullOrWhiteSpace(keyword),
                    x => (x.Version != null && x.Version.Contains(keyword!))
                         || (x.ReleaseNote != null && x.ReleaseNote.Contains(keyword!))
                         || (x.Channel != null && x.Channel.Contains(keyword!)))
                // 表头筛选 + 排序（Where 扩展会补 Id desc 决胜列，翻页顺序才稳定）
                .Where(data);

            var result = await query
                .Select(x => new SysAppReleaseOutDto { Id = x.Id }, true)
                .ToPageListAsync(data);

            await FillAuditNamesAsync(result.Datas);
            return result;
        }

        #endregion

        #region 保存校验

        /// <inheritdoc />
        protected override async Task<(bool, string)> AddCheckBefore(SysAppReleaseSaveDto data)
        {
            var (ok, message) = ValidateRow(data);
            if (!ok)
            {
                return (false, message);
            }

            return await DuplicatedAsync(data, 0)
                ? (false, "同平台、同渠道下该版本号 + 构建号已存在，请改版本号或构建号。")
                : (true, "检查通过");
        }

        /// <inheritdoc />
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysAppReleaseSaveDto data)
        {
            var (ok, message) = ValidateRow(data);
            if (!ok)
            {
                return (false, message);
            }

            return await DuplicatedAsync(data, data.Id)
                ? (false, "同平台、同渠道下该版本号 + 构建号已存在，请改版本号或构建号。")
                : (true, "检查通过");
        }

        /// <inheritdoc />
        protected override Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            // 已发布的版本是移动端当前下载的「当前版本」，直接删会让老客户端查不到更新，
            // 必须先下架（状态改为 2）再删除，这里挡一道。
            var published = DbNow.Queryable<SysAppRelease>()
                .NotDel()
                .Where(x => ids.Contains(x.Id) && x.Status == ReleaseStatusEnum.Published)
                .Select(x => x.Id)
                .ToList();

            return Task.FromResult(published.Count > 0
                ? (false, $"存在已发布的更新包（Id：{string.Join("、", published)}），请先下架再删除。")
                : (true, "检查通过"));
        }

        /// <summary>校验一条更新包记录的业务字段（新增与发布共用）。</summary>
        private static (bool, string) ValidateRow(SysAppRelease data)
        {
            if (data is null)
            {
                return (false, "更新包信息不能为空。");
            }

            var platform = (data.Platform ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(platform))
            {
                return (false, "请选择平台（android / ios / web）。");
            }

            if (!AppPlatformCodes.All.Contains(platform))
            {
                return (false, $"平台取值只能是 {string.Join("、", AppPlatformCodes.All)}。");
            }

            var channel = (data.Channel ?? string.Empty).Trim().ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(channel))
            {
                return (false, "请填写渠道（如 official / appstore / google）。");
            }

            if (TryParseVersion(data.Version) is null)
            {
                return (false, "版本号格式不正确，请使用语义化版本，例如 1.2.0。");
            }

            if (data.BuildNo <= 0)
            {
                return (false, "构建号必须大于 0。");
            }

            if (!string.IsNullOrWhiteSpace(data.MinSupportVersion) && TryParseVersion(data.MinSupportVersion) is null)
            {
                return (false, "最低支持版本格式不正确，请使用语义化版本，例如 1.0.0。");
            }

            if (data.RolloutPercent is < 0 or > 100)
            {
                return (false, "灰度百分比必须在 0 ~ 100 之间。");
            }

            if (data.Status is not (ReleaseStatusEnum.Draft or ReleaseStatusEnum.Published or ReleaseStatusEnum.Unpublished))
            {
                return (false, "状态取值只能是 0（草稿）/ 1（已发布）/ 2（已下架）。");
            }

            if (data.SizeBytes < 0)
            {
                return (false, "包体大小不能为负数。");
            }

            // 渠道值统一小写落库，Check 侧才能按小写比较命中
            data.Platform = platform;
            data.Channel = channel;
            data.Version = data.Version!.Trim();
            data.MinSupportVersion = string.IsNullOrWhiteSpace(data.MinSupportVersion) ? null : data.MinSupportVersion.Trim();
            return (true, "检查通过");
        }

        /// <summary>同平台 + 同渠道 + 同版本号 + 同构建号查重（软删除行也占唯一索引，必须一并查）。</summary>
        private async Task<bool> DuplicatedAsync(SysAppRelease data, decimal selfId)
        {
            var platform = (data.Platform ?? string.Empty).Trim().ToLowerInvariant();
            var channel = (data.Channel ?? string.Empty).Trim().ToLowerInvariant();
            var version = (data.Version ?? string.Empty).Trim();

            var count = await DbNow.Queryable<SysAppRelease>()
                .IgnoreAllFilters()
                .Where(x => x.Platform == platform && x.Channel == channel && x.Version == version && x.BuildNo == data.BuildNo)
                .WhereIF(selfId > 0, x => x.Id != selfId)
                .CountAsync();

            return count > 0;
        }

        #endregion

        #region 更新包上传

        /// <inheritdoc />
        /// <remarks>
        /// 大小与后缀在这里先挡一道（300MB / .apk .ipa .zip .wgt）；SHA256 由文件服务边写临时文件边算
        /// （见 F:\136147\BaseCore\BaseCore.File\BaseCore.File.Domain\Service\FileService.cs 的 UploadAsync），
        /// 所以这里直接取 <see cref="SysFileOutDto.Sha256"/> 落 SYS_FILE，不必把 300MB 再读一遍。
        /// </remarks>
        public async Task<AppReleaseUploadResult> UploadPackageAsync(
            Stream stream, string fileName, string? contentType, long length,
            string? platform, string? channel, CancellationToken cancellationToken = default)
        {
            if (stream is null || !stream.CanRead)
            {
                throw Oops.Err(400, "请选择要上传的更新包。");
            }

            if (length <= 0)
            {
                throw Oops.Err(400, "更新包内容为空，请重新选择文件。");
            }

            if (length > MaxPackageBytes)
            {
                throw Oops.Err(400, $"更新包不能超过 {MaxPackageBytes / 1024 / 1024}MB。");
            }

            var extension = Path.GetExtension(fileName)?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(extension) || !AllowedPackageExtensions.Contains(extension))
            {
                throw Oops.Err(400, $"只允许上传 {string.Join("、", AllowedPackageExtensions)} 格式的更新包。");
            }

            var normalizedPlatform = string.IsNullOrWhiteSpace(platform) ? AppPlatformCodes.Android : platform.Trim().ToLowerInvariant();
            if (!AppPlatformCodes.All.Contains(normalizedPlatform))
            {
                throw Oops.Err(400, $"平台取值只能是 {string.Join("、", AppPlatformCodes.All)}。");
            }

            var normalizedChannel = string.IsNullOrWhiteSpace(channel) ? AppChannelCodes.Official : channel.Trim().ToLowerInvariant();

            // 包要能被未登录的移动端直接下载，所以是公开文件；业务归属落在 bizType/bizId 上便于追溯
            var file = await FileService.UploadAsync(
                stream,
                fileName,
                contentType,
                PackageBizType,
                $"{normalizedPlatform}/{normalizedChannel}",
                isPublic: true,
                provider: null,
                cancellationToken);

            if (file is null || file.Id <= 0)
            {
                throw Oops.Err(500, "更新包上传失败，请稍后重试。");
            }

            if (string.IsNullOrWhiteSpace(file.Sha256))
            {
                throw Oops.Err(500, "更新包哈希计算失败，请重新上传。");
            }

            return new AppReleaseUploadResult
            {
                FileId = file.Id,
                Url = file.Url,
                Sha256 = file.Sha256,
                SizeBytes = file.Size > 0 ? file.Size : length,
            };
        }

        #endregion

        #region 发布 / 下架

        /// <inheritdoc />
        /// <remarks>
        /// 发布：先把同 platform + channel 下其它「已发布」行改成已下架（2），再把目标行置为「已发布」（1）并写 PublishAt，
        /// 保证任意时刻同平台同渠道只有一个「当前版本」，Check 侧取 latest 时才不会有歧义。
        /// </remarks>
        public async Task<bool> PublishAsync(AppReleasePublishRequest request, CancellationToken cancellationToken = default)
        {
            if (request is null || request.Id <= 0)
            {
                throw Oops.Err(400, "请选择要操作的更新包。");
            }

            var row = await DbNow.Queryable<SysAppRelease>()
                          .NotDel()
                          .Where(x => x.Id == request.Id)
                          .FirstAsync(cancellationToken)
                      ?? throw Oops.Err(404, "更新包不存在或已删除，请刷新列表后重试。");

            var now = DateTime.Now;

            if (!request.Publish)
            {
                if (row.Status != ReleaseStatusEnum.Published)
                {
                    throw Oops.Err(400, "只有「已发布」的更新包才能下架。");
                }

                return await DbNow.Updateable<SysAppRelease>()
                    .SetColumns(x => x.Status == ReleaseStatusEnum.Unpublished)
                    .SetColumns(x => x.UpdatedTime == now)
                    .SetColumns(x => x.UpdatedId == UserContextService.UserId)
                    .Where(x => x.Id == row.Id && x.Status == ReleaseStatusEnum.Published)
                    .ExecuteCommandAsync(cancellationToken) > 0;
            }

            var (ok, message) = ValidateRow(row);
            if (!ok)
            {
                throw Oops.Err(400, message);
            }

            // 商店渠道（appstore / google）只做版本提示，本来就没有直链；官方渠道发布前必须已经传过包
            if (AppChannelCodes.IsSelfDistributed(row.Channel)
                && (string.IsNullOrWhiteSpace(row.PackageUrl) || string.IsNullOrWhiteSpace(row.Sha256)))
            {
                throw Oops.Err(400, "官方渠道发布前请先上传更新包（下载地址与 SHA256 不能为空）。");
            }

            await DbNow.Updateable<SysAppRelease>()
                .SetColumns(x => x.Status == ReleaseStatusEnum.Unpublished)
                .SetColumns(x => x.UpdatedTime == now)
                .SetColumns(x => x.UpdatedId == UserContextService.UserId)
                .Where(x => x.Id != row.Id
                            && x.Platform == row.Platform
                            && x.Channel == row.Channel
                            && x.Status == ReleaseStatusEnum.Published
                            && !x.IsDeleted)
                .ExecuteCommandAsync(cancellationToken);

            return await DbNow.Updateable<SysAppRelease>()
                .SetColumns(x => x.Status == ReleaseStatusEnum.Published)
                .SetColumns(x => x.PublishAt == now)
                .SetColumns(x => x.UpdatedTime == now)
                .SetColumns(x => x.UpdatedId == UserContextService.UserId)
                .Where(x => x.Id == row.Id)
                .ExecuteCommandAsync(cancellationToken) > 0;
        }

        #endregion

        #region 版本检查（匿名）

        /// <inheritdoc />
        public async Task<AppVersionCheckResult> CheckAsync(AppVersionCheckReq request, CancellationToken cancellationToken = default)
        {
            request ??= new AppVersionCheckReq();
            var platform = (request.Platform ?? string.Empty).Trim().ToLowerInvariant();
            var channel = string.IsNullOrWhiteSpace(request.Channel)
                ? AppChannelCodes.Official
                : request.Channel.Trim().ToLowerInvariant();

            var none = new AppVersionCheckResult
            {
                HasUpdate = false,
                Forced = false,
                LatestVersion = request.CurrentVersion,
                LatestBuildNo = request.BuildNo,
                UpdateType = AppUpdateTypeCodes.None,
            };

            if (string.IsNullOrWhiteSpace(platform))
            {
                return none;
            }

            // 匿名接口：没有租户/登录上下文，全局过滤器可能把行整个滤掉 → 显式 IgnoreAllFilters 并自己判软删
            var releases = await DbNow.Queryable<SysAppRelease>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted
                            && x.Status == ReleaseStatusEnum.Published
                            && x.Platform == platform
                            && x.Channel == channel)
                .ToListAsync(cancellationToken);

            // 只取一条「最新」：先比 Version 再比 BuildNo（PublishAsync 已保证同平台同渠道只有一条已发布，这里兜底排序）
            SysAppRelease? latest = null;
            foreach (var release in releases)
            {
                if (latest is null || IsNewer(release, latest))
                {
                    latest = release;
                }
            }

            if (latest is null)
            {
                return none;
            }

            var currentVersion = TryParseVersion(request.CurrentVersion);
            var latestVersion = TryParseVersion(latest.Version);

            // 客户端版本号解析不了（或没传）时按「需要更新」处理：宁可让用户升级，也不要把人卡在看不出版本的坏版本上
            var hasUpdate = currentVersion is null
                            || latestVersion is null
                            || latestVersion.CompareTo(currentVersion) > 0
                            || (latestVersion.CompareTo(currentVersion) == 0 && latest.BuildNo > request.BuildNo);

            // 灰度：只放行 RolloutPercent 比例的客户端；调用方没带 ClientKey 时无法稳定分桶，按命中处理
            if (hasUpdate && latest.RolloutPercent is > 0 and < 100
                && !IsInRollout(latest.RolloutPercent, request.ClientKey, platform, channel))
            {
                hasUpdate = false;
            }

            if (!hasUpdate)
            {
                return none;
            }

            var minSupportVersion = TryParseVersion(latest.MinSupportVersion);
            var forced = latest.ForceUpdate
                         || (minSupportVersion is not null && currentVersion is not null
                             && currentVersion.CompareTo(minSupportVersion) < 0);

            var selfDistributed = AppChannelCodes.IsSelfDistributed(channel);

            // 命中发布：下载次数原子自增（先读再写会在并发下丢计数，SetColumns 直接拼 download_count = download_count + 1）
            await DbNow.Updateable<SysAppRelease>()
                .SetColumns(x => x.DownloadCount == x.DownloadCount + 1)
                .Where(x => x.Id == latest.Id)
                .ExecuteCommandAsync(cancellationToken);

            return new AppVersionCheckResult
            {
                HasUpdate = true,
                Forced = forced,
                LatestVersion = latest.Version,
                LatestBuildNo = latest.BuildNo,
                MinSupportVersion = latest.MinSupportVersion,
                ReleaseNote = latest.ReleaseNote,
                PublishAt = latest.PublishAt,
                // 商店渠道（appstore / google）不给直链，客户端自己跳应用商店
                DownloadUrl = selfDistributed ? latest.PackageUrl : null,
                Sha256 = selfDistributed ? latest.Sha256 : null,
                SizeBytes = latest.SizeBytes,
                UpdateType = forced
                    ? AppUpdateTypeCodes.Forced
                    : selfDistributed ? AppUpdateTypeCodes.Optional : AppUpdateTypeCodes.Store,
            };
        }

        /// <summary>语义化版本解析；解析不了返回 <c>null</c>（不做字符串兜底比较，"1.2.10" 会被判成小于 "1.2.9"）。</summary>
        private static NuGetVersion? TryParseVersion(string? version)
        {
            return NuGetVersion.TryParse((version ?? string.Empty).Trim(), out var parsed) ? parsed : null;
        }

        /// <summary>候选版本是否比当前版本更新：先比 Version，Version 相同再比 BuildNo，最后比发布时间。</summary>
        private static bool IsNewer(SysAppRelease candidate, SysAppRelease current)
        {
            var candidateVersion = TryParseVersion(candidate.Version);
            var currentVersion = TryParseVersion(current.Version);

            if (candidateVersion is not null && currentVersion is not null)
            {
                var compare = candidateVersion.CompareTo(currentVersion);
                if (compare != 0)
                {
                    return compare > 0;
                }
            }
            else if (candidateVersion is not null)
            {
                return true;
            }
            else if (currentVersion is not null)
            {
                return false;
            }

            if (candidate.BuildNo != current.BuildNo)
            {
                return candidate.BuildNo > current.BuildNo;
            }

            return (candidate.PublishAt ?? candidate.CreatedTime) > (current.PublishAt ?? current.CreatedTime);
        }

        /// <summary>
        /// 灰度命中判断：对 platform + channel + ClientKey 做稳定哈希落到 0~99 的桶里。
        /// 没有 ClientKey 时（老版本客户端）无法稳定分桶，按命中处理，避免灰度配置把所有客户端都挡在旧版本。
        /// </summary>
        private static bool IsInRollout(int rolloutPercent, string? clientKey, string platform, string channel)
        {
            if (rolloutPercent >= 100)
            {
                return true;
            }

            if (rolloutPercent <= 0)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(clientKey))
            {
                return true;
            }

            var key = $"{platform}|{channel}|{clientKey.Trim()}";
            var hash = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(key));
            var bucket = ((hash[0] << 8) | hash[1]) % 100;
            return bucket < rolloutPercent;
        }

        #endregion
    }

    /// <summary>App 更新包服务（含平台侧维护与 App 侧匿名版本检查）。</summary>
    public interface ISysAppReleaseService : IBaseServiceT<SysAppRelease, SysAppReleaseSaveDto, SysAppReleaseOutDto, SysAppReleaseSearchDto>
    {
        /// <summary>上传更新包（multipart），落 SYS_FILE 并返回 fileId / url / sha256 / sizeBytes。</summary>
        Task<AppReleaseUploadResult> UploadPackageAsync(Stream stream, string fileName, string? contentType, long length,
            string? platform, string? channel, CancellationToken cancellationToken = default);

        /// <summary>发布（同平台同渠道自动下架旧版本）或下架。</summary>
        Task<bool> PublishAsync(AppReleasePublishRequest request, CancellationToken cancellationToken = default);

        /// <summary>App 版本检查（匿名可调用）。</summary>
        Task<AppVersionCheckResult> CheckAsync(AppVersionCheckReq request, CancellationToken cancellationToken = default);
    }
}
