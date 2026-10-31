using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model.Base;
using Furion;
using Furion.DatabaseAccessor;
using LogHelper;
using Microsoft.AspNetCore.Http.HttpResults;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using Yitter.IdGenerator;
using static Dm.net.buffer.ByteArrayBuffer;

namespace BaseCore.DBCore.Method
{
    /// <summary>
    /// 初始化
    /// </summary>
    public static class DBInit
    {
        /// <summary>
        /// 初始化数据库表，可以在这里调用 SqlSugar 的 CodeFirst.InitTables 方法来创建数据库表
        /// </summary>
        public static void InitDBTable()
        {
            // 演示账号：独立开关（Security:InitDemoAccounts），与建表/种子数据解耦，
            // 便于在已有数据的库上单独补齐账号；默认关闭，生产环境请勿开启。
            if (AppSettingsConfigHelper.InitDemoAccounts)
            {
                try
                {
                    using var demoDb = ConnInit.GetDbNew();
                    InitDemoAccounts(demoDb).GetAwaiter().GetResult();
                }
                catch (Exception ex)
                {
                    LogSaveHelper.LogSaveError(ex, "初始化演示账号失败");
                }
            }

            // 读取配置文件是否需要初始化DB
            if (!DBConfigHelper.InitDB)
            {
                return;
            }

            // 检查是否已经初始化过一次，如果已经初始化过一次，可以选择跳过或者记录日志，避免重复初始化导致性能问题或者数据损坏
            if (CheckWriteDbInitOK())
            {
                return;
            }

            // 同步执行初始化：启动阶段就把表结构和种子数据准备好。
            // 原实现用 Task.Run + Task.Delay(1000) 在后台跑：首个请求可能在表还没建好时就打进来，
            // 且失败后只会写文件日志、不生成 AInitDB.txt，下次启动又重复执行一遍。
            try
            {
                // 获取 SqlSugarClient 实例
                using var db = ConnInit.GetDbNew();

                // 获取所有 .Model结尾的DLL 所有需要初始化的实体类型，可以通过反射获取程序集中的所有类，或者手动指定需要初始化的实体类型列表
                var listAs = ModelAssemblyLoader.GetModelAssemblies();

                db.InitTablesWithSugarTables(listAs);

                // 初始化表数据，可以在这里创建系统数据库或者执行一些系统级别的初始化操作，例如创建默认的管理员账号、初始化权限数据等
                InitSysData(db).GetAwaiter().GetResult();

                WriteDbInitOK();
            }
            catch (Exception ex)
            {
                // 写文件日志（不再静默吞掉异常，方便排查初始化失败原因）
                LogSaveHelper.LogSaveError(ex, "初始化数据库表失败");
            }
        }

        /// <summary>
        /// 初始化表数据，可以在这里创建系统数据库或者执行一些系统级别的初始化操作，例如创建默认的管理员账号、初始化权限数据等
        /// </summary>
        public static async Task InitSysData(ISqlSugarClient db)
        {
            // 幂等保护：种子数据一旦存在就直接跳过。
            // 原实现没有任何存在性检查，AInitDB.txt 丢失、换机器部署或换库后都会重复插入租户/菜单/权限，产生脏数据。
            if (await db.Queryable<SysTenant>().AnyAsync())
            {
                LogSaveHelper.LogSysData("检测到数据库已有基础数据，跳过种子数据初始化", "DBInit");

                return;
            }

            // 租户
            await db.Insertable(InitTenant()).ExecuteCommandAsync();

            // 组织
            await db.Insertable(InitSysOrg()).ExecuteCommandAsync();

            // 角色
            await db.Insertable(InitSysRole()).ExecuteCommandAsync();

            // 管理员用户
            await db.Insertable(InitAdminUser()).ExecuteCommandAsync();

            // 用户角色关联
            await db.Insertable(InitAdminUserRole()).ExecuteCommandAsync();

            // 流水号规则
            await db.Insertable(InitSysNumberRule()).ExecuteCommandAsync();

            // 菜单
            await db.Insertable(InitSysMenu()).ExecuteCommandAsync();

            // 菜单显示项
            await db.Insertable(InitSysMenuConfig()).ExecuteCommandAsync();

            // 平台角色
            await db.Insertable(InitPlatRole()).ExecuteCommandAsync();

            // 平台菜单
            await db.Insertable(InitPlatMenu()).ExecuteCommandAsync();

            // 平台角色-菜单权限
            await db.Insertable(InitPlatRolePermission()).ExecuteCommandAsync();

            // 平台角色-用户关联
            await db.Insertable(InitPlatRoleUser()).ExecuteCommandAsync();

        }

        #region 查看是否已初始化过数据库

        private static string InitDBFile = Path.Combine(System.AppDomain.CurrentDomain.BaseDirectory, "AInitDB.txt");

        public static void WriteDbInitOK()
        {
            try
            {

                File.WriteAllText(InitDBFile, "1");

            }
            catch (Exception)
            {

            }
        }

        public static bool CheckWriteDbInitOK()
        {
            try
            {
                if (File.Exists(InitDBFile))
                {
                    var res = File.ReadAllText(InitDBFile);

                    return res == "1";
                }
                else
                {
                    return false;
                }

            }
            catch (Exception)
            {

            }

            return false;
        }

        #endregion

        #region 初始化数据-避免使用脚本，切换数据库就GG

        private static string DefOrg = DBConfigHelper.DefaultCode;

        /// <summary>
        /// 初始化租户数据，可以在这里创建默认的租户信息，例如租户名称、租户编码、租户管理员账号等
        /// </summary>
        /// <returns></returns>
        public static SysTenant InitTenant()
        {
            var sysTenant = new SysTenant
            {
                Id = 1,
                Code = DefOrg,
                Name = "默认家族",
                RegionCode = "513134",
                AddRess = "广东省",
                DbConnectionString = string.Empty,
                DbType = DBConnType.PostgreSQL,
                CreatedId = 1,
                OrgId = 0,
                TenantId = DefOrg,
                Remark = "默认家族",
                Status = SysTenantEnum.启用,
            };

            return sysTenant;
        }

        /// <summary>
        /// 初始化组织数据
        /// </summary>
        /// <returns></returns>
        public static SysOrg InitSysOrg()
        {
            var sysOrg = new SysOrg
            {
                Id = 1,
                Code = DefOrg,
                Name = "默认家庭",
                CreatedId = 1,
                TenantId = DefOrg,
                OrgLevel = 1,
                OrgPath = $"/{DefOrg}",
                Description = "默认家庭"
            };
            return sysOrg;
        }

        public static List<SysRole> InitSysRole()
        {
            var results = new List<SysRole>();

            var sysRole = new SysRole
            {
                Id = 1,
                Name = "管理员",
                IsSys = true,
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
                IsSuperAdmin = true,
            };
            results.Add(sysRole);

            var sysRole1 = new SysRole
            {
                Id = 2,
                Name = "普通用户",
                IsSys = true,
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
            };
            results.Add(sysRole1);

            return results;

        }

        /// <summary>
        /// 初始化系统角色
        /// </summary>
        /// <returns></returns>
        public static List<SysUser> InitAdminUser()
        {
            var result = new List<SysUser>();

            var passWord = PasswordHelper.HashPassword(ResolveInitAdminPassword());

            var sysUser = new SysUser
            {
                Id = 1,
                UserCode = "admin",
                UserName = "超级管理员",
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
                Password = passWord,
                NickName = "超级管理员",
                Status = SysUserEnum.Normal,
                UserType = SysUserTypeEnum.SuperAdmin,
            };
            result.Add(sysUser);

            var guestUser = new SysUser
            {
                Id = 2,
                UserCode = "guest",
                UserName = "guest",
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
                Password = passWord,
                NickName = "游客",
                Status = SysUserEnum.Normal,
            };
            result.Add(guestUser);

            return result;
        }

        /// <summary>
        /// 解析内置账号（admin/guest）的初始密码。
        /// 优先读取配置 Security:InitAdminPassword；未配置时随机生成 16 位密码并写入日志文件，
        /// 不再使用 “123456” 这类出厂口令，避免初始化后即可被默认凭据登录。
        /// </summary>
        private static string ResolveInitAdminPassword()
        {
            var configuredPassword = AppSettingsConfigHelper.InitAdminPassword;
            if (!string.IsNullOrWhiteSpace(configuredPassword))
            {
                return configuredPassword.Trim();
            }

            var randomPassword = Guid.NewGuid().ToString("N")[..16];

            LogSaveHelper.LogSysData(
                "内置账号初始密码（随机生成）",
                $"DBInit.InitAdminUser{Environment.NewLine}admin/guest 初始密码：{randomPassword}{Environment.NewLine}请登录后立即修改；生产环境请通过 Security:InitAdminPassword 显式配置。");

            return randomPassword;
        }

        public static List<SysRoleUser> InitAdminUserRole()
        {
            var result = new List<SysRoleUser>();
            var sysUserRole = new SysRoleUser
            {
                Id = 1,
                UserId = 1,
                RoleId = 1,
                CreatedId = 1,
                TenantId = "",
                OrgId = 1,
            };
            result.Add(sysUserRole);
            var guestUserRole = new SysRoleUser
            {
                Id = 2,
                UserId = 2,
                RoleId = 2,
                CreatedId = 1,
                TenantId = "",
                OrgId = 1,
            };
            result.Add(guestUserRole);
            return result;
        }

        /// <summary>
        /// 初始化流水号规则数据
        /// </summary>
        public static SysNumberRule InitSysNumberRule()
        {
            var rule = new SysNumberRule
            {
                Id = 1,
                Code = "LG",
                Name = "用户编号",
                Prefix = "LG",
                Suffix = "",
                DateFormat = "yyyyMMdd",
                SequenceDigit = 6,
                ResetType = ResetTypeEnum.Daily,
                Description = "登录用户编号生成规则",
                CreatedId = 1,
                TenantId = "",
                OrgId = 0,
            };

            return rule;
        }

        /// <summary>
        /// 初始化菜单数据
        /// </summary>
        public static List<SysMenu> InitSysMenu()
        {
            var menus = new List<SysMenu>();

            // ===== 系统管理（菜单） =====
            var sysMenu = new SysMenu
            {
                Id = 1,
                MstId = 0,
                Code = "sys",
                Name = "系统管理",
                Icon = "fa-solid fa-gear",
                Type = SysMenuEnum.菜单,
                Path = "/sys",
                Description = "系统管理",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 1,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            };
            menus.Add(sysMenu);

            // ===== 用户管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 2,
                MstId = 1,
                Code = "sys_user",
                Name = "用户管理",
                Icon = "fa-solid fa-user",
                Type = SysMenuEnum.页签,
                Path = "/sys/user",
                Description = "管理系统用户",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 1,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // 用户管理 - 按钮
            menus.AddRange(CreateButtons(2, "sys_user", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 角色管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 7,
                MstId = 1,
                Code = "sys_role",
                Name = "角色管理",
                Icon = "fa-solid fa-users",
                Type = SysMenuEnum.页签,
                Path = "/sys/role",
                Description = "管理系统角色与权限",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 2,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            menus.AddRange(CreateButtons(7, "sys_role", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 菜单管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 12,
                MstId = 1,
                Code = "sys_menu",
                Name = "菜单管理",
                Icon = "fa-solid fa-sitemap",
                Type = SysMenuEnum.页签,
                Path = "/sys/menu",
                Description = "管理系统菜单与配置",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 3,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            menus.AddRange(CreateButtons(12, "sys_menu", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 首页（页签） =====
            menus.Add(new SysMenu
            {
                Id = 17,
                MstId = 0,
                Code = "home",
                Name = "首页",
                Icon = "fa-solid fa-house",
                Type = SysMenuEnum.页签,
                Path = "/home",
                Description = "系统首页仪表盘",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 0,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 组织管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 18,
                MstId = 1,
                Code = "sys_org",
                Name = "组织管理",
                Icon = "fa-solid fa-building",
                Type = SysMenuEnum.页签,
                Path = "/sys/org",
                Description = "管理组织架构",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 4,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(18, "sys_org", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 租户管理（页签） =====
            menus.Add(new SysMenu
            {
                Id = 19,
                MstId = 1,
                Code = "sys_tenant",
                Name = "租户管理",
                Icon = "fa-solid fa-hotel",
                Type = SysMenuEnum.页签,
                Path = "/sys/tenant",
                Description = "管理多租户",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 5,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(19, "sys_tenant", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 系统配置（页签） =====
            menus.Add(new SysMenu
            {
                Id = 30,
                MstId = 1,
                Code = "sys_config",
                Name = "系统配置",
                Icon = "fa-solid fa-sliders",
                Type = SysMenuEnum.页签,
                Path = "/sys/config",
                Description = "管理系统配置参数",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 6,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(30, "sys_config", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 数据字典（页签） =====
            menus.Add(new SysMenu
            {
                Id = 31,
                MstId = 1,
                Code = "sys_param",
                Name = "数据字典",
                Icon = "fa-solid fa-book",
                Type = SysMenuEnum.页签,
                Path = "/sys/param",
                Description = "管理系统数据字典",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 7,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(31, "sys_param", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 流水号规则（页签） =====
            menus.Add(new SysMenu
            {
                Id = 32,
                MstId = 1,
                Code = "sys_number_rule",
                Name = "流水号规则",
                Icon = "fa-solid fa-list-ol",
                Type = SysMenuEnum.页签,
                Path = "/sys/number-rule",
                Description = "管理流水号生成规则",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 8,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });
            menus.AddRange(CreateButtons(32, "sys_number_rule", new[] { "查询", "新增", "修改", "删除" }));

            // ===== 族谱管理（菜单） =====
            menus.Add(new SysMenu
            {
                Id = 33,
                MstId = 0,
                Code = "family",
                Name = "族谱管理",
                Icon = "fa-solid fa-tree",
                Type = SysMenuEnum.菜单,
                Path = "/family",
                Description = "管理家族族谱",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 2,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 文件管理（菜单） =====
            menus.Add(new SysMenu
            {
                Id = 34,
                MstId = 0,
                Code = "file",
                Name = "文件管理",
                Icon = "fa-solid fa-folder",
                Type = SysMenuEnum.菜单,
                Path = "/file",
                Description = "管理文件存储",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 3,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 消息管理（菜单） =====
            menus.Add(new SysMenu
            {
                Id = 35,
                MstId = 0,
                Code = "message",
                Name = "消息管理",
                Icon = "fa-solid fa-envelope",
                Type = SysMenuEnum.菜单,
                Path = "/message",
                Description = "管理系统消息",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 4,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            // ===== 日志管理（菜单） =====
            menus.Add(new SysMenu
            {
                Id = 36,
                MstId = 0,
                Code = "log",
                Name = "日志管理",
                Icon = "fa-solid fa-clipboard-list",
                Type = SysMenuEnum.菜单,
                Path = "/log",
                Description = "查看系统日志",
                IsVisible = true,
                IsEnabled = true,
                OrderNo = 5,
                CreatedId = 1,
                TenantId = DefOrg,
                OrgId = 0,
            });

            return menus;
        }

        private static List<SysMenu> CreateButtons(decimal mstId, string codePrefix, string[] actions)
        {
            var buttons = new List<SysMenu>();
            decimal id = mstId * 10 + 1;
            foreach (var action in actions)
            {
                buttons.Add(new SysMenu
                {
                    Id = id,
                    MstId = mstId,
                    Code = $"{codePrefix}_{GetActionSuffix(action)}",
                    Name = $"{action}",
                    Type = SysMenuEnum.按钮,
                    PermissionCode = $"{codePrefix}:{GetActionSuffix(action)}",
                    Description = $"{action}",
                    IsVisible = true,
                    IsEnabled = true,
                    OrderNo = id - mstId * 10,
                    CreatedId = 1,
                    TenantId = DefOrg,
                    OrgId = 0,
                });
                id++;
            }
            return buttons;
        }

        private static string GetActionSuffix(string action)
        {
            return action switch
            {
                "查询" => "list",
                "新增" => "add",
                "修改" => "upd",
                "删除" => "del",
                _ => action
            };
        }

        /// <summary>
        /// 初始化菜单显示项配置（页签的表格列定义）
        /// </summary>
        public static List<SysMenuConfig> InitSysMenuConfig()
        {
            var configs = new List<SysMenuConfig>();

            // ===== 用户管理（Id=2）的显示项 =====
            configs.AddRange(new[]
            {
                new SysMenuConfig { Id = 1, MstId = 2, FieldName = "UserCode", DisplayName = "用户编码", FieldType = "string", ColumnWidth = "130px", IsRequired = true, IsVisible = true, OrderNo = 1, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 2, MstId = 2, FieldName = "UserName", DisplayName = "用户名", FieldType = "string", ColumnWidth = "130px", IsRequired = true, IsVisible = true, OrderNo = 2, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 3, MstId = 2, FieldName = "NickName", DisplayName = "昵称", FieldType = "string", ColumnWidth = "120px", IsRequired = true, IsVisible = true, OrderNo = 3, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 4, MstId = 2, FieldName = "Email", DisplayName = "邮箱", FieldType = "string", ColumnWidth = "200px", IsRequired = false, IsVisible = true, OrderNo = 4, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 5, MstId = 2, FieldName = "Phone", DisplayName = "电话", FieldType = "string", ColumnWidth = "140px", IsRequired = false, IsVisible = true, OrderNo = 5, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 6, MstId = 2, FieldName = "Status", DisplayName = "状态", FieldType = "enum", ColumnWidth = "80px", IsRequired = false, IsVisible = true, OrderNo = 6, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
                new SysMenuConfig { Id = 7, MstId = 2, FieldName = "CreatedTime", DisplayName = "创建时间", FieldType = "datetime", ColumnWidth = "160px", IsRequired = false, IsVisible = true, OrderNo = 7, CreatedId = 1, TenantId = DefOrg, OrgId = 0 },
            });

            return configs;
        }

        #endregion

        #region 平台管理初始化数据

        /// <summary>
        /// 初始化平台角色
        /// </summary>
        public static List<PlatRole> InitPlatRole()
        {
            return new List<PlatRole>
            {
                new PlatRole { Id = 1, Name = "超级管理员", Code = "SuperAdmin", IsSys = true, IsSuperAdmin = true,
                    Description = "平台超级管理员，拥有全部权限", CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
                new PlatRole { Id = 2, Name = "审计员", Code = "Auditor", IsSys = true, IsSuperAdmin = false,
                    Description = "审计员，可查看操作日志和系统监控", CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
                new PlatRole { Id = 3, Name = "运营人员", Code = "Operator", IsSys = true, IsSuperAdmin = false,
                    Description = "运营人员，可管理租户审核和基本配置", CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
            };
        }

        /// <summary>
        /// 初始化平台菜单
        /// </summary>
        public static List<PlatMenu> InitPlatMenu()
        {
            var menus = new List<PlatMenu>();

            // 平台首页
            menus.Add(new PlatMenu { Id = 1001, MstId = 0, Code = "plat_home", Name = "首页", Type = SysMenuEnum.页签,
                Path = "/plat/home", Icon = "fa-solid fa-house", IsVisible = true, OrderNo = 0,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            // 租户管理
            menus.Add(new PlatMenu { Id = 1010, MstId = 0, Code = "plat_tenant", Name = "租户管理", Type = SysMenuEnum.菜单,
                Icon = "fa-solid fa-hotel", IsVisible = true, OrderNo = 1,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            menus.Add(new PlatMenu { Id = 1011, MstId = 1010, Code = "plat_tenant_list", Name = "租户列表", Type = SysMenuEnum.页签,
                Path = "/plat/tenant", IsVisible = true, OrderNo = 1,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1011, "plat_tenant", new[] { "查询", "审核", "禁用", "启用" }));

            menus.Add(new PlatMenu { Id = 1012, MstId = 1010, Code = "plat_tenant_audit", Name = "租户审核", Type = SysMenuEnum.页签,
                Path = "/plat/tenant-audit", IsVisible = true, OrderNo = 2,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            // 平台管理
            menus.Add(new PlatMenu { Id = 1020, MstId = 0, Code = "plat_sys", Name = "平台管理", Type = SysMenuEnum.菜单,
                Icon = "fa-solid fa-gear", IsVisible = true, OrderNo = 2,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });

            menus.Add(new PlatMenu { Id = 1021, MstId = 1020, Code = "plat_admin", Name = "管理员管理", Type = SysMenuEnum.页签,
                Path = "/plat/admin", IsVisible = true, OrderNo = 1,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1021, "plat_admin", new[] { "查询", "新增", "修改", "删除", "分配角色" }));

            menus.Add(new PlatMenu { Id = 1022, MstId = 1020, Code = "plat_role", Name = "平台角色", Type = SysMenuEnum.页签,
                Path = "/plat/role", IsVisible = true, OrderNo = 2,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1022, "plat_role", new[] { "查询", "新增", "修改", "删除" }));

            menus.Add(new PlatMenu { Id = 1023, MstId = 1020, Code = "plat_menu", Name = "平台菜单", Type = SysMenuEnum.页签,
                Path = "/plat/menu", IsVisible = true, OrderNo = 3,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1023, "plat_menu", new[] { "查询", "新增", "修改", "删除" }));

            menus.Add(new PlatMenu { Id = 1024, MstId = 1020, Code = "plat_config", Name = "平台配置", Type = SysMenuEnum.页签,
                Path = "/plat/config", IsVisible = true, OrderNo = 4,
                CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 });
            menus.AddRange(CreatePlatButtons(1024, "plat_config", new[] { "查询", "新增", "修改", "删除" }));

            return menus;
        }

        private static List<PlatMenu> CreatePlatButtons(decimal mstId, string codePrefix, string[] actions)
        {
            var buttons = new List<PlatMenu>();
            decimal id = mstId * 10 + 1;
            foreach (var action in actions)
            {
                var actionSuffix = action switch
                {
                    "查询" => "list", "新增" => "add", "修改" => "upd", "删除" => "del",
                    "审核" => "audit", "禁用" => "disable", "启用" => "enable",
                    "分配角色" => "assign_role",
                    _ => action
                };
                buttons.Add(new PlatMenu
                {
                    Id = id,
                    MstId = mstId,
                    Code = $"{codePrefix}:{actionSuffix}",
                    Name = action,
                    Type = SysMenuEnum.按钮,
                    PermissionCode = $"{codePrefix}:{actionSuffix}",
                    IsVisible = true,
                    OrderNo = id - mstId * 10,
                    CreatedId = 1, TenantId = "PLATFORM", OrgId = 0,
                });
                id++;
            }
            return buttons;
        }

        /// <summary>
        /// 初始化平台角色-菜单权限（超级管理员拥有全部菜单权限）
        /// </summary>
        public static List<PlatRolePermission> InitPlatRolePermission()
        {
            var permissions = new List<PlatRolePermission>();
            var allMenus = InitPlatMenu();
            decimal permId = 10001;
            foreach (var menu in allMenus)
            {
                permissions.Add(new PlatRolePermission
                {
                    Id = permId++,
                    MstId = 1, // 超级管理员角色
                    MenuId = menu.Id,
                    CreatedId = 1, TenantId = "PLATFORM", OrgId = 0,
                });
            }
            return permissions;
        }

        /// <summary>
        /// 初始化平台用户-角色关联（admin 关联超级管理员）
        /// </summary>
        public static List<PlatRoleUser> InitPlatRoleUser()
        {
            return new List<PlatRoleUser>
            {
                new PlatRoleUser { Id = 1, UserId = 1, RoleId = 1, CreatedId = 1, TenantId = "PLATFORM", OrgId = 0 },
            };
        }

        #endregion

        #region 演示账号（租户用户 + 平台管理员）

        /// <summary>
        /// 演示用租户用户账号（可通过家族入口 /api/auth/login 登录）
        /// </summary>
        public const string DemoTenantUserAccount = "tenantadmin";

        /// <summary>
        /// 演示用租户用户密码
        /// </summary>
        public const string DemoTenantUserPassword = "Tenant@2026";

        /// <summary>
        /// 演示用平台管理员账号（可通过平台入口 /api/platAuth/login 登录）
        /// </summary>
        public const string DemoPlatAdminAccount = "platadmin";

        /// <summary>
        /// 演示用平台管理员密码
        /// </summary>
        public const string DemoPlatAdminPassword = "Plat@2026";

        /// <summary>
        /// 补齐演示账号：一个可登录的租户用户（含家族授权、家族管理员角色）+ 一个平台管理员（含平台超管角色）。
        /// 幂等：账号已存在则只补关联关系，不覆盖已有密码。由 Security:InitDemoAccounts 控制。
        /// </summary>
        public static async Task InitDemoAccounts(ISqlSugarClient db)
        {
            var tenantCode = DBConfigHelper.DefaultCode;
            var tenant = await db.Queryable<SysTenant>()
                .Where(x => x.Code == tenantCode)
                .FirstAsync();

            if (tenant == null)
            {
                LogSaveHelper.LogSysData("跳过演示账号", $"未找到编码为 {tenantCode} 的租户，请先初始化基础数据（InitDB=true）");
                return;
            }

            // 1. 租户用户：属于默认家族，状态正常，角色取家族管理员（Id=1）
            var tenantUserId = await EnsureDemoUser(db, DemoTenantUserAccount, "租户管理员",
                DemoTenantUserPassword, tenant.Code ?? string.Empty, SysUserTypeEnum.TenantUser, orgId: 1);

            if (tenantUserId > 0)
            {
                // 家族授权：SysTenantUser.TenantDbId 存租户表主键
                var hasTenantGrant = await db.Queryable<SysTenantUser>()
                    .AnyAsync(x => x.UserId == tenantUserId && x.TenantDbId == tenant.Id);
                if (!hasTenantGrant)
                {
                    await db.Insertable(new SysTenantUser
                    {
                        Id = YitIdHelper.NextId(),
                        UserId = tenantUserId,
                        TenantDbId = tenant.Id,
                        TenantId = tenant.Code,
                        OrgId = 1,
                        CreatedId = tenantUserId,
                    }).ExecuteCommandAsync();
                }

                // 家族角色：管理员（种子数据 Id=1，IsSuperAdmin=true）
                var hasRole = await db.Queryable<SysRoleUser>()
                    .AnyAsync(x => x.UserId == tenantUserId && x.RoleId == 1);
                if (!hasRole)
                {
                    await db.Insertable(new SysRoleUser
                    {
                        Id = YitIdHelper.NextId(),
                        UserId = tenantUserId,
                        RoleId = 1,
                        TenantId = tenant.Code,
                        OrgId = 1,
                        CreatedId = tenantUserId,
                    }).ExecuteCommandAsync();
                }
            }

            // 2. 平台管理员：平台用户不归属任何家族（TenantId 为空），角色取平台超管（Id=1）
            var platUserId = await EnsureDemoUser(db, DemoPlatAdminAccount, "平台管理员",
                DemoPlatAdminPassword, string.Empty, SysUserTypeEnum.PlatformAdmin, orgId: 0);

            if (platUserId > 0)
            {
                var hasPlatRole = await db.Queryable<PlatRoleUser>()
                    .AnyAsync(x => x.UserId == platUserId && x.RoleId == 1);
                if (!hasPlatRole)
                {
                    await db.Insertable(new PlatRoleUser
                    {
                        Id = YitIdHelper.NextId(),
                        UserId = platUserId,
                        RoleId = 1,
                        TenantId = "PLATFORM",
                        OrgId = 0,
                        CreatedId = 1,
                    }).ExecuteCommandAsync();
                }
            }

            LogSaveHelper.LogSysData("演示账号已就绪",
                $"家族用户：{DemoTenantUserAccount} / {DemoTenantUserPassword}（家族编码 {tenant.Code}）{Environment.NewLine}" +
                $"平台管理员：{DemoPlatAdminAccount} / {DemoPlatAdminPassword}{Environment.NewLine}" +
                "仅用于测试阶段；生产环境请将 Security:InitDemoAccounts 置为 false，并删除或修改这两个账号。");
        }

        /// <summary>
        /// 按账号确保用户存在：存在则直接返回主键（不覆盖密码），不存在则创建并返回新主键。
        /// </summary>
        private static async Task<decimal> EnsureDemoUser(ISqlSugarClient db, string account, string userName,
            string password, string tenantId, SysUserTypeEnum userType, decimal orgId)
        {
            var exist = await db.Queryable<SysUser>()
                .Where(x => x.UserCode == account)
                .FirstAsync();

            if (exist != null)
            {
                return exist.Id;
            }

            var user = new SysUser
            {
                Id = YitIdHelper.NextId(),
                UserCode = account,
                UserName = userName,
                NickName = userName,
                Password = PasswordHelper.HashPassword(password),
                TenantId = tenantId,
                OrgId = orgId,
                Status = SysUserEnum.Normal,
                UserType = userType,
                CreatedId = 1,
            };

            await db.Insertable(user).ExecuteCommandAsync();

            return user.Id;
        }

        #endregion

    }
}

