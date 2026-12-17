using Furion.FriendlyException;
using BaseCore.Files.Domain;
using LogHelper;
using System.Text;
using Yitter.IdGenerator;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 打印模板服务（SYS_PRINT_TEMPLATE）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 模板正文是 <c>.rtpf</c>（JSON），列里存一份，同字节再进文件管理（<c>bizType = print-template</c>，
    /// 文件名 <c>{code}.rtpf</c>）——「打印模板统一用文件管理上传下载接口管理」这条要求落在
    /// <see cref="ISysPrintTemplateService"/> 的保存/下载上；文件服务临时不可用时只记警告，正文仍会落库，
    /// 打印不受影响（PrintHost 优先取正文，正文为空才回退文件流）。
    /// </para>
    /// <para>
    /// 服务端不解析 .rtpf 结构（只校验是不是合法 JSON），版式演进在 PrintHost 的设计器/渲染器里做，
    /// 不需要改库、也不需要改接口。
    /// </para>
    /// </remarks>
    public interface ISysPrintTemplateService
    {
        /// <summary>分页数据</summary>
        Task<PagedRes<SysPrintTemplateOutDto>> GetPageListAsync(SysPrintTemplateSearchDto data);

        /// <summary>获取单个（含模板正文，供打印服务/设计器加载）</summary>
        Task<SysPrintTemplateOutDto> GetByIdAsync(decimal id);

        /// <summary>新增</summary>
        Task<bool> AddAsync(SysPrintTemplateSaveDto data);

        /// <summary>修改</summary>
        Task<bool> UpdAsync(SysPrintTemplateSaveDto data);

        /// <summary>复制模板（克隆元数据与正文，新模板自动生成编码/名称）</summary>
        Task<SysPrintTemplateOutDto> CopyAsync(PrintTemplateCopyRequest request);

        /// <summary>删除批量（软删 + 删文件）</summary>
        Task<bool> DelByIdsAsync(List<decimal> ids);

        /// <summary>按模板编码取渲染载荷（打印服务用；编码不存在返回 null）</summary>
        Task<PrintTemplatePayload?> GetPayloadAsync(string code);
    }

    /// <inheritdoc />
    public class SysPrintTemplateService(ISqlSugarClient Db, IFileService FileService) : ISysPrintTemplateService, ITransient
    {
        /// <summary>
        /// 打印服务声明的「工作租户」：平台管理员从后台票据进打印服务时，模板数据必须收窄到这个租户，
        /// 否则平台令牌没有全局租户过滤，列表会把所有租户的模板混在一起（实测 TEST + DEFAULT 同列）。
        /// 租户身份不带这个头，值为空即走原有全局租户过滤器。
        /// </summary>
        private static string PrintTenant => HttpContextHelper.PrintTenantId;

        /// <summary>模板文件在文件管理里的业务类型</summary>
        public const string BizType = "print-template";

        /// <summary>模板文件扩展名</summary>
        public const string Extension = ".rtpf";

        /// <summary>模板文件 MIME（自定义类型，浏览器会当附件下载）</summary>
        public const string ContentType = "application/vnd.basecore.rtpf+json";

        /// <inheritdoc />
        public async Task<PagedRes<SysPrintTemplateOutDto>> GetPageListAsync(SysPrintTemplateSearchDto data)
        {
            data ??= new SysPrintTemplateSearchDto();
            var pageIndex = data.PageIndex <= 0 ? 1 : data.PageIndex;
            var pageSize = data.PageSize is <= 0 or > 500 ? 15 : data.PageSize;
            var code = data.Code?.Trim();
            var name = data.Name?.Trim();
            var category = data.Category?.Trim();
            var keyword = data.Keyword?.Trim();

            RefAsync<int> total = 0;
            // 打印服务里的平台管理员：只查当前工作租户的模板（平台令牌本身没有租户过滤）
            var printTenant = PrintTenant;
            var rows = await Db.Queryable<SysPrintTemplate>()
                .NotDel()
                .WhereIF(!string.IsNullOrEmpty(printTenant), x => x.TenantId == printTenant)
                .WhereIF(!string.IsNullOrEmpty(code), x => x.Code!.Contains(code!))
                .WhereIF(!string.IsNullOrEmpty(name), x => x.Name!.Contains(name!))
                .WhereIF(!string.IsNullOrEmpty(category), x => x.Category == category)
                // 列表页「类型」下拉：0 网页打印 / 1 蓝牙打印，null = 全部
                .WhereIF(data.TemplateType.HasValue, x => x.TemplateType == data.TemplateType.GetValueOrDefault())
                // 打印服务列表顶部的搜索框只发一个 keyword，编码/名称/标题/分类任一命中即可。
                .WhereIF(!string.IsNullOrEmpty(keyword), x => x.Code!.Contains(keyword!) || x.Name!.Contains(keyword!) ||
                                                              x.Title!.Contains(keyword!) || x.Category!.Contains(keyword!))
                // 后台网格的列筛选/表头排序都落在 BaseSearch（QueryParams/OrderParams）里，
                // 必须把 search 交给这层统一翻译成 SQL，否则「列设置 → 筛选」点了没反应。
                .Where(data)
                .Select(x => new SysPrintTemplateOutDto
                {
                    Id = x.Id,
                    Code = x.Code,
                    Name = x.Name,
                    Title = x.Title,
                    Category = x.Category,
                    ParamsDef = x.ParamsDef,
                    FileId = x.FileId,
                    FileKey = x.FileKey,
                    FileSize = x.FileSize,
                    Version = x.Version,
                    TemplateType = x.TemplateType,
                    Remark = x.Remark,
                    IsEnabled = x.IsEnabled,
                    TenantId = x.TenantId,
                    CreatedTime = x.CreatedTime,
                    UpdatedTime = x.UpdatedTime
                })
                .ToPageListAsync(pageIndex, pageSize, total);

            // 平台「运维管理 → 打印模板」是跨租户总览：把 TenantId 翻成租户名（平台 → 「平台」），
            // 候选与文案统一走 TenantScopeLabels，别在页面里各拼一份。
            await TenantScopeLabels.FillAsync(Db, rows, x => x.TenantId, (x, name) => x.TenantName = name);

            // 列表不返回模板正文（可能几十 KB × 每页 20 行），正文只在「编辑 / 预览 / 设计」时按主键取。
            return new PagedRes<SysPrintTemplateOutDto>
            {
                PageIndex = pageIndex,
                PageSize = pageSize,
                TotalCount = total,
                Datas = rows
            };
        }

        /// <inheritdoc />
        public async Task<SysPrintTemplateOutDto> GetByIdAsync(decimal id)
        {
            var printTenant = PrintTenant;
            var entity = await Db.Queryable<SysPrintTemplate>()
                .NotDel()
                .Where(x => x.Id == id)
                .WhereIF(!string.IsNullOrEmpty(printTenant), x => x.TenantId == printTenant)
                .FirstAsync()
                ?? throw Oops.Oh("打印模板不存在或已被删除！");

            return new SysPrintTemplateOutDto
            {
                Id = entity.Id,
                Code = entity.Code,
                Name = entity.Name,
                Title = entity.Title,
                Category = entity.Category,
                ParamsDef = entity.ParamsDef,
                Content = entity.Content,
                FileId = entity.FileId,
                FileKey = entity.FileKey,
                FileSize = entity.FileSize,
                Version = entity.Version,
                TemplateType = entity.TemplateType,
                Remark = entity.Remark,
                IsEnabled = entity.IsEnabled,
                TenantId = entity.TenantId,
                CreatedTime = entity.CreatedTime,
                UpdatedTime = entity.UpdatedTime
            };
        }

        /// <inheritdoc />
        public async Task<bool> AddAsync(SysPrintTemplateSaveDto data)
        {
            Validate(data);
            await EnsureCodeUniqueAsync(data.Code!, 0);

            var now = DateTime.Now;
            var entity = new SysPrintTemplate
            {
                Id = YitIdHelper.NextId(),
                Code = data.Code!.Trim(),
                Name = data.Name!.Trim(),
                Title = string.IsNullOrWhiteSpace(data.Title) ? data.Name!.Trim() : data.Title!.Trim(),
                Category = data.Category?.Trim(),
                ParamsDef = NormalizeParams(data.ParamsDef, false),
                Content = NormalizeContent(data.Content),
                Version = 1,
                TemplateType = NormalizeType(data.TemplateType),
                Remark = data.Remark,
                IsDeleted = false,
                IsEnabled = true,
                // 平台管理员从打印服务新增时落到「工作租户」，租户身份仍按令牌里的租户
                TenantId = string.IsNullOrEmpty(PrintTenant) ? HttpContextHelper.TenantId : PrintTenant,
                CreatedId = HttpContextHelper.UserId,
                CreatedTime = now,
                UpdatedId = HttpContextHelper.UserId,
                UpdatedTime = now
            };

            await AttachFileAsync(entity, data.Content);
            await Db.Insertable(entity).ExecuteCommandAsync();
            return true;
        }

        /// <inheritdoc />
        public async Task<bool> UpdAsync(SysPrintTemplateSaveDto data)
        {
            if (data.Id <= 0)
            {
                throw Oops.Oh("缺少要修改的模板主键！");
            }

            Validate(data);
            await EnsureCodeUniqueAsync(data.Code!, data.Id);

            var entity = await Db.Queryable<SysPrintTemplate>()
                .NotDel()
                .Where(x => x.Id == data.Id)
                .FirstAsync()
                ?? throw Oops.Oh("打印模板不存在或已被删除！");

            EnsureOwnedByPrintTenant(entity.TenantId, "修改");

            entity.Code = data.Code!.Trim();
            entity.Name = data.Name!.Trim();
            entity.Title = string.IsNullOrWhiteSpace(data.Title) ? data.Name!.Trim() : data.Title!.Trim();
            entity.Category = data.Category?.Trim();
            entity.ParamsDef = NormalizeParams(data.ParamsDef, false);
            entity.Content = NormalizeContent(data.Content);
            entity.TemplateType = NormalizeType(data.TemplateType);
            entity.Remark = data.Remark;
            entity.Version += 1;
            entity.UpdatedId = HttpContextHelper.UserId;
            entity.UpdatedTime = DateTime.Now;

            await AttachFileAsync(entity, data.Content);

            await Db.Updateable(entity)
                .UpdateColumns(x => new
                {
                    x.Code,
                    x.Name,
                    x.Title,
                    x.Category,
                    x.ParamsDef,
                    x.Content,
                    x.FileId,
                    x.FileKey,
                    x.FileSize,
                    x.Version,
                    x.TemplateType,
                    x.Remark,
                    x.UpdatedId,
                    x.UpdatedTime
                })
                .ExecuteCommandAsync();
            return true;
        }

        /// <inheritdoc />
        public async Task<SysPrintTemplateOutDto> CopyAsync(PrintTemplateCopyRequest request)
        {
            if (request is null || (request.Id <= 0 && string.IsNullOrWhiteSpace(request.Code)))
            {
                throw Oops.Oh("请指定要复制的打印模板！");
            }

            var query = Db.Queryable<SysPrintTemplate>().NotDel();
            // 平台身份（打印服务/后台复制）必须限定在目标租户内复制，否则能按 Id/Code 复制到别的租户的模板：
            // 打印服务用 X-Print-Tenant，后台页把选中行的 tenantId 放进请求体。
            var copyTenant = PrintTenant;
            if (string.IsNullOrEmpty(copyTenant) && !string.IsNullOrWhiteSpace(request.TenantId))
            {
                copyTenant = request.TenantId!.Trim();
            }

            if (!string.IsNullOrEmpty(copyTenant))
            {
                query = query.Where(x => x.TenantId == copyTenant);
            }

            var source = request.Id > 0
                ? await query.Where(x => x.Id == request.Id).FirstAsync()
                : await query.Where(x => x.Code == request.Code!.Trim()).FirstAsync();

            if (source is null)
            {
                throw Oops.Oh("要复制的打印模板不存在或已被删除！");
            }

            var code = string.IsNullOrWhiteSpace(request.NewCode)
                ? await GenerateCopyCodeAsync(source.Code ?? string.Empty)
                : request.NewCode!.Trim();
            if (code.Length == 0 || code.Length > 20)
            {
                throw Oops.Oh("模板编码最长 20 个字符！");
            }

            await EnsureCopyCodeUniqueAsync(code);

            var name = string.IsNullOrWhiteSpace(request.NewName)
                ? Truncate((source.Name ?? source.Code ?? code) + "-副本", 20)
                : Truncate(request.NewName!.Trim(), 20);
            var title = Truncate(string.IsNullOrWhiteSpace(source.Title) ? name : source.Title + "-副本", 100);

            var now = DateTime.Now;
            var entity = new SysPrintTemplate
            {
                Id = YitIdHelper.NextId(),
                Code = code,
                Name = name,
                Title = title,
                Category = source.Category,
                ParamsDef = source.ParamsDef,
                Content = source.Content,
                Version = 1,
                TemplateType = NormalizeType(source.TemplateType),
                Remark = source.Remark,
                IsDeleted = false,
                IsEnabled = source.IsEnabled,
                TenantId = string.IsNullOrEmpty(copyTenant) ? HttpContextHelper.TenantId : copyTenant,
                CreatedId = HttpContextHelper.UserId,
                CreatedTime = now,
                UpdatedId = HttpContextHelper.UserId,
                UpdatedTime = now
            };

            // 新编码单独传一份文件到文件管理（不共用源模板的 FileId，否则删一个会影响另一个）
            await AttachFileAsync(entity, entity.Content);
            await Db.Insertable(entity).ExecuteCommandAsync();

            return new SysPrintTemplateOutDto
            {
                Id = entity.Id,
                Code = entity.Code,
                Name = entity.Name,
                Title = entity.Title,
                Category = entity.Category,
                ParamsDef = entity.ParamsDef,
                FileId = entity.FileId,
                FileKey = entity.FileKey,
                FileSize = entity.FileSize,
                Version = entity.Version,
                TemplateType = entity.TemplateType,
                Remark = entity.Remark,
                IsEnabled = entity.IsEnabled,
                TenantId = entity.TenantId,
                CreatedTime = entity.CreatedTime,
                UpdatedTime = entity.UpdatedTime
            };
        }

        /// <inheritdoc />
        public async Task<bool> DelByIdsAsync(List<decimal> ids)
        {
            if (ids is null || ids.Count == 0)
            {
                return false;
            }

            var printTenant = PrintTenant;
            var rows = await Db.Queryable<SysPrintTemplate>()
                .NotDel()
                .Where(x => ids.Contains(x.Id))
                .WhereIF(!string.IsNullOrEmpty(printTenant), x => x.TenantId == printTenant)
                .ToListAsync();

            var allowedIds = rows.Select(x => x.Id).ToList();
            if (allowedIds.Count == 0)
            {
                return false;
            }

            await Db.Updateable<SysPrintTemplate>()
                .SetColumns(x => x.IsDeleted == true)
                .SetColumns(x => x.UpdatedTime == DateTime.Now)
                .Where(x => allowedIds.Contains(x.Id))
                .ExecuteCommandAsync();

            // 模板删了，文件管理里的 .rtpf 也一并删（失败不影响删除结果，只是留个孤儿文件）
            foreach (var row in rows.Where(x => x.FileId > 0))
            {
                try
                {
                    await FileService.DelByIdAsync(row.FileId);
                }
                catch
                {
                    // 文件存储短暂不可用：元数据已软删，孤儿文件由文件管理的清理任务处理
                }
            }

            return true;
        }

        /// <inheritdoc />
        public async Task<PrintTemplatePayload?> GetPayloadAsync(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                return null;
            }

            var trimmed = code.Trim();
            var printTenant = PrintTenant;
            var entity = await Db.Queryable<SysPrintTemplate>()
                .NotDel()
                .Where(x => x.Code == trimmed)
                .WhereIF(!string.IsNullOrEmpty(printTenant), x => x.TenantId == printTenant)
                .FirstAsync();

            if (entity is null)
            {
                return null;
            }

            return new PrintTemplatePayload
            {
                Id = entity.Id,
                Code = entity.Code,
                Title = string.IsNullOrWhiteSpace(entity.Title) ? entity.Name : entity.Title,
                Category = entity.Category,
                Version = entity.Version,
                TemplateType = entity.TemplateType,
                ParamsDef = entity.ParamsDef,
                Content = entity.Content,
                FileKey = entity.FileKey,
                FileSize = entity.FileSize
            };
        }

        /// <summary>把模板正文同名上传到文件管理，并回写文件主键/对象键/大小</summary>
        /// <remarks>
        /// 上传失败只警告（模板正文已经进 <see cref="SysPrintTemplate.Content"/>，打印不依赖文件流）；
        /// 演示环境文件存储走 MinIO，没装/没启动时不该阻断模板保存。
        /// </remarks>
        private async Task AttachFileAsync(SysPrintTemplate entity, string? content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return;
            }

            // 同一模板每次保存都重新上传正文（文件名固定 {code}.rtpf），旧文件随即没人引用：
            // 上传成功后把它删掉，避免「保存 N 次留 N 份文件」。
            var previousFileId = entity.FileId;

            try
            {
                var bytes = Encoding.UTF8.GetBytes(content);
                using var stream = new MemoryStream(bytes);
                var file = await FileService.UploadAsync(
                    stream,
                    $"{entity.Code}{Extension}",
                    ContentType,
                    BizType,
                    entity.Code,
                    isPublic: false);
                entity.FileId = file.Id;
                entity.FileKey = file.FileKey;
                entity.FileSize = bytes.Length;

                if (previousFileId > 0 && previousFileId != file.Id)
                {
                    try
                    {
                        await FileService.DelByIdAsync(previousFileId);
                    }
                    catch (Exception ex)
                    {
                        // 旧文件清理失败不影响本次保存（最多留一个孤儿文件）
                        LogSaveHelper.LogSaveError(ex, $"[降级] 删除旧打印模板文件失败：fileId={previousFileId}");
                    }
                }
            }
            catch
            {
                // 文件服务不可用：保留库里已存的 FileId/FileKey（可能是上一次成功的），正文照常落库
            }
        }

        /// <summary>编码唯一（同租户内，软删行不算）</summary>
        private async Task EnsureCodeUniqueAsync(string code, decimal excludeId)        {
            var printTenant = PrintTenant;
            var exists = await Db.Queryable<SysPrintTemplate>()
                .NotDel()
                .Where(x => x.Code == code)
                .WhereIF(!string.IsNullOrEmpty(printTenant), x => x.TenantId == printTenant)
                .WhereIF(excludeId > 0, x => x.Id != excludeId)
                .AnyAsync();

            if (exists)
            {
                throw Oops.Oh($"模板编码 {code} 已存在！");
            }
        }

        /// <summary>复制时生成新编码：源编码前缀 + 4 位随机，总长不超过 20</summary>
        /// <remarks>
        /// 唯一性检查必须把软删行列进来（唯一索引是 <c>(code, tenantid)</c> 且软删行仍占位），
        /// 所以这里用 <c>IgnoreAllFilters</c> 去掉软删过滤，再显式带上租户条件，
        /// 否则会误撞其它租户的同名编码、或者撞上本租户已删模板的编码（23505）。
        /// </remarks>
        private async Task<string> GenerateCopyCodeAsync(string sourceCode)
        {
            var tenantId = string.IsNullOrEmpty(PrintTenant) ? HttpContextHelper.TenantId : PrintTenant;
            for (var attempt = 0; attempt < 50; attempt++)
            {
                var suffix = "-" + Random.Shared.Next(1000, 10000);
                var keep = Math.Max(1, 20 - suffix.Length);
                var prefix = sourceCode.Length > keep ? sourceCode[..keep] : sourceCode;
                var code = prefix + suffix;

                var exists = await Db.Queryable<SysPrintTemplate>()
                    .IgnoreAllFilters()
                    .Where(x => x.TenantId == tenantId && x.Code == code)
                    .AnyAsync();
                if (!exists)
                {
                    return code;
                }
            }

            throw Oops.Oh("生成复制模板的编码失败，请稍后重试！");
        }

        /// <summary>手动指定新编码时的唯一性检查（含软删行）</summary>
        private async Task EnsureCopyCodeUniqueAsync(string code)
        {
            var tenantId = string.IsNullOrEmpty(PrintTenant) ? HttpContextHelper.TenantId : PrintTenant;
            var exists = await Db.Queryable<SysPrintTemplate>()
                .IgnoreAllFilters()
                .Where(x => x.TenantId == tenantId && x.Code == code)
                .AnyAsync();
            if (exists)
            {
                throw Oops.Oh($"模板编码 {code} 已存在（已删除的模板也占用编码），请换一个！");
            }
        }

        /// <summary>按字符上限截断（编码 20 / 名称 20 / 标题 100）</summary>
        /// <summary>打印服务工作租户校验：平台身份只能操作当前工作租户的模板</summary>
        private static void EnsureOwnedByPrintTenant(string? tenantId, string action)
        {
            var printTenant = PrintTenant;
            if (!string.IsNullOrEmpty(printTenant)
                && !string.Equals(tenantId, printTenant, StringComparison.OrdinalIgnoreCase))
            {
                throw Oops.Oh($"无权{action}其他租户的打印模板！");
            }
        }

        private static string Truncate(string value, int maxLength)
            => value.Length <= maxLength ? value : value[..maxLength];

        /// <summary>必填与格式校验</summary>
        private static void Validate(SysPrintTemplateSaveDto data)
        {
            if (data is null)
            {
                throw Oops.Oh("模板数据为空！");
            }

            if (string.IsNullOrWhiteSpace(data.Code))
            {
                throw Oops.Oh("请填写模板编码！");
            }

            if (data.Code.Trim().Length > 20)
            {
                throw Oops.Oh("模板编码最长 20 个字符！");
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                throw Oops.Oh("请填写模板名称！");
            }

            if (data.Name.Trim().Length > 20)
            {
                throw Oops.Oh("模板名称最长 20 个字符（更长的标题请填「展示标题」）！");
            }
        }

        /// <summary>正文必须是合法 JSON（.rtpf 就是 JSON），空正文返回 null</summary>
        /// <summary>
        /// 模板类型归一：只认 0（网页打印）/ 1（蓝牙打印），其它值一律按网页打印落库，
        /// 免得前端传个脏值进来，列表页和打印端对不上。
        /// </summary>
        private static int NormalizeType(int type) =>
            type == SysPrintTemplateType.Bluetooth ? SysPrintTemplateType.Bluetooth : SysPrintTemplateType.Web;

        private static string? NormalizeContent(string? content)
        {
            if (string.IsNullOrWhiteSpace(content))
            {
                return null;
            }

            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(content);
            }
            catch (System.Text.Json.JsonException)
            {
                throw Oops.Oh("模板正文不是合法的 .rtpf（JSON）内容！");
            }

            return content;
        }

        /// <summary>参数定义必须是 JSON 数组，空值返回 null</summary>
        private static string? NormalizeParams(string? paramsDef, bool allowNull)
        {
            if (string.IsNullOrWhiteSpace(paramsDef))
            {
                return allowNull ? null : null;
            }

            try
            {
                using var document = System.Text.Json.JsonDocument.Parse(paramsDef);
                if (document.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                {
                    throw Oops.Oh("参数定义必须是 JSON 数组，例如 [{\"name\":\"orderNo\",\"label\":\"订单号\",\"type\":\"text\"}]");
                }
            }
            catch (System.Text.Json.JsonException)
            {
                throw Oops.Oh("参数定义不是合法的 JSON！");
            }

            return paramsDef;
        }
    }
}
