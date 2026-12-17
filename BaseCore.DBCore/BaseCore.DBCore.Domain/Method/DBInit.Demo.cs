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
        public const string DemoTenantUserPassword = "123456";

        /// <summary>
        /// 演示用平台管理员账号（可通过平台入口 /api/platAuth/login 登录）
        /// </summary>
        public const string DemoPlatAdminAccount = "platadmin";

        /// <summary>
        /// 演示用平台管理员密码
        /// </summary>
        public const string DemoPlatAdminPassword = "123456";

        /// <summary>
        /// 默认租户管理员账号的后缀：账号名 = 家族编码 + 后缀（默认租户编码 DEFAULT → 账号 <c>DEFAULTAdmin</c>）。
        /// 与 <see cref="DemoTenantUserAccount"/> 是同一家族的另一个超管账号，密码同为 <see cref="DemoTenantUserPassword"/>。
        /// </summary>
        public const string DemoDefaultAdminAccountSuffix = "Admin";

        /// <summary>
        /// 补齐演示账号：默认租户两个超管（<c>tenantadmin</c> / <c>DEFAULTAdmin</c>）+ 一个平台管理员（含平台超管角色）。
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

            // 1. 租户用户：属于默认租户，状态正常，角色取家族管理员（Id=1）
            await EnsureDemoTenantAdmin(db, tenant, DemoTenantUserAccount, "租户管理员", DemoTenantUserPassword);

            // 1.1 默认租户专属管理员：账号名 = 家族编码 + Admin（DEFAULT → DEFAULTAdmin），密码同租户管理员。
            // 为什么要第二个：tenantadmin 这个名字看不出属于哪个家族，多家族/多应用同机部署时容易登错家族；
            // DEFAULTAdmin 一眼对应家族编码，和「统一账号后缀」的运维习惯一致。
            var defaultAdminAccount = $"{tenant.Code}{DemoDefaultAdminAccountSuffix}";
            await EnsureDemoTenantAdmin(db, tenant, defaultAdminAccount, "默认租户管理员", DemoTenantUserPassword);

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
                $"家族管理员：{tenant.Code}{DemoDefaultAdminAccountSuffix} / {DemoTenantUserPassword}（家族编码 {tenant.Code}）{Environment.NewLine}" +
                $"平台管理员：{DemoPlatAdminAccount} / {DemoPlatAdminPassword}{Environment.NewLine}" +
                "仅用于测试阶段；生产环境请将 Security:InitDemoAccounts 置为 false，并删除或修改这些账号。");
        }

        /// <summary>
        /// 确保「某个家族的演示超管」存在：用户 + 家族授权（<c>SysTenantUser</c>）+ 家族管理员角色（<c>SysRoleUser.RoleId=1</c>）。
        /// 账号已存在时同样补齐授权与角色，但不覆盖密码。
        /// </summary>
        private static async Task EnsureDemoTenantAdmin(ISqlSugarClient db, SysTenant tenant, string account,
            string userName, string password)
        {
            // 1. 用户
            var userId = await EnsureDemoUser(db, account, userName, password, tenant.Code ?? string.Empty,
                SysUserTypeEnum.TenantUser, orgId: 1);

            if (userId <= 0)
            {
                return;
            }

            // 2. 家族授权：SysTenantUser.TenantDbId 存租户表主键
            var hasTenantGrant = await db.Queryable<SysTenantUser>()
                .AnyAsync(x => x.UserId == userId && x.TenantDbId == tenant.Id);
            if (!hasTenantGrant)
            {
                await db.Insertable(new SysTenantUser
                {
                    Id = YitIdHelper.NextId(),
                    UserId = userId,
                    TenantDbId = tenant.Id,
                    TenantId = tenant.Code,
                    OrgId = 1,
                    CreatedId = userId,
                }).ExecuteCommandAsync();
            }

            // 3. 家族角色：管理员（种子数据 Id=1，IsSuperAdmin=true）
            var hasRole = await db.Queryable<SysRoleUser>()
                .AnyAsync(x => x.UserId == userId && x.RoleId == 1);
            if (!hasRole)
            {
                await db.Insertable(new SysRoleUser
                {
                    Id = YitIdHelper.NextId(),
                    UserId = userId,
                    RoleId = 1,
                    TenantId = tenant.Code,
                    OrgId = 1,
                    CreatedId = userId,
                }).ExecuteCommandAsync();
            }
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