using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 公共数据 · 中医药行业种子（幂等）：行业包 → 分类树 → 物料属性定义 → 物料与属性取值。
    /// </summary>
    /// <remarks>
    /// <para>
    /// 数据来自 <see cref="TcmMaterialSeedData"/>：PMCase 2026-11-19 抓取的 A+ 医学百科草稿库，
    /// 503 味中药材、18 个功效大类 / 54 个功效子类（见 PMCase 方案文档的风险项 R2——正式上线前应换药典数据源）。
    /// 这里种的是「出厂演示 + 录入起点」，平台侧在「公共数据」页签里改完就是正式数据。
    /// </para>
    /// <para>
    /// 幂等口径：行业按 Code、分类按 Code、属性按 Code、物料按 Code、属性取值按 (MaterialId, AttrId)。
    /// <b>已存在的行一律不覆盖</b>（用户改过的内容不能被下一次启动改回草稿值），只补缺；
    /// 软删行按编码复活复用，避免撞 (TenantId, Code) 唯一索引。
    /// </para>
    /// </remarks>
    public static partial class DBSeedService
    {
        /// <summary>中医药行业编码（<c>PLAT_MATERIAL.IndustryCode</c> 存的就是它，入库统一大写）</summary>
        public const string TcmIndustryCode = "TCM";

        /// <summary>中医药分类树根编码（根节点「中药材」）</summary>
        private const string TcmRootCategoryCode = "TCM-CAT-ROOT";

        /// <summary>数据源（写进行业包说明，方便界面上一眼看出这批演示数据的来历）</summary>
        private const string TcmDataSourceNote =
            "数据源：PMCase 2026-11-19 A+ 医学百科草稿库（503 味中药材），仅作出厂演示；正式数据请以《中国药典》2020 年版一部与各省中药饮片炮制规范为准。";

        /// <summary>中医药物料属性定义（DataType：text / number / date / bool / select）</summary>
        /// <remarks>
        /// 字段口径按药典一部「中药饮片」项下的【来源（基原）】【性味与归经】【功能与主治】【用法与用量】【贮藏】
        /// 展开；毒性按「大毒 / 有毒 / 小毒」三级分法再拆出「无毒 / 微毒」。
        /// 全部 <c>IsRequired = false</c>：草稿数据本身有缺项（如 6 味没有功效主治），
        /// 设成必填会让用户改别的属性时被自己的历史数据挡住。
        /// </remarks>
        private static readonly (string Code, string Name, string DataType, string? Options, decimal OrderNo, string Description)[] TcmAttrSeeds =
        {
            ("tcm_origin", "基原（来源）", "text", null, 1,
                "科属种与药用部位，如「麻黄科植物草麻黄…的干燥草质茎」"),
            ("tcm_part", "药用部位", "select", "根及根茎类,茎木类,皮类,叶类,花类,果实种子类,全草类,动物类,矿物类,藻菌树脂类,其他类", 2,
                "按药用部位分类（数字中药真伪鉴别口径的 11 类）"),
            ("tcm_nature", "药性（四气）", "select", "寒,微寒,凉,平,温,微温,热", 3,
                "四气：寒 / 热 / 温 / 凉，另记微寒、微温"),
            ("tcm_flavor", "药味（五味）", "text", null, 4,
                "辛、甘、酸、苦、咸、淡、涩，可组合，如「辛、苦」"),
            ("tcm_meridian", "归经", "text", null, 5,
                "如「肺经、膀胱经」，可多经并列"),
            ("tcm_efficacy", "功效主治", "text", null, 6,
                "功能与主治，含炮制品差异（如蜜麻黄润肺止咳）"),
            ("tcm_toxicity", "毒性", "select", "无毒,微毒,小毒,有毒,大毒", 7,
                "三级分法：大毒 / 有毒 / 小毒，另有无毒、微毒"),
            ("tcm_dose", "用法用量", "text", null, 8,
                "药典口径的每日用量，如「2-9g」"),
            ("tcm_usage", "用法", "text", null, 9,
                "内服 / 外用的具体用法，如「煎服，5-10g」"),
            ("tcm_contra", "使用注意", "text", null, 10,
                "禁忌、配伍禁忌（十八反十九畏）与慎用人群"),
            ("tcm_processing", "炮制方法", "text", null, 11,
                "净制 / 切制 / 炮炙（炒、炙、煅、蒸、煮、燀）"),
            ("tcm_origin_place", "产地", "text", null, 12,
                "道地产区与主产地"),
            ("tcm_storage", "贮藏", "text", null, 13,
                "如「置干燥处，防潮、防蛀」"),
            ("tcm_standard", "标准来源", "text", null, 14,
                "如「《中国药典》2020 年版一部」或地方炮制规范"),
            ("tcm_first_record", "始载出处", "text", null, 15,
                "本草始载文献，如「《神农本草经》」"),
            ("tcm_alias", "别名", "text", null, 16,
                "别名 / 习称，如「猫薄荷」"),
            ("tcm_en", "英文名", "text", null, 17,
                "药材拉丁名或英文名，如「HERBA EPHEDRAE」")
        };

        /// <summary>
        /// 补种中医药公共物料数据（行业 / 分类 / 属性 / 物料 / 属性取值），返回新增行数。
        /// </summary>
        /// <remarks>
        /// 调用点：<c>DBInit.cs</c> 的种子段（<c>BaseCoreRuntime.SeedEnabled</c> 为真时），
        /// 必须晚于建表（<c>InitDBTable</c>）——这几张表由 CodeFirst 建。
        /// </remarks>
        public static int EnsureTcmMaterialSeeds(ISqlSugarClient db)
        {
            if (!db.DbMaintenance.IsAnyTable("PLAT_MATERIAL_INDUSTRY", false)
                || !db.DbMaintenance.IsAnyTable("PLAT_MATERIAL_CATEGORY", false)
                || !db.DbMaintenance.IsAnyTable("PLAT_MATERIAL_ATTR", false)
                || !db.DbMaintenance.IsAnyTable("PLAT_MATERIAL", false)
                || !db.DbMaintenance.IsAnyTable("PLAT_MATERIAL_ATTR_VALUE", false))
            {
                return 0;
            }

            // 行格式见 TcmMaterialSeedData：名称|一级分类|二级分类|药性|药味|归经|毒性|用法用量|功效主治|用法|使用注意|始载出处|英文名|别名|基原|药用部位|炮制方法|产地|贮藏|标准来源
            var rows = TcmMaterialSeedData.Rows
                .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(x => x.Split('|'))
                .Where(x => x.Length >= 20 && x[0].Length > 0)
                .ToList();

            if (rows.Count == 0)
            {
                return 0;
            }

            var added = 0;
            EnsureTcmIndustry(db, ref added);
            var categories = EnsureTcmCategories(db, rows, ref added);
            var attrs = EnsureTcmAttrs(db, ref added);
            added += EnsureTcmMaterials(db, rows, categories, attrs);

            if (added > 0)
            {
                LogSaveHelper.LogSysData($"补种中医药公共物料 +{added} 条（行业 {TcmIndustryCode}）", "DBSeed");
            }

            return added;
        }

        /// <summary>行业包：一行「中医药」（Code = TCM），对所有租户可见</summary>
        private static void EnsureTcmIndustry(ISqlSugarClient db, ref int added)
        {
            var existed = db.Queryable<PlatMaterialIndustry>()
                .IgnoreAllFilters()
                .Where(x => x.Code == TcmIndustryCode)
                .First();

            if (existed is not null)
            {
                if (existed.IsDeleted)
                {
                    db.Updateable<PlatMaterialIndustry>()
                        .SetColumns(x => new PlatMaterialIndustry { IsDeleted = false, IsEnabled = true })
                        .Where(x => x.Id == existed.Id)
                        .ExecuteCommand();
                    added++;
                }

                return;
            }

            // OrderNo 留间隔：以后加「电子装配」等行业时不用整体重排
            db.Insertable(new PlatMaterialIndustry
            {
                Id = YitIdHelper.NextId(),
                Code = TcmIndustryCode,
                Name = "中医药",
                Description = "中药材 / 中药饮片的公共主数据行业包。" + TcmDataSourceNote,
                OrderNo = 10,
                TenantId = string.Empty,
                OrgId = 0,
                IsDeleted = false,
                IsEnabled = true,
                CreatedId = 1,
                UpdatedId = 0
            }).ExecuteCommand();

            added++;
        }

        /// <summary>
        /// 分类树：根「中药材」→ 18 个一级（功效大类）→ 54 个二级（功效子类）。
        /// </summary>
        /// <returns>名称 → 主键的查找表（一级分类用「名称」，二级分类用「一级|二级」）</returns>
        /// <remarks>
        /// 分类编码按数据首次出现的顺序编号（<c>TCM-CAT-01</c> / <c>TCM-CAT-01-01</c>），
        /// 不写死 72 行常量：数据集调整后树结构自动跟着变，编码只在新增时用一次。
        /// </remarks>
        private static Dictionary<string, decimal> EnsureTcmCategories(ISqlSugarClient db, List<string[]> rows, ref int added)
        {
            var existing = db.Queryable<PlatMaterialCategory>().IgnoreAllFilters().ToList();
            var byCode = new Dictionary<string, PlatMaterialCategory>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in existing)
            {
                if (!string.IsNullOrWhiteSpace(row.Code))
                {
                    byCode[row.Code!] = row;
                }
            }

            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            // 本地函数里不能直接对 ref 参数自增（CS1628），先记到局部变量再回填
            var addedRows = 0;

            decimal EnsureRow(string code, string name, decimal mstId, decimal orderNo, string? description)
            {
                if (byCode.TryGetValue(code, out var existed))
                {
                    if (existed.IsDeleted)
                    {
                        db.Updateable<PlatMaterialCategory>()
                            .SetColumns(x => new PlatMaterialCategory { IsDeleted = false, IsEnabled = true })
                            .Where(x => x.Id == existed.Id)
                            .ExecuteCommand();
                        addedRows++;
                    }

                    return existed.Id;
                }

                var row = new PlatMaterialCategory
                {
                    Id = YitIdHelper.NextId(),
                    MstId = mstId,
                    Code = code,
                    Name = name,
                    IndustryCode = TcmIndustryCode,
                    Description = description,
                    OrderNo = orderNo,
                    TenantId = string.Empty,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                    UpdatedId = 0
                };
                db.Insertable(row).ExecuteCommand();
                byCode[code] = row;
                addedRows++;
                return row.Id;
            }

            var rootId = EnsureRow(TcmRootCategoryCode, "中药材", 0, 1,
                "中医药行业包的中药材分类树（按功效分类）。" + TcmDataSourceNote);

            var order = 0;
            foreach (var group in rows.GroupBy(x => x[1]))
            {
                order++;
                var cat1Code = $"TCM-CAT-{order:D2}";
                var cat1Id = EnsureRow(cat1Code, group.Key, rootId, order, null);
                map[group.Key] = cat1Id;

                var subOrder = 0;
                foreach (var sub in group.Where(x => x[2].Length > 0).GroupBy(x => x[2]))
                {
                    subOrder++;
                    var cat2Id = EnsureRow($"{cat1Code}-{subOrder:D2}", sub.Key, cat1Id, subOrder, null);
                    map[$"{group.Key}|{sub.Key}"] = cat2Id;
                }
            }

            added += addedRows;
            return map;
        }

        /// <summary>属性定义（17 个），返回编码 → 主键的查找表</summary>
        private static Dictionary<string, decimal> EnsureTcmAttrs(ISqlSugarClient db, ref int added)
        {
            var existing = db.Queryable<PlatMaterialAttr>().IgnoreAllFilters().ToList();
            var byCode = new Dictionary<string, PlatMaterialAttr>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in existing)
            {
                if (!string.IsNullOrWhiteSpace(row.Code))
                {
                    byCode[row.Code!] = row;
                }
            }

            var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

            foreach (var seed in TcmAttrSeeds)
            {
                if (byCode.TryGetValue(seed.Code, out var existed))
                {
                    if (existed.IsDeleted)
                    {
                        db.Updateable<PlatMaterialAttr>()
                            .SetColumns(x => new PlatMaterialAttr { IsDeleted = false, IsEnabled = true })
                            .Where(x => x.Id == existed.Id)
                            .ExecuteCommand();
                        added++;
                    }

                    map[seed.Code] = existed.Id;
                    continue;
                }

                var row = new PlatMaterialAttr
                {
                    Id = YitIdHelper.NextId(),
                    Code = seed.Code,
                    Name = seed.Name,
                    // 行业限定到中医药，分类 0 = 该行业下全部物料（判定口径见 PlatMaterialAttrValueService.ApplicableAttrsAsync）
                    IndustryCode = TcmIndustryCode,
                    CategoryId = 0,
                    DataType = seed.DataType,
                    Options = seed.Options,
                    Unit = null,
                    IsRequired = false,
                    OrderNo = seed.OrderNo,
                    Description = seed.Description,
                    TenantId = string.Empty,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                    UpdatedId = 0
                };
                db.Insertable(row).ExecuteCommand();
                byCode[seed.Code] = row;
                map[seed.Code] = row.Id;
                added++;
            }

            return map;
        }

        /// <summary>物料（中药材 503 味）与属性取值，返回新增行数</summary>
        /// <remarks>
        /// 物料编码按数据行号 <c>TCM-0001</c>… 生成：编码只用于入库键与唯一索引，界面按名称查。
        /// 属性取值只补缺：已有 <c>(MaterialId, AttrId)</c> 行（含软删）一律跳过，用户改过的值不会被启动覆盖。
        /// </remarks>
        private static int EnsureTcmMaterials(
            ISqlSugarClient db,
            List<string[]> rows,
            Dictionary<string, decimal> categories,
            Dictionary<string, decimal> attrs)
        {
            var existing = db.Queryable<PlatMaterial>()
                .IgnoreAllFilters()
                .Where(x => x.IndustryCode == TcmIndustryCode)
                .ToList();
            var byCode = new Dictionary<string, PlatMaterial>(StringComparer.OrdinalIgnoreCase);
            foreach (var row in existing)
            {
                if (!string.IsNullOrWhiteSpace(row.Code))
                {
                    byCode[row.Code!] = row;
                }
            }

            var added = 0;
            var materialIds = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            var toInsert = new List<PlatMaterial>();

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var code = $"TCM-{i + 1:D4}";

                if (byCode.TryGetValue(code, out var existed))
                {
                    if (existed.IsDeleted)
                    {
                        db.Updateable<PlatMaterial>()
                            .SetColumns(x => new PlatMaterial { IsDeleted = false, IsEnabled = true })
                            .Where(x => x.Id == existed.Id)
                            .ExecuteCommand();
                        added++;
                    }

                    materialIds[code] = existed.Id;
                    continue;
                }

                // 二级分类缺失时挂一级分类（数据里有 18 味只有功效大类）
                var catKey = row[1] + "|" + row[2];
                var categoryId = categories.TryGetValue(catKey, out var cat2Id)
                    ? cat2Id
                    : categories[row[1]];

                var material = new PlatMaterial
                {
                    Id = YitIdHelper.NextId(),
                    Code = code,
                    Name = row[0],
                    Spec = "中药材",
                    IndustryCode = TcmIndustryCode,
                    CategoryId = categoryId,
                    Unit = "G",
                    Grade = MaterialGradeEnum.None,
                    TenantId = string.Empty,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = 1,
                    UpdatedId = 0
                };
                toInsert.Add(material);
                materialIds[code] = material.Id;
                added++;
            }

            if (toInsert.Count > 0)
            {
                db.Insertable(toInsert).ExecuteCommand();
            }

            // 已有属性取值：整表一次捞出（行数 = 物料数 × 属性数，量级很小），在内存里建键集合。
            // 不要用 `materialIdList.Contains(x.MaterialId)` 走 SQL IN：数百个 decimal 参数时 SqlSugar
            // 会翻译成空结果集（2026-11-19 实测：第二次启动重复插入，撞唯一索引
            // index_plat_material_attr_value_materialattr 的 23505，种子被降级日志吞掉）。
            var existingValues = db.Queryable<PlatMaterialAttrValue>()
                .IgnoreAllFilters()
                .ToList();
            var valueKeys = new HashSet<string>(
                existingValues.Select(x => $"{x.MaterialId}|{x.AttrId}"),
                StringComparer.Ordinal);

            var values = new List<PlatMaterialAttrValue>();

            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                var materialId = materialIds[$"TCM-{i + 1:D4}"];

                void Add(string attrCode, string? raw, IReadOnlyCollection<string>? options = null)
                {
                    if (string.IsNullOrWhiteSpace(raw))
                    {
                        return;
                    }

                    if (!attrs.TryGetValue(attrCode, out var attrId))
                    {
                        return;
                    }

                    var value = raw.Trim();
                    if (options is not null)
                    {
                        // 下拉取值必须是候选项之一，否则界面一保存就把它当非法值清掉
                        var matched = options.FirstOrDefault(x => string.Equals(x, value, StringComparison.OrdinalIgnoreCase));
                        if (matched is null)
                        {
                            return;
                        }

                        value = matched;
                    }

                    if (value.Length > 500)
                    {
                        value = value[..500];
                    }

                    if (!valueKeys.Add($"{materialId}|{attrId}"))
                    {
                        return;
                    }

                    values.Add(new PlatMaterialAttrValue
                    {
                        Id = YitIdHelper.NextId(),
                        MaterialId = materialId,
                        AttrId = attrId,
                        ValueText = value,
                        TenantId = string.Empty,
                        OrgId = 0,
                        IsDeleted = false,
                        IsEnabled = true,
                        CreatedId = 1,
                        UpdatedId = 0
                    });
                }

                Add("tcm_nature", row[3], TcmNatureOptions);
                Add("tcm_flavor", row[4]);
                Add("tcm_meridian", row[5]);
                Add("tcm_toxicity", row[6], TcmToxicityOptions);
                Add("tcm_dose", row[7]);
                Add("tcm_efficacy", row[8]);
                Add("tcm_usage", row[9]);
                Add("tcm_contra", row[10]);
                Add("tcm_first_record", row[11]);
                Add("tcm_en", row[12]);
                Add("tcm_alias", row[13]);
                // 2026-11-19 追加的 6 项：条目页有对应的段（【基原】/【炮制】/【贮藏】/【产地】），
                // 原抓取脚本没取，所以此前全是空值。来源页面没有的保持空着（不臆造）。
                Add("tcm_origin", row[14]);
                Add("tcm_part", row[15], TcmPartOptions);
                Add("tcm_processing", row[16]);
                Add("tcm_origin_place", row[17]);
                Add("tcm_storage", row[18]);
                Add("tcm_standard", row[19]);
            }

            // 分批写入：一次 Insertable 太多行会顶到 PostgreSQL 的参数上限
            foreach (var chunk in values.Chunk(800))
            {
                db.Insertable(chunk.ToList()).ExecuteCommand();
            }

            return added + values.Count;
        }

        /// <summary>药性候选值（与 TcmAttrSeeds 里 tcm_nature 的 Options 保持一致）</summary>
        private static readonly string[] TcmNatureOptions = { "寒", "微寒", "凉", "平", "温", "微温", "热" };

        /// <summary>毒性候选值（与 TcmAttrSeeds 里 tcm_toxicity 的 Options 保持一致）</summary>
        private static readonly string[] TcmToxicityOptions = { "无毒", "微毒", "小毒", "有毒", "大毒" };

        /// <summary>药用部位候选值（与 TcmAttrSeeds 里 tcm_part 的 Options 保持一致，11 类）</summary>
        private static readonly string[] TcmPartOptions =
        {
            "根及根茎类", "茎木类", "皮类", "叶类", "花类", "果实种子类",
            "全草类", "动物类", "矿物类", "藻菌树脂类", "其他类"
        };
    }
}
