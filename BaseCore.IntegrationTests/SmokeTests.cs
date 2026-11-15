using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Xunit;

namespace BaseCore.IntegrationTests;

/// <summary>集成测试集合定义：全组共用一份宿主夹具（只起一次宿主）。</summary>
[CollectionDefinition(Name)]
public sealed class HostCollection : ICollectionFixture<HostFixture>
{
    /// <summary>集合名。</summary>
    public const string Name = "host";
}

/// <summary>
/// 端到端冒烟：登录 → 网格查询 → 导入模板/导出 → 垃圾站恢复。
/// </summary>
/// <remarks>
/// 走真实宿主 + 真实 PostgreSQL / Redis（见 <see cref="HostFixture"/>）；依赖不可用时整组 Skip。
/// 用例自己造的数据（消息模板）在结束时永久删除，不往本地库留垃圾。
/// </remarks>
[Collection(HostCollection.Name)]
public sealed class SmokeTests(HostFixture host)
{
    private const string TemplateEntity = "SysMessageTemplate";

    [Fact]
    public async Task Login_with_platform_account_returns_bearer_token()
    {
        var token = await host.GetTokenAsync();

        Assert.False(string.IsNullOrWhiteSpace(token));
        // Furion 的 JWT 以 eyJ 开头的 base64url 头
        Assert.StartsWith("ey", token);
    }

    [Fact]
    public async Task Grid_query_returns_paged_rows()
    {
        var root = await host.PostAsync("/api/SysUser/List", new
        {
            pageIndex = 1,
            pageSize = 10,
        });

        var data = HostFixture.DataOf(root, "用户网格查询");
        Assert.True(data.TryGetProperty("totalCount", out var total), "分页结果里没有 totalCount。");
        Assert.True(total.GetInt32() >= 1, "平台用户表里至少该有一条账号（platadmin）。");

        Assert.True(data.TryGetProperty("datas", out var rows) && rows.ValueKind == JsonValueKind.Array,
            "分页结果里没有 datas 数组。");
        Assert.True(rows.GetArrayLength() >= 1, "第一页没有数据行。");
    }

    [Fact]
    public async Task Import_template_export_and_import_round_trip()
    {
        // 种子数据不建导入配置，所以新库上这条用例自己造一份最小配置（两个字段），跑完删掉；
        // 库里有现成配置时优先用它，避免往别人的库上加配置。
        var existing = await FindImportConfigCodeAsync();
        var createdConfigId = 0m;
        var code = existing;

        if (string.IsNullOrWhiteSpace(code))
        {
            (code, createdConfigId) = await CreateTempImportConfigAsync();
        }

        try
        {
            var (templateBytes, templateStatus, templateType, _) =
                await host.PostFileAsync("/api/UiDataTransfer/Template", new { code });
            Assert.Equal(HttpStatusCode.OK, templateStatus);
            AssertSteelXlsx(templateBytes, templateType, "导入模板");

            var (exportBytes, exportStatus, exportType, _) =
                await host.PostFileAsync("/api/UiDataTransfer/Export", new { code });
            Assert.Equal(HttpStatusCode.OK, exportStatus);
            AssertSteelXlsx(exportBytes, exportType, "导出文件");

            // 把空模板原样导回去：这条链路要能跑通并返回标准 ImportResult（不能 500）。
            var importResult = await ImportAsync(templateBytes, code!);
            Assert.True(importResult.TryGetProperty("masterRows", out _), $"导入结果里没有 masterRows：{HostFixture.Truncate(importResult.GetRawText())}");
        }
        finally
        {
            if (createdConfigId > 0)
            {
                await host.PostAsync("/api/SysImportConfig/Dels", new { ids = new[] { createdConfigId } });
            }
        }
    }

    [Fact]
    public async Task Recycle_restore_brings_back_soft_deleted_row()
    {
        await host.GetTokenAsync();

        // ① 记下垃圾站开关的原状态，测试结束按原样还回去
        var statusRoot = await host.PostAsync("/api/UiRecycle/Status");
        var wasEnabled = HostFixture.DataOf(statusRoot, "垃圾站开关状态").GetProperty("enabled").GetBoolean();

        // 编码列是 varchar(20)（消息模板/导入配置都一样），只能放 16 位：it + 14 位时间戳
        var code = $"it{DateTime.UtcNow:yyyyMMddHHmmss}";
        decimal templateId = 0;
        var purged = false;

        try
        {
            if (!wasEnabled)
            {
                var enabledRoot = await host.PostAsync("/api/UiRecycle/SetEnabled", new { enabled = true });
                Assert.True(HostFixture.DataOf(enabledRoot, "开启垃圾站").GetProperty("enabled").GetBoolean());
            }

            // ② 造一条自己的消息模板（平台作用域，库里的内置模板不允许删除，所以不能用种子数据）。
            // titleTemplate 是 NOT NULL 列：漏了它 Add 会 400，后面的查询就成了「查一条没建成功的记录」。
            HostFixture.DataOf(
                await host.PostAsync("/api/UiMessageTemplate/Add", new
                {
                    code,
                    name = "集成测试模板",
                    titleTemplate = "集成测试 {{.Code}}",
                    contentTemplate = "这是一条集成测试模板。",
                    isEnabled = true,
                }),
                "新增消息模板");

            templateId = await FindTemplateIdAsync(code);
            Assert.True(templateId > 0, $"刚新增的模板 {code} 在列表里查不到。");

            // ③ 软删，再从垃圾站里定位它
            HostFixture.DataOf(
                await host.PostAsync("/api/UiMessageTemplate/Dels", new { ids = new[] { templateId } }),
                "软删消息模板");

            var recycleList = HostFixture.DataOf(
                await host.PostAsync("/api/UiRecycle/List", new { entity = TemplateEntity, keyword = code, pageIndex = 1, pageSize = 50 }),
                "垃圾站列表");
            var ids = ReadIds(recycleList);
            Assert.Contains(templateId, ids);

            // ④ 恢复并确认它真的回到活动数据里
            var restore = HostFixture.DataOf(
                await host.PostAsync("/api/UiRecycle/Restore", new { entity = TemplateEntity, ids = new[] { templateId } }),
                "垃圾站恢复");
            Assert.Equal(1, restore.GetProperty("restored").GetInt32());

            await host.PostAsync("/api/UiMessageTemplate/List", new { code, pageIndex = 1, pageSize = 50 });
            Assert.True(await TemplateExistsAsync(code), $"恢复后模板 {code} 仍然查不到。");

            // ⑤ 清理：再软删一次，然后从垃圾站永久删除
            await host.PostAsync("/api/UiMessageTemplate/Dels", new { ids = new[] { templateId } });
            var purge = HostFixture.DataOf(
                await host.PostAsync("/api/UiRecycle/Purge", new { entity = TemplateEntity, ids = new[] { templateId } }),
                "垃圾站永久删除");
            purged = purge.GetProperty("purged").GetInt32() == 1;
            Assert.True(purged, $"永久删除失败：{HostFixture.Truncate(purge.GetRawText())}");
        }
        finally
        {
            // 清理兜底：前面哪一步炸了也要把造出来的数据删干净，不污染本地库
            if (!purged && templateId > 0)
            {
                try
                {
                    await host.PostAsync("/api/UiRecycle/Purge", new { entity = TemplateEntity, ids = new[] { templateId } });
                }
                catch (Exception)
                {
                    // 清理失败不掩盖原始失败
                }
            }

            if (!wasEnabled)
            {
                try
                {
                    await host.PostAsync("/api/UiRecycle/SetEnabled", new { enabled = false });
                }
                catch (Exception)
                {
                    // 同上
                }
            }
        }
    }

    private static void AssertSteelXlsx(byte[] bytes, string? contentType, string label)
    {
        Assert.True(bytes.Length > 0, $"{label} 是空文件。");
        // xlsx 是 zip 容器：头两字节固定 PK
        Assert.True(bytes.Length > 2 && bytes[0] == (byte)'P' && bytes[1] == (byte)'K',
            $"{label} 不是 xlsx（头字节不是 PK）：{Convert.ToHexString(bytes.AsSpan(0, Math.Min(bytes.Length, 8)))}");
        Assert.NotNull(contentType);
        Assert.Contains("spreadsheetml", contentType, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>挑一条库里已有的导入配置；没有就返回 null（由调用方决定是造一份还是跳过）。</summary>
    private async Task<string?> FindImportConfigCodeAsync()
    {
        var root = await host.PostAsync("/api/SysImportConfig/List", new { pageIndex = 1, pageSize = 20 });
        var data = HostFixture.DataOf(root, "导入配置列表");

        if (!data.TryGetProperty("datas", out var rows) || rows.ValueKind != JsonValueKind.Array || rows.GetArrayLength() == 0)
        {
            return null;
        }

        var code = rows[0].TryGetProperty("code", out var codeElement) ? codeElement.GetString() : null;
        Assert.False(string.IsNullOrWhiteSpace(code), "导入配置缺少 code。");
        return code;
    }

    /// <summary>
    /// 造一份最小导入配置（主表配置 + 两个字段映射），用于新库上跑通模板/导出/导入链路。
    /// </summary>
    /// <returns>配置编码与配置 Id（结束时按 Id 删）。</returns>
    private async Task<(string Code, decimal Id)> CreateTempImportConfigAsync()
    {
        // 编码列 varchar(20)：ic + 14 位时间戳（16 位）
        var code = $"ic{DateTime.UtcNow:yyyyMMddHHmmss}";
        HostFixture.DataOf(
            await host.PostAsync("/api/SysImportConfig/Add", new
            {
                code,
                name = "集成测试导入配置",
                entity = TemplateEntity,
                sheetName = "Sheet1",
                type = 0,
                matchField = "code",
                allowUpdate = true,
                showButtons = true,
                importEnabled = true,
                exportEnabled = true,
            }),
            "新增导入配置");

        var id = await FindImportConfigIdAsync(code);
        Assert.True(id > 0, $"刚新增的导入配置 {code} 查不到。");

        // 字段映射：编码（必填）+ 名称，够导出表头与回导识别列
        HostFixture.DataOf(
            await host.PostAsync("/api/SysImportConfigField/AddMst", new
            {
                mstId = id,
                datas = new object[]
                {
                    new { column = "code", title = "编码", required = true, orderNo = 1 },
                    new { column = "name", title = "名称", required = false, orderNo = 2 },
                },
            }),
            "新增导入配置字段");

        return (code, id);
    }

    /// <summary>按编码找导入配置 Id。</summary>
    private async Task<decimal> FindImportConfigIdAsync(string code)
    {
        var data = HostFixture.DataOf(
            await host.PostAsync("/api/SysImportConfig/List", new { code, pageIndex = 1, pageSize = 20 }),
            "导入配置列表");

        if (!data.TryGetProperty("datas", out var rows) || rows.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        foreach (var row in rows.EnumerateArray())
        {
            if (row.TryGetProperty("code", out var rowCode)
                && string.Equals(rowCode.GetString(), code, StringComparison.OrdinalIgnoreCase)
                && row.TryGetProperty("id", out var id))
            {
                return id.GetDecimal();
            }
        }

        return 0;
    }

    private async Task<JsonElement> ImportAsync(byte[] fileBytes, string code)
    {
        var token = await host.GetTokenAsync();
        using var form = new MultipartFormDataContent();
        using var file = new ByteArrayContent(fileBytes);
        file.Headers.ContentType = new MediaTypeHeaderValue(
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet");
        form.Add(file, "file", "template.xlsx");
        form.Add(new StringContent(code, Encoding.UTF8), "request.Code");

        using var request = new HttpRequestMessage(HttpMethod.Post, $"{host.BaseUrl}/api/UiDataTransfer/Import")
        {
            Content = form,
        };
        request.Headers.TryAddWithoutValidation("Authorization", $"Bearer {token}");

        using var response = await host.Client.SendAsync(request);
        var json = await response.Content.ReadAsStringAsync();
        Assert.False(string.IsNullOrWhiteSpace(json), "导入接口返回空正文。");
        using var doc = JsonDocument.Parse(json);
        return HostFixture.DataOf(doc.RootElement.Clone(), "导入模板回导");
    }

    private async Task<decimal> FindTemplateIdAsync(string code)
    {
        var data = HostFixture.DataOf(
            await host.PostAsync("/api/UiMessageTemplate/List", new { code, pageIndex = 1, pageSize = 50 }),
            "消息模板列表");
        if (!data.TryGetProperty("datas", out var rows) || rows.ValueKind != JsonValueKind.Array)
        {
            return 0;
        }

        foreach (var row in rows.EnumerateArray())
        {
            if (row.TryGetProperty("code", out var rowCode)
                && string.Equals(rowCode.GetString(), code, StringComparison.OrdinalIgnoreCase)
                && row.TryGetProperty("id", out var id))
            {
                return id.GetDecimal();
            }
        }

        return 0;
    }

    private async Task<bool> TemplateExistsAsync(string code) => await FindTemplateIdAsync(code) > 0;

    private static List<decimal> ReadIds(JsonElement data)
    {
        var ids = new List<decimal>();
        if (!data.TryGetProperty("items", out var items) || items.ValueKind != JsonValueKind.Array)
        {
            return ids;
        }

        foreach (var item in items.EnumerateArray())
        {
            if (item.TryGetProperty("id", out var id))
            {
                ids.Add(id.GetDecimal());
            }
        }

        return ids;
    }
}
