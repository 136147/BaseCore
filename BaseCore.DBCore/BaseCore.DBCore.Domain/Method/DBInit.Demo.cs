using BaseCore.DBCore.Domain;
using BaseCore.DBCore.Domain.Method;
using BaseCore.DBCore.Model.Base;
using BaseCore.DBCore.Model;
using Furion;
using Furion.DatabaseAccessor;
using LogHelper;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;
using Yitter.IdGenerator;

namespace BaseCore.DBCore.Method
{
    /// <summary>
    /// DBInit 的分部实现：演示账号（Security:InitDemoAccounts）。
    /// </summary>
    public static partial class DBInit
    {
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