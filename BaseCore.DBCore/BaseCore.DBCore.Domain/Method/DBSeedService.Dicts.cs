using System.ComponentModel;
using System.Reflection;
using BaseCore.DBCore.Model;
using LogHelper;
using SqlSugar;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Domain
{
    /// <summary>
    /// 种子数据补齐（幂等）—— 字典 / 参数 / 枚举字典部分（partial）。
    /// </summary>
    /// <remarks>从 <c>DBSeedService.cs</c> 按「完整成员」机械搬迁，方法体逐行未改。</remarks>
    public static partial class DBSeedService
    {
        #region 字典 / 参数 / 枚举字典种子

        /// <summary>字典类型编码的最大长度：`SYS_PARAM_TYPE.code` 是 varchar(20)，超长 INSERT 会抛 22001</summary>
        private const int MaxDictTypeCodeLength = 20;

        /// <summary>枚举与「模块」的对应关系：父类型=模块，子类型=枚举，字典项=枚举值</summary>
        private static readonly (string ModuleCode, string ModuleName, Type EnumType, string TypeCode, string TypeName)[] EnumDictionarySeeds =
        {
            ("USER", "用户模块", typeof(SysUserEnum), "USER_STATUS", "用户状态"),
            ("USER", "用户模块", typeof(SysUserTypeEnum), "USER_TYPE", "用户类型"),
            ("USER", "用户模块", typeof(GenderEnum), "GENDER", "性别"),
            ("ROLE", "角色模块", typeof(SysRoleTypeEnum), "ROLE_TYPE", "角色类型"),
            ("TENANT", "租户模块", typeof(SysTenantEnum), "TENANT_STATUS", "租户状态"),
            ("MENU", "菜单模块", typeof(SysMenuEnum), "MENU_TYPE", "菜单类型"),
            ("MENU", "菜单模块", typeof(SysMenuOpenModeEnum), "MENU_OPEN_MODE", "打开方式"),
            ("APP", "应用模块", typeof(SysAppTypeEnum), "APP_TYPE", "应用类型"),
            ("NUMBER", "流水号模块", typeof(ResetTypeEnum), "RESET_TYPE", "重置方式"),
            ("SESSION", "会话模块", typeof(OnlineStatusEnum), "ONLINE_STATUS", "在线状态"),
            ("SESSION", "会话模块", typeof(DeviceTypeEnum), "DEVICE_TYPE", "设备类型"),
            ("SESSION", "会话模块", typeof(NetworkTypeEnum), "NETWORK_TYPE", "网络类型"),
            ("IMPORT", "导入模块", typeof(ImportTypeEnum), "IMPORT_TYPE", "导入类型"),
            ("PRINT", "打印模块", typeof(SysPrintTemplateTypeEnum), "PRINT_TEMPLATE_TYPE", "打印模板类型"),
            ("ROLE", "角色模块", typeof(DataScopeType), "DATA_SCOPE", "数据范围"),
            // 消息中心：渠道/订阅主体/发送状态三列在库里都是数字枚举，
            // 页面列规格写 dict: 之后，列表单元格与查询行下拉都按这几份字典走，不再显示裸数字。
            ("MSG", "消息模块", typeof(MessageChannelType), "MESSAGE_CHANNEL", "消息渠道"),
            ("MSG", "消息模块", typeof(MessageSubscriberType), "MSG_SUBSCRIBER_TYPE", "订阅主体类型"),
            ("MSG", "消息模块", typeof(MessageLogStatus), "MESSAGE_LOG_STATUS", "发送状态"),
            // 报表模块：数据集类型 / 布局方式 / 接口认证方式三列在库里都是数字枚举，
            // 页面列规格写 dict: 之后列表单元格与筛选下拉都按字典走（值必须是库里原始数字）。
            ("REPORT", "报表模块", typeof(ReportDatasetTypeEnum), "REPORT_DATASET_TYPE", "数据集类型"),
            ("REPORT", "报表模块", typeof(ReportLayoutModeEnum), "REPORT_LAYOUT_MODE", "报表布局"),
            ("REPORT", "报表模块", typeof(ReportApiAuthTypeEnum), "REPORT_API_AUTH_TYPE", "接口认证方式"),
            // 物料等级（ABC 分类）：PLAT_MATERIAL.GRADE 是数字枚举列，页面写 dict:MATERIAL_GRADE，
            // 列表单元格、表头筛选、表单下拉共用这一份字典，值就是库里的 0/1/2/3。
            ("MATERIAL", "物料模块", typeof(MaterialGradeEnum), "MATERIAL_GRADE", "物料等级")
        };

        /// <summary>没有 Description 特性的枚举，用这里的兜底文案</summary>
        /// <remarks>
        /// 声明顺序有讲究：静态字段按代码先后初始化，<see cref="ExplicitDictionarySeeds"/> 在初始化时就会调
        /// <see cref="GetLabel"/> 读这张表，所以它必须写在前面，否则种子一开始就是空的。
        /// </remarks>
        private static readonly Dictionary<string, string> LabelFallbacks = new(StringComparer.OrdinalIgnoreCase)
        {
            ["WaitAudit"] = "未审核",
            ["Normal"] = "正常",
            ["Disabled"] = "禁用",
            ["Locked"] = "锁定"
        };

        /// <summary>把枚举摊成「编码=枚举名、文案=Description、值=文案」的字典项</summary>
        /// <remarks>
        /// 只有「值不是数字」的枚举需要它：操作日志的动作在库表里就是中文字符串（SysOperationLog.ActionName），
        /// 字典必须跟着存同样的中文，否则日志页的「动作」筛选会一条也筛不出来。
        /// </remarks>
        private static (string Code, string Label, string Value)[] LabelValuedItems(Type enumType)
        {
            return Enum.GetValues(enumType).Cast<Enum>()
                .Select(x => (Code: x.ToString(), Label: x.GetLabel(), Value: x.GetLabel()))
                .ToArray();
        }

        /// <summary>值不是数字、但同样由枚举支撑的字典（编码 = 枚举名，值 = 界面文案）</summary>
        /// <remarks>
        /// 改动时记得同步各页面的 columns 规格（那里写的是 dict:LOG_ACTION）。
        /// </remarks>
        private static readonly (string ModuleCode, string ModuleName, string TypeCode, string TypeName, (string Code, string Label, string Value)[] Items)[] ExplicitDictionarySeeds =
        {
            ("LOG", "日志模块", "LOG_ACTION", "操作类型", LabelValuedItems(typeof(LogActionEnum))),
            // 启用状态：值必须是布尔列在库里的原始取值 true/false（不是 1/0），
            // 网格的「启用状态」下拉选中后直接以布尔提交，列表单元格与表头筛选也按 true/false 比对。
            ("SYS", "系统模块", "ENABLE_STATUS", "启用状态", new[]
            {
                ("Enabled", "启用", "true"),
                ("Disabled", "停用", "false")
            }),
            // 阅读状态同理：SYS_MESSAGE.ISREAD 是布尔列，值必须是 true/false。
            ("MSG", "消息模块", "READ_STATUS", "阅读状态", new[]
            {
                ("Unread", "未读", "false"),
                ("Read", "已读", "true")
            }),
            // 定时任务的三个取值是 static class 上的 int 常量（不是枚举），只能走显式种子；
            // 编码用英文标识符，值照原样写数字，网格下拉提交的就是这个数字。
            ("JOB", "任务模块", "JOB_AUTH_TYPE", "授权方式", new[]
            {
                ("None", "无", "0"),
                ("Bearer", "Bearer 令牌", "1"),
                ("ApiHeader", "自定义请求头", "2"),
                ("Basic", "Basic 认证", "3")
            }),
            ("JOB", "任务模块", "JOB_RUNTIME_STATUS", "运行状态", new[]
            {
                ("Normal", "正常", "0"),
                ("Running", "执行中", "1")
            }),
            ("JOB", "任务模块", "JOB_LAST_STATUS", "最近结果", new[]
            {
                ("Never", "未执行", "0"),
                ("Success", "成功", "1"),
                ("Failed", "失败", "2")
            }),
            // 执行日志的触发方式是字符串（Scheduled / Manual），不是枚举也不是数字；
            // 字典的值必须与库里存的英文码逐字一致，列表、详情与查询行下拉才都能翻成中文。
            ("JOB", "任务模块", "JOB_TRIGGER_TYPE", "触发方式", new[]
            {
                ("Scheduled", "定时触发", "Scheduled"),
                ("Manual", "手动触发", "Manual")
            }),
            // 打印日志的动作在库里存小写动作码（invoke/claim/print/preview/cancel/fail），
            // 字典的 Value 必须与它逐字一致，编码才是给人看的英文标识符。
            ("PRINT", "打印模块", "PRINT_LOG_ACTION", "打印动作", new[]
            {
                ("Invoke", "调用生成", "invoke"),
                ("Claim", "终端认领", "claim"),
                ("Print", "完成打印", "print"),
                ("Preview", "预览", "preview"),
                ("Cancel", "取消任务", "cancel"),
                ("Fail", "执行失败", "fail")
            }),
            ("PRINT", "打印模块", "PRINT_LOG_RESULT", "打印结果", new[]
            {
                ("Success", "成功", "true"),
                ("Failed", "失败", "false")
            }),
            // 计量单位：PLAT_MATERIAL.UNIT 存的是单位码（大写短码，如 PCS/KG），表单下拉提交的值就是它，
            // 所以字典的 Value 必须与库里存的码逐字一致；编码用英文词（Piece/Kilogram）给人看。
            // 注意：编码与值**不能只差大小写**——显式种子的去重逻辑按 `OrdinalIgnoreCase` 查键，
            // 只差大小写会被判成同一行（见下方「清理重复字典项」那段），必须换成真正不同的词（Piece→PCS、Carton→BOX）。
            // 默认值 PCS 写在页面字段规格的第 10 段 `def:` 里，同时服务端 Normalize 也兜底补 PCS。
            ("MATERIAL", "物料模块", "UNIT", "计量单位", new[]
            {
                ("Piece", "个", "PCS"),
                ("Machine", "台", "UNIT"),
                ("Suite", "套", "SET"),
                ("Carton", "箱", "BOX"),
                ("Package", "包", "PACK"),
                ("Sack", "袋", "BAG"),
                ("Bottle", "瓶", "BTL"),
                ("Barrel", "桶", "DRUM"),
                ("Reel", "卷", "ROLL"),
                ("Sheet", "张", "SHT"),
                ("Ampoule", "支", "AMP"),
                ("Tablet", "片", "TAB"),
                ("Group", "组", "GRP"),
                ("Couple", "对", "PAIR"),
                ("Kilogram", "千克", "KG"),
                ("Gram", "克", "G"),
                ("Milligram", "毫克", "MG"),
                ("Ton", "吨", "T"),
                ("Liter", "升", "L"),
                ("Milliliter", "毫升", "ML"),
                ("Meter", "米", "M"),
                ("Centimeter", "厘米", "CM"),
                ("Millimeter", "毫米", "MM"),
                ("SquareMeter", "平方米", "M2"),
                ("CubicMeter", "立方米", "M3")
            })
        };

        /// <summary>
        /// 把代码里的枚举写进数据字典（幂等）：模块 → 枚举类型 → 各枚举值
        /// </summary>
        /// <param name="tenantId">字典归属租户（模板租户和新租户都要各写一份）</param>
        public static void EnsureEnumDictionaries(ISqlSugarClient db, string tenantId, decimal operatorId)
        {
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return;
            }

            var modules = db.Queryable<SysParamType>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.TenantId == tenantId && x.MstId == 0)
                .ToList();

            var types = db.Queryable<SysParamType>()
                .IgnoreAllFilters()
                .Where(x => !x.IsDeleted && x.TenantId == tenantId && x.MstId != 0)
                .ToList();

            var addedTypes = 0;
            var addedItems = 0;
            var migratedItems = 0;

            // 模块/类型「缺就插、有就复用」——枚举种子和显式种子共用这一段，避免两套重复代码走岔
            SysParamType EnsureModule(string code, string name)
            {
                var module = modules.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));
                if (module is not null)
                {
                    return module;
                }

                module = new SysParamType
                {
                    Id = YitIdHelper.NextId(),
                    MstId = 0,
                    Code = code,
                    Name = name,
                    TenantId = tenantId,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                };

                db.Insertable(module).ExecuteCommand();
                modules.Add(module);
                addedTypes++;
                return module;
            }

            SysParamType EnsureType(SysParamType module, string code, string name)
            {
                var type = types.FirstOrDefault(x => x.MstId == module.Id
                    && string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase));

                if (type is not null)
                {
                    return type;
                }

                type = new SysParamType
                {
                    Id = YitIdHelper.NextId(),
                    MstId = module.Id,
                    Code = code,
                    Name = name,
                    TenantId = tenantId,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                };

                db.Insertable(type).ExecuteCommand();
                types.Add(type);
                addedTypes++;
                return type;
            }

            Dictionary<string, SysParam> ExistingItems(SysParamType type)
            {
                return db.Queryable<SysParam>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted && x.TenantId == tenantId && x.MstId == type.Id)
                    .ToList()
                    .Where(x => !string.IsNullOrWhiteSpace(x.Code))
                    .GroupBy(x => x!.Code!, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);
            }

            void AddItem(SysParamType type, string code, string name, string typeName, string? value = null)
            {
                if (name.Length > 20)
                {
                    name = name[..20];
                }

                db.Insertable(new SysParam
                {
                    Id = YitIdHelper.NextId(),
                    MstId = type.Id,
                    Code = code,
                    Name = name,
                    Value = value ?? code,
                    Description = $"{typeName}：{name}",
                    TenantId = tenantId,
                    OrgId = 0,
                    IsDeleted = false,
                    IsEnabled = true,
                    CreatedId = operatorId,
                }).ExecuteCommand();

                addedItems++;
            }

            foreach (var seed in EnumDictionarySeeds)
            {
                // SYS_PARAM_TYPE.code 是 varchar(20)：超长编码会让 INSERT 抛 22001，而且会把后面所有字典一起带停。
                // 这里显式跳过并留日志，别指望数据库报错来提醒。
                if (seed.TypeCode.Length > MaxDictTypeCodeLength)
                {
                    LogSaveHelper.LogSaveError($"[降级] 字典类型编码超过 {MaxDictTypeCodeLength} 字符，已跳过：{seed.TypeCode}（SYS_PARAM_TYPE.code 是 varchar({MaxDictTypeCodeLength})）", "DBSeed");
                    continue;
                }

                var module = EnsureModule(seed.ModuleCode, seed.ModuleName);
                var type = EnsureType(module, seed.TypeCode, seed.TypeName);
                var existingItems = ExistingItems(type);

                foreach (var value in Enum.GetValues(seed.EnumType))
                {
                    // 编码写枚举名称（Normal / Disabled / 待审核 …），值仍然写数字：
                    // 表单字段在库里是 int 枚举列，下拉提交的是 Value，编码换成名称只是为了人看得懂，值不能动。
                    var enumName = value.ToString() ?? Convert.ToInt32(value).ToString();
                    var itemValue = Convert.ToInt32(value).ToString();
                    var label = ((Enum)value).GetLabel();

                    if (existingItems.TryGetValue(enumName, out var existing))
                    {
                        // 已经有名称编码了：顺手把值/文案收敛，并把历史上留下的同类数字编码行清掉
                        if (existingItems.Remove(itemValue, out var duplicated))
                        {
                            db.Deleteable<SysParam>().Where(x => x.Id == duplicated.Id).ExecuteCommand();
                            LogSaveHelper.LogSysData($"清理重复字典项：{tenantId}/{seed.TypeCode}/{itemValue}（已由 {enumName} 取代）", "DBSeed");
                        }

                        if (!string.Equals(existing.Value, itemValue, StringComparison.Ordinal)
                            || !string.Equals(existing.Name, label, StringComparison.Ordinal))
                        {
                            db.Updateable<SysParam>()
                                .SetColumns(x => new SysParam { Name = label, Value = itemValue, Description = $"{seed.TypeName}：{label}" })
                                .Where(x => x.Id == existing.Id)
                                .ExecuteCommand();
                        }

                        continue;
                    }

                    if (existingItems.Remove(itemValue, out var numeric))
                    {
                        // 存量迁移：老库的编码是数字（早期种子写成 Convert.ToInt32），就地改成枚举名称，值和主键都不动
                        db.Updateable<SysParam>()
                            .SetColumns(x => new SysParam
                            {
                                Code = enumName,
                                Name = label,
                                Value = itemValue,
                                Description = $"{seed.TypeName}：{label}"
                            })
                            .Where(x => x.Id == numeric.Id)
                            .ExecuteCommand();

                        existingItems[enumName] = numeric;
                        migratedItems++;
                        continue;
                    }

                    // 再退一步：老库的编码可能是「中文枚举名」（早期成员名就是中文，如「启用」「页签」），
                    // 按值相同把它找回来，就地换成英文编码；主键与值都不动，只改编码与文案。
                    var legacyByValue = existingItems.Values
                        .FirstOrDefault(x => string.Equals(x.Value, itemValue, StringComparison.Ordinal));
                    if (legacyByValue is not null)
                    {
                        existingItems.Remove(legacyByValue.Code!);
                        db.Updateable<SysParam>()
                            .SetColumns(x => new SysParam
                            {
                                Code = enumName,
                                Name = label,
                                Value = itemValue,
                                Description = $"{seed.TypeName}：{label}"
                            })
                            .Where(x => x.Id == legacyByValue.Id)
                            .ExecuteCommand();

                        existingItems[enumName] = legacyByValue;
                        migratedItems++;
                        continue;
                    }

                    AddItem(type, enumName, label, seed.TypeName, itemValue);
                }
            }

            foreach (var seed in ExplicitDictionarySeeds)
            {
                if (seed.TypeCode.Length > MaxDictTypeCodeLength)
                {
                    LogSaveHelper.LogSaveError($"[降级] 字典类型编码超过 {MaxDictTypeCodeLength} 字符，已跳过：{seed.TypeCode}（SYS_PARAM_TYPE.code 是 varchar({MaxDictTypeCodeLength})）", "DBSeed");
                    continue;
                }

                var module = EnsureModule(seed.ModuleCode, seed.ModuleName);
                var type = EnsureType(module, seed.TypeCode, seed.TypeName);
                var existingItems = ExistingItems(type);

                foreach (var (code, label, value) in seed.Items)
                {
                    if (existingItems.TryGetValue(code, out var existing))
                    {
                        // 已经有枚举名编码了：顺手收敛文案/值，并把历史上「编码=值」的同类行清掉。
                        // 判 Id 是因为 existingItems 用的是 OrdinalIgnoreCase：编码与值只差大小写时
                        // （如 code=Piece/value=PCS 这种不算，但历史上 JOB_TRIGGER_TYPE 是 Scheduled/Scheduled），
                        // Remove(value) 会命中刚查到的同一行，把自己删掉——每次启动就在「删掉/重建」之间摇摆。
                        if (existingItems.Remove(value, out var duplicated) && duplicated.Id != existing.Id)
                        {
                            db.Deleteable<SysParam>().Where(x => x.Id == duplicated.Id).ExecuteCommand();
                            LogSaveHelper.LogSysData($"清理重复字典项：{tenantId}/{seed.TypeCode}/{value}（已由 {code} 取代）", "DBSeed");
                        }

                        if (!string.Equals(existing.Value, value, StringComparison.Ordinal)
                            || !string.Equals(existing.Name, label, StringComparison.Ordinal))
                        {
                            db.Updateable<SysParam>()
                                .SetColumns(x => new SysParam { Name = label, Value = value, Description = $"{seed.TypeName}：{label}" })
                                .Where(x => x.Id == existing.Id)
                                .ExecuteCommand();
                        }

                        continue;
                    }

                    if (existingItems.Remove(value, out var legacy))
                    {
                        // 存量迁移：老库的编码就是值（如 LOG_ACTION 的「新增」），就地改成枚举名，值与主键都不动
                        db.Updateable<SysParam>()
                            .SetColumns(x => new SysParam
                            {
                                Code = code,
                                Name = label,
                                Value = value,
                                Description = $"{seed.TypeName}：{label}"
                            })
                            .Where(x => x.Id == legacy.Id)
                            .ExecuteCommand();

                        existingItems[code] = legacy;
                        migratedItems++;
                        continue;
                    }

                    AddItem(type, code, label, seed.TypeName, value);
                }
            }

            if (addedTypes > 0 || addedItems > 0 || migratedItems > 0)
            {
                LogSaveHelper.LogSysData($"补齐数据字典：{tenantId} 类型 +{addedTypes}、字典项 +{addedItems}、存量迁移 {migratedItems}", "DBSeed");
            }
        }

        /// <summary>
        /// 给「所有」租户各补一份枚举/显式字典（幂等）
        /// </summary>
        /// <remarks>
        /// 为什么不是只补默认租户和模板租户：老库里已经建好的租户不会重新走一遍初始化，
        /// 新加的枚举（APP_TYPE / MENU_OPEN_MODE / RESET_TYPE / LOG_ACTION / IMPORT_TYPE）永远进不了它们的字典，
        /// 那些租户的管理员打开菜单页、应用页，下拉就是空的。
        /// PLATFORM 也补一份：平台页面的身份租户就是它，虽然接口有模板租户兜底，但字典页里能直接看到才不迷惑。
        /// </remarks>
        public static void EnsureAllTenantEnumDictionaries(ISqlSugarClient db, decimal operatorId)
        {
            var tenants = new List<string> { BrandingScope.PlatformTenantCode, TenantInitService.TemplateTenantCode, DBConfigHelper.DefaultCode };

            try
            {
                var codes = db.Queryable<SysTenant>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted)
                    .Select(x => x.Code)
                    .ToList();

                tenants.AddRange(codes.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!));
            }
            catch (Exception)
            {
                // 老库可能还没有 SYS_TENANT 表：只用前面三个固定作用域，不让整个种子流程挂掉
            }

            try
            {
                // 已经种过字典的租户也算数：租户表上被软删的租户（GFGG/HH/TEST 这类）数据还在，
                // 它们的菜单、页面照样能打开，字典漏了就只剩原始数值，所以按「有字典模块」判断更稳
                var existing = db.Queryable<SysParamType>()
                    .IgnoreAllFilters()
                    .Where(x => !x.IsDeleted && x.MstId == 0)
                    .Select(x => x.TenantId)
                    .ToList();

                tenants.AddRange(existing.Where(x => !string.IsNullOrWhiteSpace(x)).Select(x => x!));
            }
            catch (Exception)
            {
                // SYS_PARAM_TYPE 不存在（全新库首次初始化由调用点自己保证），忽略即可
            }

            foreach (var tenantId in tenants.Distinct(StringComparer.OrdinalIgnoreCase).ToList())
            {
                EnsureEnumDictionaries(db, tenantId, operatorId);
            }
        }

        /// <summary>取枚举值的展示文案：优先 Description 特性，其次兜底表，最后用枚举名</summary>
        private static string GetLabel(this Enum value)
        {
            var field = value.GetType().GetField(value.ToString());
            var description = field?.GetCustomAttribute<DescriptionAttribute>()?.Description;
            if (!string.IsNullOrWhiteSpace(description))
            {
                return description;
            }

            return LabelFallbacks.TryGetValue(value.ToString(), out var fallback) ? fallback : value.ToString();
        }

        #endregion
    }
}
