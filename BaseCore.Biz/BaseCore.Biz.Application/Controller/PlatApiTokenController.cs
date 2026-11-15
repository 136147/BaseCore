using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using SqlSugar;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 平台接口访问授权服务（平台 API Token / API Key）
    /// </summary>
    /// <remarks>
    /// 与租户侧的 <c>SysApiTokenController</c> 是同一套数据和逻辑，区别只在「谁能看见、能授权哪些接口」：
    /// <list type="bullet">
    /// <item>本控制器是 <c>Plat*</c>，只有平台身份能调（<c>Security:UsePlatApiIsolation</c> 挡住租户/租户令牌）；</item>
    /// <item>平台管理员登录身份的 <c>TenantId</c> 是 <c>PLATFORM</c>，服务层按租户过滤后天然只读到平台自己的令牌；</item>
    /// <item>可授权范围只列出平台接口（<c>Plat*</c>），保存时服务层还会校验「平台令牌不能授权租户接口」。</item>
    /// </list>
    /// 外部系统用 <c>X-Api-Token</c> 调平台接口时，<c>JwtHandler</c> 里也限制：平台令牌只能访问 <c>Plat*</c>。
    /// </remarks>
    [ApiDescriptionSettings("平台服务", Tag = "平台接口授权服务", Description = "平台接口访问授权（平台 API Token）")]
    public class PlatApiTokenController(
        ISysApiTokenService ISysApiTokenService,
        ISysNumberRuleService ISysNumberRuleService)
        : IBaseTController<SysApiTokenSaveDto, SysApiTokenOutDto, SysApiTokenSearchDto>
    {
        /// <summary>
        /// 编码用的流水号规则编码
        /// </summary>
        /// <remarks>
        /// 平台与租户共用同一条规则（编码本身在各租户内独立唯一，互不影响）；
        /// 规则没配时 <c>SuggestCode</c> 会退回 <c>tk + yyMMdd + 4 位随机</c>，不会挡申请流程。
        /// </remarks>
        private const string CodeRuleCode = "SYS_API_TOKEN";

        /// <summary>
        /// 新增（不返回明文，明文请用 Create）
        /// </summary>
        [HttpPost]
        public async Task<bool> Add(SysApiTokenSaveDto data)
        {
            return await ISysApiTokenService.AddAsync(data);
        }

        /// <summary>
        /// 申请平台令牌：返回明文，仅此一次
        /// </summary>
        [HttpPost]
        public async Task<SysApiTokenCreateResult> Create(SysApiTokenCreateRequest data)
        {
            return await ISysApiTokenService.CreateAsync(data);
        }

        /// <summary>
        /// 重新生成平台令牌：旧明文立即失效
        /// </summary>
        [HttpPost]
        public async Task<SysApiTokenCreateResult> Regenerate(IdRequest request)
        {
            return await ISysApiTokenService.RegenerateAsync(request.Id);
        }

        /// <summary>
        /// 可授权的平台接口清单（只有 <c>Plat*</c> 控制器）
        /// </summary>
        [HttpPost]
        public async Task<List<SysApiScopeGroupDto>> Apis()
        {
            return await ISysApiTokenService.GetAvailableApisAsync();
        }

        /// <summary>
        /// 删除批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Dels(IdsRequest request)
        {
            return await ISysApiTokenService.DelByIdsAsync(request.Ids);
        }

        /// <summary>
        /// 获取单个
        /// </summary>
        [HttpPost]
        public async Task<SysApiTokenOutDto> Get(IdRequest request)
        {
            return await ISysApiTokenService.GetByIdAsync(request.Id);
        }

        /// <summary>
        /// 分页数据（只含平台自己的令牌）
        /// </summary>
        [HttpPost]
        public async Task<PagedRes<SysApiTokenOutDto>> List(SysApiTokenSearchDto data)
        {
            return await ISysApiTokenService.GetPageListAsync(data);
        }

        /// <summary>
        /// 修改单个（可改名称/范围/IP/到期时间/启停，不能改密钥）
        /// </summary>
        [HttpPost]
        public async Task<bool> Upd(SysApiTokenSaveDto data)
        {
            return await ISysApiTokenService.UpdAsync(data);
        }

        /// <summary>
        /// 修改批量
        /// </summary>
        [HttpPost]
        public async Task<bool> Upds(UpdsRequest<SysApiTokenSaveDto> data)
        {
            return await ISysApiTokenService.UpdsAsync(data.Datas);
        }

        /// <summary>
        /// 启用 / 停用：停用后平台令牌立刻不可用（配置、范围、历史日志都保留）
        /// </summary>
        [HttpPost]
        public async Task<bool> SetStatus(SysApiTokenSetStatusRequest data)
        {
            return await ISysApiTokenService.SetStatusAsync(data.Id, data.Enabled);
        }

        /// <summary>
        /// 可绑定的运行账号（令牌界面「运行账号」下拉；平台令牌只列平台用户，租户令牌只列本租户用户）
        /// </summary>
        [HttpPost]
        public async Task<List<SysApiTokenUserOptionDto>> Users()
        {
            return await ISysApiTokenService.GetRunUserOptionsAsync();
        }

        /// <summary>
        /// 绑定 / 解绑运行账号：填了就以该账号身份调接口，留空 = 沿用签发人
        /// </summary>
        [HttpPost]
        public async Task<bool> SetRunUser(SysApiTokenSetRunUserRequest data)
        {
            return await ISysApiTokenService.SetRunUserAsync(data.Id, data.RunUserCode);
        }

        /// <summary>
        /// 生成一个建议编码（避免手输）
        /// </summary>
        [HttpPost]
        public async Task<string> SuggestCode()
        {
            var candidate = SanitizeCode(await TryGenerateByRuleAsync());
            if (!string.IsNullOrWhiteSpace(candidate) && !await CodeExistsAsync(candidate))
            {
                return candidate;
            }

            for (var i = 0; i < 20; i++)
            {
                var fallback = "tk" + DateTime.Now.ToString("yyMMdd") + RandomDigits(4);
                if (!await CodeExistsAsync(fallback))
                {
                    return fallback;
                }
            }

            return "tk" + DateTime.Now.ToString("HHmmssfff");
        }

        /// <summary>按流水号规则生成；规则没配 / 生成失败都返回 null（不挡申请流程）</summary>
        private async Task<string?> TryGenerateByRuleAsync()
        {
            try
            {
                var search = new SysNumberRuleSearchDto();
                search.QueryParams.FiledParams.Add(new FiledParam
                {
                    FiledName = "code",
                    FiledValue = CodeRuleCode,
                    ConditionalType = ConditionalType.Equal
                });

                var rules = await ISysNumberRuleService.GetPageListAsync(search);
                if (rules?.Datas is null || rules.Datas.Count == 0)
                {
                    return null;
                }

                var sequence = await ISysNumberRuleService.GenerateAsync(new NumberSequenceReqDto
                {
                    Code = CodeRuleCode,
                    Count = 1
                });

                return sequence?.Numbers?.FirstOrDefault() ?? sequence?.StartNumber;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>同租户里这个编码是否已被未删除的令牌占用（含已停用的，避免恢复时撞唯一性）</summary>
        private async Task<bool> CodeExistsAsync(string code)
        {
            var search = new SysApiTokenSearchDto();
            search.QueryParams.FiledParams.Add(new FiledParam
            {
                FiledName = "code",
                FiledValue = code,
                ConditionalType = ConditionalType.Equal
            });

            var page = await ISysApiTokenService.GetPageListAsync(search);
            return page?.Datas?.Any(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase)) == true;
        }

        /// <summary>清洗成令牌编码语法：小写、只留字母数字下划线中划线、以字母或数字开头、20 字符内</summary>
        private static string? SanitizeCode(string? value)
        {
            if (string.IsNullOrWhiteSpace(value))
            {
                return null;
            }

            var body = new string(value
                .Trim()
                .ToLowerInvariant()
                .Where(c => (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '_' || c == '-')
                .ToArray());

            body = body.TrimStart('-', '_');
            if (body.Length > 20)
            {
                body = body[..20];
            }

            body = body.TrimEnd('-', '_');
            return body.Length == 0 ? null : body;
        }

        /// <summary>4 位随机数字（去重用的尾号，不用加密随机）</summary>
        private static string RandomDigits(int length)
        {
            return Random.Shared.Next(0, (int)Math.Pow(10, length)).ToString(new string('0', length));
        }
    }
}
