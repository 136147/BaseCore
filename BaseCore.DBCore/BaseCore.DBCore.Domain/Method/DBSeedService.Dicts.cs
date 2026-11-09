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
            ("ROLE", "角色模块", typeof(DataScopeType), "DATA_SCOPE", "数据范围")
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
            ("LOG", "日志模块", "LOG_ACTION", "操作类型", LabelValuedItems(typeof(LogActionEnum)))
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
                var module = EnsureModule(seed.ModuleCode, seed.ModuleName);
                var type = EnsureType(module, seed.TypeCode, seed.TypeName);
                var existingItems = ExistingItems(type);

                foreach (var (code, label, value) in seed.Items)
                {
                    if (existingItems.TryGetValue(code, out var existing))
                    {
                        // 已经有枚举名编码了：顺手收敛文案/值，并把历史上「编码=值」的同类行清掉
                        if (existingItems.Remove(value, out var duplicated))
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
