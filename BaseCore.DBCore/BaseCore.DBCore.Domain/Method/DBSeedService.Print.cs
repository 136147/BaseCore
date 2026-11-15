using System.Text.Encodings.Web;
using System.Text.Json;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 种子数据补齐（幂等）—— 打印服务的内置模板（partial）。
    /// </summary>
    /// <remarks>
    /// 这里只种「测试用」模板：正文 .rtpf 与业务模板一样存 <c>SYS_PRINT_TEMPLATE.Content</c>，
    /// 不写文件管理的对象键（<c>FileKey</c> 留空）——PrintHost 拉模板时优先取文件流、取不到就用列里的正文，
    /// 所以只种列里的正文不会让模板列表/预览出问题。
    /// </remarks>
    public static partial class DBSeedService
    {
        /// <summary>分页测试模板的编码（调试打印分页、接口冒烟都按这个码取模板）</summary>
        /// <remarks><c>SYS_PRINT_TASK.TemplateCode</c> / <c>SYS_PRINT_TEMPLATE.Code</c> 都是 varchar(20)，编码别超长。</remarks>
        public const string PrintPagingDemoCode = "paging_demo";

        /// <summary>
        /// 分页测试模板固定的明细行数。
        /// </summary>
        /// <remarks>
        /// A4 纵向（210×297，上下各 12mm 边距）+ 表格从 40mm 起、表头 8mm/行高 8mm，
        /// 渲染内核按 <c>floor((297-12-40-8)/8) = 29</c> 行/页切分，所以 75 行必然分成 3 页（29+29+17）。
        /// 改行数、页面尺寸或表格起点时这三者要一起算，否则「测试模板」自己就先不满一页了。
        /// </remarks>
        public const int PrintPagingDemoRowCount = 75;

        /// <summary>种子里的 JSON 一律按原文写中文（\uXXXX 在库里/文件里没法看）</summary>
        private static readonly JsonSerializerOptions PrintDemoJsonOptions = new()
        {
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            WriteIndented = false
        };

        /// <summary>
        /// 给每个租户补一份「分页测试模板」：明细固定 75 行，明显超过单页容量，
        /// 用来人工验证「浏览器打印 → 存 PDF 是否分页」。
        /// </summary>
        /// <remarks>
        /// <para>
        /// 页脚用两个 <c>type = pageinfo</c> 元素分别出「第几页」与「共几页」——PDF 存下来翻到第二页就能核对；
        /// 页脚元素不参与分页计算（渲染内核只按表格元素切行），所以它们是每页重复绘制的静态元素。
        /// </para>
        /// <para>
        /// 幂等：按「租户 + 编码」判断，已存在就跳过（用户在界面上改过/停用过测试模板，重启不会被覆盖回去）。
        /// </para>
        /// </remarks>
        public static int EnsurePrintPagingDemoTemplate(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("SYS_PRINT_TEMPLATE", false) || !db.DbMaintenance.IsAnyTable("SYS_TENANT", false))
            {
                return 0;
            }

            var tenantCodes = db.Queryable<SysTenant>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted)
                .Select(x => x.Code)
                .ToList()
                .Where(x => !string.IsNullOrWhiteSpace(x))
                .Select(x => x!.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (tenantCodes.Count == 0)
            {
                return 0;
            }

            var (content, paramsDef) = BuildPrintPagingDemoTemplate();
            var now = DateTime.Now;
            var added = 0;

            foreach (var tenantCode in tenantCodes)
            {
                var exists = db.Queryable<SysPrintTemplate>()
                    .IgnoreAllFilters()
                    .Any(x => x.Code == PrintPagingDemoCode && x.TenantId == tenantCode);
                if (exists)
                {
                    continue;
                }

                db.Insertable(new SysPrintTemplate
                {
                    Id = YitIdHelper.NextId(),
                    Code = PrintPagingDemoCode,
                    Name = "分页测试模板",
                    Title = "分页测试模板（网格超出单页）",
                    Category = "测试",
                    ParamsDef = paramsDef,
                    Content = content,
                    // 文件管理的对象键留空：种子只维护列里的正文，模板文件在界面上首次保存时才会落到文件服务
                    FileId = 0,
                    FileKey = null,
                    FileSize = 0,
                    Version = 1,
                    TemplateType = SysPrintTemplateType.Web,
                    Remark = $"内置测试模板：明细固定 {PrintPagingDemoRowCount} 行，用于验证打印存 PDF 是否分页（可停用，删了下次启动会补回来）",
                    OrgId = 0,
                    TenantId = tenantCode,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                    CreatedTime = now,
                    UpdatedTime = now
                }).ExecuteCommand();

                added++;
            }

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补齐打印分页测试模板（{PrintPagingDemoCode}）+{added} 条", "DBSeed");
            }

            return added;
        }

        /// <summary>
        /// 生成分页测试模板的正文与参数定义。
        /// </summary>
        /// <returns><c>Content</c>（.rtpf JSON）与 <c>ParamsDef</c>（参数定义 JSON 数组）</returns>
        private static (string Content, string ParamsDef) BuildPrintPagingDemoTemplate()
        {
            var rows = new List<object>(PrintPagingDemoRowCount);
            for (var i = 1; i <= PrintPagingDemoRowCount; i++)
            {
                var qty = i % 5 + 1;
                var price = Math.Round(12.5m + i, 2);
                rows.Add(new
                {
                    seq = i,
                    name = $"分页测试商品 {i:00}",
                    qty,
                    price,
                    amount = Math.Round(price * qty, 2)
                });
            }

            // 明细行的默认值必须是「JSON 数组的字符串」：打印页的参数弹窗对 array 参数用文本框回填，
            // 写成数组会被 String(value) 拼成 "[object Object],…"；字符串则原样进文本框、提交时按 JSON 解析。
            var itemsJson = JsonSerializer.Serialize(rows, PrintDemoJsonOptions);

            var paramList = new object[]
            {
                new
                {
                    name = "items",
                    label = "明细数据（默认 75 行）",
                    type = "array",
                    defaultValue = itemsJson,
                    required = false
                }
            };

            var elements = new object[]
            {
                new
                {
                    id = "t1", type = "text", x = 10.0, y = 10.0, w = 190.0, h = 9.0,
                    text = "分页测试模板（网格超出单页）", fontSize = 15.0, bold = true, align = "center"
                },
                new
                {
                    id = "t2", type = "text", x = 10.0, y = 21.0, w = 190.0, h = 12.0,
                    text = $"固定 {PrintPagingDemoRowCount} 行明细：A4 纵向每页约 29 行，预览与打印应分成 3 页；" +
                           "页脚页码用于核对「打印 → 存 PDF」是否真的分页。",
                    fontSize = 8.5, align = "left"
                },
                new
                {
                    id = "t3", type = "table", x = 10.0, y = 40.0, w = 190.0, h = 240.0,
                    source = "items", rowHeight = 8.0, headerHeight = 8.0, showHeader = true,
                    fontSize = 9.0, borderWidth = 0.2, borderColor = "#9aa3af",
                    columns = new object[]
                    {
                        new { title = "序号", field = "seq", width = 18.0, align = "center" },
                        new { title = "商品名称", field = "name", width = 70.0, align = "left" },
                        new { title = "数量", field = "qty", width = 22.0, align = "right" },
                        new { title = "单价", field = "price", width = 35.0, align = "right" },
                        new { title = "金额", field = "amount", width = 45.0, align = "right" }
                    }
                },
                // 页脚：第 {页码} 页 / 共 {总页数} 页 —— pageinfo 元素的 text 写 "total" 出总页数，留空出页码
                new { id = "f1", type = "text", x = 70.0, y = 286.0, w = 8.0, h = 6.0, text = "第", fontSize = 8.0, align = "right" },
                new { id = "f2", type = "pageinfo", x = 78.0, y = 286.0, w = 10.0, h = 6.0, fontSize = 8.0, align = "center" },
                new { id = "f3", type = "text", x = 88.0, y = 286.0, w = 20.0, h = 6.0, text = "页 / 共", fontSize = 8.0, align = "center" },
                new { id = "f4", type = "pageinfo", x = 108.0, y = 286.0, w = 10.0, h = 6.0, text = "total", fontSize = 8.0, align = "center" },
                new { id = "f5", type = "text", x = 118.0, y = 286.0, w = 10.0, h = 6.0, text = "页", fontSize = 8.0, align = "left" }
            };

            var document = new
            {
                version = 1,
                name = "分页测试模板（网格超出单页）",
                page = new
                {
                    width = 210.0,
                    height = 297.0,
                    orientation = "portrait",
                    margin = new { top = 12.0, right = 10.0, bottom = 12.0, left = 10.0 }
                },
                @params = paramList,
                elements
            };

            return (JsonSerializer.Serialize(document, PrintDemoJsonOptions), JsonSerializer.Serialize(paramList, PrintDemoJsonOptions));
        }
    }
}
