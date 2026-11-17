using System.Text.Json;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain;

public static partial class DBSeedService
{
    /// <summary>
    /// 演示样例的版本号：改样例内容时 +1，老库启动会按「先清空再生成」整体重建。
    /// </summary>
    private const int ReportSampleVersion = 5;

    /// <summary>样例行的备注（同时作为版本标记，与 <see cref="ReportSampleVersion"/> 对应）</summary>
    private const string ReportSampleRemark = "示例数据 v5（表格 + 画布，类 Excel 已下线）";

    /// <summary>
    /// 演示用报表样例：每个租户 2 个数据集 + 3 张报表（全部**自由画布**布局），
    /// 平台侧 1 个跨租户数据集 + 2 张报表。
    /// </summary>
    /// <remarks>
    /// <para>用途是「装好就能点开看效果」：样例 SQL 全部是只读 SELECT，不依赖业务数据量；
    /// 用户清单按 <c>@tenantId</c> 过滤，平台统计才跨租户。</para>
    /// <para>「先清空再生成」：报表布局是一张画布（<c>CanvasDef</c>），列表里点「设计」才有内容可编辑。
    /// 老版本样例是 Chart / Table 布局、没有 CanvasDef，点「设计」进去是空白画布——这里通过
    /// <c>Remark != 当前版本</c> 或「不是画布布局」识别老样例，整批硬删后重建。</para>
    /// <para>编码不超过 20（BaseCode 列宽），所以都是 <c>demo_xxx</c> 短码。</para>
    /// </remarks>
    public static int EnsureReportSamples(ISqlSugarClient db)
    {
        if (!db.DbMaintenance.IsAnyTable("SYS_REPORT_DATASET", false) || !db.DbMaintenance.IsAnyTable("SYS_REPORT", false))
        {
            return 0;
        }

        ResetLegacySamples(db);

        var added = 0;

        // 租户作用域 = 有「报表管理」页签的租户（与 EnsureReportMenus 同口径）
        var tenantIds = SafeQuery(() => db.Queryable<SysMenu>()
            .Where(x => x.Code == "sys_report" && !x.IsDeleted && x.TenantId != null && x.TenantId != "")
            .Select(x => x.TenantId!)
            .Distinct()
            .ToList()) ?? [];

        foreach (var tenantId in tenantIds)
        {
            try
            {
                EnsureTenantSamples(db, tenantId, ref added);
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, "EnsureReportSamples tenant=" + tenantId);
            }
        }

        try
        {
            EnsurePlatformSamples(db, ref added);
        }
        catch (Exception ex)
        {
            LogSaveHelper.LogSaveError(ex, "EnsureReportSamples platform");
        }

        if (added > 0)
        {
            LogSaveHelper.LogSysData($"补齐报表样例 +{added} 条", "DBSeed");
        }

        return added;
    }

    /// <summary>
    /// 识别并清空老版本样例：编码以 <c>demo_</c> 开头、备注不是当前版本、被软删，或「画布布局却没有画布 JSON」。
    /// </summary>
    /// <remarks>
    /// 硬删（不走软删）：这些是种子造的数据，留着软删行只会让唯一索引挡住建新行。
    /// 连带清掉引用了这些样例报表的收藏与订阅，避免界面上留下点不开的条目。
    /// 注意不能要求「必须是画布布局」：v4 起有一张表格布局的查询样例（<c>demo_user_query</c>）。
    /// </remarks>
    private static void ResetLegacySamples(ISqlSugarClient db)
    {
        try
        {
            var stale = db.Queryable<SysReport>().IgnoreAllFilters()
                .Where(x => x.Code != null
                            && x.Code.StartsWith("demo_")
                            && (x.Remark != ReportSampleRemark
                                || x.IsDeleted
                                || (x.LayoutMode == (int)ReportLayoutModeEnum.Canvas
                                    && (x.CanvasDef == null || x.CanvasDef == ""))))
                .Any();

            if (!stale)
            {
                return;
            }

            var reportIds = db.Queryable<SysReport>().IgnoreAllFilters()
                .Where(x => x.Code != null && x.Code.StartsWith("demo_"))
                .Select(x => x.Id)
                .ToList();

            if (reportIds.Count > 0)
            {
                try
                {
                    db.Deleteable<SysReportFavorite>().Where(x => reportIds.Contains(x.ReportId)).ExecuteCommand();
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, "清理样例报表收藏失败（忽略）");
                }

                try
                {
                    db.Deleteable<SysReportSubscription>().Where(x => reportIds.Contains(x.ReportId)).ExecuteCommand();
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, "清理样例报表订阅失败（忽略）");
                }
            }

            db.Deleteable<SysReport>().Where(x => x.Code != null && x.Code.StartsWith("demo_")).ExecuteCommand();
            db.Deleteable<SysReportDataset>().Where(x => x.Code != null && x.Code.StartsWith("demo_")).ExecuteCommand();
            LogSaveHelper.LogSysData("清理旧版报表样例（统一改为画布布局）", "DBSeed");
        }
        catch (Exception ex)
        {
            LogSaveHelper.LogSaveError(ex, "清理旧版报表样例失败");
        }
    }

    private static void EnsureTenantSamples(ISqlSugarClient db, string tenantId, ref int added)
    {
        var trendId = EnsureDataset(db, tenantId, "demo_sales_trend", "月度销售趋势",
            """
            select to_char(m, 'YYYY-MM') as "月份",
                   (1200 + (extract(month from m)::int * 137) % 900) as "销售额",
                   (30 + (extract(month from m)::int * 7) % 60) as "订单数"
            from generate_series(date_trunc('month', current_date) - interval '11 month',
                                 date_trunc('month', current_date), interval '1 month') as m
            order by m
            """,
            crossTenant: false, ref added);
        var userListId = EnsureDataset(db, tenantId, "demo_user_list", "本租户用户清单",
            """
            select username as "账号", nickname as "昵称", createdtime as "创建时间"
            from sys_user
            where isdeleted = false and tenantid = @tenantId
              and (@beginDate::date is null or createdtime >= @beginDate::date)
              and (@endDate::date is null or createdtime < @endDate::date + interval '1 day')
            order by createdtime desc
            """,
            crossTenant: false, ref added,
            paramDef:
            """
            [{"name":"beginDate","label":"开始日期","type":3,"required":false},
             {"name":"endDate","label":"结束日期","type":3,"required":false}]
            """);

        EnsureReport(db, tenantId, "demo_sales_chart", "月度销售趋势图", trendId,
            BuildCanvas(
                CanvasText("t1", "月度销售趋势", 24, 20, 420, 44, 1),
                CanvasChart("c1", "月度销售趋势（示例数据）", "月份", "销售额", 24, 76, 720, 360, 2)),
            ref added);

        EnsureReport(db, tenantId, "demo_user_table", "本租户用户清单", userListId,
            BuildCanvas(
                CanvasText("t1", "本租户用户清单", 24, 20, 420, 44, 1),
                CanvasTable("t2", 24, 76, 940, 420, 2)),
            ref added);

        EnsureReport(db, tenantId, "demo_board", "月度经营看板", trendId,
            BuildCanvas(
                CanvasText("t1", "月度经营看板（示例数据）", 24, 16, 520, 48, 1),
                CanvasChart("c1", "销售额趋势", "月份", "销售额", 24, 72, 560, 300, 2),
                CanvasTable("t2", 24, 388, 940, 200, 3)),
            ref added);

        // 查询型报表：表格布局 + 日期区间参数（界面默认「近 7 天」，可切换当天/半个月/近一月/某月/半年/一年），
        // 是「自定义报表」页与运行页参数区的示例。
        EnsureReport(db, tenantId, "demo_user_query", "用户注册明细查询", userListId,
            string.Empty, ref added,
            paramDef:
            """
            [{"name":"beginDate","label":"注册日期","type":3,"required":false,
              "endName":"endDate","quickRange":"last7"}]
            """,
            layoutMode: (int)ReportLayoutModeEnum.Table);
    }

    private static void EnsurePlatformSamples(ISqlSugarClient db, ref int added)
    {
        var tenantUsersId = EnsureDataset(db, "PLATFORM", "demo_tenant_users", "各租户用户统计",
            """
            select tenantid as "租户", count(*) as "用户数"
            from sys_user
            where isdeleted = false
            group by tenantid
            order by count(*) desc
            """,
            crossTenant: true, ref added);

        EnsureReport(db, "PLATFORM", "demo_tenant_table", "各租户用户统计", tenantUsersId,
            BuildCanvas(
                CanvasText("t1", "各租户用户统计", 24, 20, 420, 44, 1),
                CanvasTable("t2", 24, 76, 940, 420, 2)),
            ref added);

        EnsureReport(db, "PLATFORM", "demo_tenant_chart", "各租户用户数", tenantUsersId,
            BuildCanvas(
                CanvasText("t1", "各租户用户数", 24, 20, 420, 44, 1),
                CanvasChart("c1", "各租户用户数（跨租户统计）", "租户", "用户数", 24, 76, 720, 360, 2)),
            ref added);
    }

    /// <summary>
    /// 取或建数据集：按 <c>Code + TenantId</c> 判断；已存在但备注不是当前版本时（极少见）就地校正。
    /// </summary>
    /// <param name="paramDef">数据集参数定义 JSON（SQL 里的 <c>@参数名</c>，可空）。</param>
    private static decimal? EnsureDataset(
        ISqlSugarClient db, string tenantId, string code, string name, string sql,
        bool crossTenant, ref int added, string? paramDef = null)
    {
        var existing = SafeQuery(() => db.Queryable<SysReportDataset>()
            .IgnoreAllFilters()
            .Where(x => x.Code == code && x.TenantId == tenantId)
            .First());
        if (existing is not null)
        {
            return existing.Id;
        }

        var dataset = new SysReportDataset
        {
            Id = YitIdHelper.NextId(),
            TenantId = tenantId,
            Code = code,
            Name = name,
            DatasetType = (int)ReportDatasetTypeEnum.LocalSql,
            SqlText = sql,
            ParamDef = paramDef,
            FieldDef = null,
            RowLimit = 1000,
            TimeoutSeconds = 30,
            CrossTenant = crossTenant,
            CacheSeconds = 0,
            IsEnabled = true,
            IsDeleted = false,
            Remark = ReportSampleRemark,
            CreatedId = 1,
            CreatedTime = DateTime.Now
        };
        db.Insertable(dataset).ExecuteCommand();
        added++;
        return dataset.Id;
    }

    /// <summary>
    /// 取或建报表。
    /// </summary>
    /// <param name="canvasDef">完整的画布 JSON（表格布局的样例可以传空串，见 <paramref name="layoutMode"/>）。</param>
    /// <param name="paramDef">报表参数定义 JSON（可空）。</param>
    /// <param name="layoutMode">布局方式，默认自由画布（<see cref="ReportLayoutModeEnum.Canvas"/>）。</param>
    private static void EnsureReport(
        ISqlSugarClient db, string tenantId, string code, string name, decimal? datasetId, string canvasDef,
        ref int added, string? paramDef = null, int layoutMode = (int)ReportLayoutModeEnum.Canvas)
    {
        if (datasetId is null)
        {
            return;
        }

        bool exists;
        try
        {
            exists = db.Queryable<SysReport>()
                .IgnoreAllFilters()
                .Where(x => x.Code == code && x.TenantId == tenantId)
                .Any();
        }
        catch
        {
            return;
        }

        if (exists)
        {
            return;
        }

        db.Insertable(new SysReport
        {
            Id = YitIdHelper.NextId(),
            TenantId = tenantId,
            Code = code,
            Name = name,
            Category = "示例",
            DatasetId = datasetId.Value,
            LayoutMode = layoutMode,
            ColumnDef = null,
            ChartDef = null,
            CanvasDef = canvasDef,
            ParamDef = paramDef,
            PageSize = 50,
            PaperSize = "A4",
            Orientation = "Portrait",
            IsEnabled = true,
            IsDeleted = false,
            Remark = ReportSampleRemark,
            CreatedId = 1,
            CreatedTime = DateTime.Now
        }).ExecuteCommand();
        added++;
    }

    // ───────────────────────────── 画布 JSON ─────────────────────────────

    /// <summary>
    /// 拼画布 JSON：<c>{"canvas":{width,height,unit,grid},"components":[...]}</c>，
    /// 与 <c>BaseCore.Admin\Infrastructure\ReportCanvasModel.cs</c> 的 <c>ReportCanvasSpec</c> 对齐（camelCase）。
    /// </summary>
    /// <remarks>
    /// 这里的参数是「组件对象」，不是组件 JSON 字符串：早先 <c>CanvasText(...) + CanvasChart(...)</c>
    /// 把两份完整画布 JSON 拼起来，结果是非法 JSON，<c>Parse</c> 直接退回空白画布 ——
    /// 列表点「设计」进去一片空白就是这个原因（v3 修正，老样例按备注版本整体重建）。
    /// </remarks>
    private static string BuildCanvas(params object[] components)
        => JsonSerializer.Serialize(new
        {
            canvas = new { width = 1000, height = 600, unit = "px", grid = 8 },
            components
        });

    private static object CanvasText(string id, string text, decimal x, decimal y, decimal w, decimal h, decimal z)
        => new
        {
            id,
            type = "text",
            x,
            y,
            w,
            h,
            z,
            props = new { text, fontSize = 24, bold = true, align = "left" }
        };

    private static object CanvasChart(
        string id, string title, string labelField, string valueField,
        decimal x, decimal y, decimal w, decimal h, decimal z)
        => new
        {
            id,
            type = "chart",
            x,
            y,
            w,
            h,
            z,
            props = new { chartType = "bar", title, labelField, valueField }
        };

    private static object CanvasTable(string id, decimal x, decimal y, decimal w, decimal h, decimal z)
        => new { id, type = "table", x, y, w, h, z, props = new { } };

    private static T? SafeQuery<T>(Func<T?> query)
        where T : class
    {
        try
        {
            return query();
        }
        catch
        {
            return null;
        }
    }
}
