using BaseCore.DBCore.Domain.Method;
using Furion.DatabaseAccessor;
using Furion.FriendlyException;
using Mapster;
using Microsoft.AspNetCore.Mvc.RazorPages;
using SqlSugar;
using System;
using System.Collections.Generic;
using System.Text;

namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 用户信息服务类，提供用户信息相关的业务逻辑处理方法
    /// </summary>
    public class SysUserService : BaseServiceT<SysUser, SysUserSaveDto, SysUserOutDto, SysUserSearchDto>, ISysUserService
    {
        /// <summary>
        /// 登录失败统一提示：不区分“账号不存在”与“密码错误”，避免账号枚举
        /// </summary>
        private const string LoginFailedMessage = "账号或密码错误";

        /// <summary>
        /// 用户行需要归属组织：数据范围=「本组织及下级」的角色按 SYS_USER.ORGID 决定可见范围
        /// </summary>
        /// <remarks>
        /// 基类默认把 OrgId 强制归零、修改时忽略该列（防止业务行被搬到别的组织）。
        /// 用户是“人属于哪个组织”，这一列必须允许由用户管理界面写入，所以这里覆写开关。
        /// </remarks>
        protected override bool PreserveOrgColumn => true;

        /// <summary>
        /// 新增用户前的业务处理：
        /// 1. 账号必填、初始密码必填（界面新增用户必须能登录，不能存明文更不能存空）；
        /// 2. 密码统一走 PBKDF2 加盐哈希（原实现只有注册接口哈希，界面新增/修改存的是明文）；
        /// 3. 唯一性校验只比较“本次真正填写”的字段（原实现把 null/空串也拿去比较，会误报“已存在”）；
        /// 4. 补齐默认值：状态、用户类型、组织、租户。
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(SysUserSaveDto data)
        {
            data.UserCode = data.UserCode?.Trim();
            if (string.IsNullOrWhiteSpace(data.UserCode))
            {
                return (false, "账号不能为空！");
            }

            var userCode = data.UserCode;
            var userName = string.IsNullOrWhiteSpace(data.UserName) ? null : data.UserName.Trim();
            var phone = string.IsNullOrWhiteSpace(data.Phone) ? null : data.Phone.Trim();
            var email = string.IsNullOrWhiteSpace(data.Email) ? null : data.Email.Trim();

            // WhereIF：字段为空就不参与比较，避免空串与库里空串相互命中
            var exists = await Db.Queryable<SysUser>()
                .NotDel()
                .Where(x => x.UserCode == userCode)
                .WhereIF(userName != null, x => x.UserName == userName)
                .WhereIF(phone != null, x => x.Phone == phone)
                .WhereIF(email != null, x => x.Email == email)
                .AnyAsync();

            if (exists)
            {
                return (false, "账号、用户名、邮箱或手机号已存在！");
            }

            // 默认值：界面只填账号/姓名也能创建出可登录的用户
            data.UserName ??= data.UserCode;
            data.NickName = string.IsNullOrWhiteSpace(data.NickName) ? data.UserName : data.NickName;
            if (data.Status == SysUserEnum.WaitAudit)
            {
                data.Status = SysUserEnum.Normal;
            }

            // 租户侧新增的用户一律归属当前租户：请求体里带来的 tenantId / userType 一律不认，
            // 否则租户管理员可以通过改请求体把用户建到别的租户下（越权）。
            // 平台身份（平台/超管）不受限制：平台管理员账号的 TenantId 由控制器强制成 PLATFORM。
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatformUser)
            {
                data.TenantId = HttpContextHelper.TenantId;
                data.UserType = SysUserTypeEnum.TenantUser;
            }
            else if (string.IsNullOrWhiteSpace(data.TenantId))
            {
                data.TenantId = HttpContextHelper.TenantId;
            }

            if (!isPlatformUser)
            {
                // 需求：租户的用户管理“一定要填所属组织，不能是空（0）”。
                // 顶层组织允许选：小租户只有一个根组织时，不让人挂上去就没法建用户了。
                if (data.OrgId <= 0)
                {
                    return (false, "请选择所属组织（不能为空）！");
                }

                var org = await Db.Queryable<SysOrg>()
                    .ForPlatform()
                    .NotDel()
                    .Where(x => x.Id == data.OrgId)
                    .Select(x => new { x.TenantId })
                    .FirstAsync();

                if (org is null || !string.Equals(org.TenantId, data.TenantId, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "所属组织不存在，或不属于当前租户！");
                }
            }
            else if (data.OrgId <= 0)
            {
                // 平台侧账号（平台管理员）没有业务组织概念，保持原来的“顶层组织”回落
                data.OrgId = DataScopeContext.ResolveTopOrgId(Db, data.TenantId);
            }

            // 默认密码：新增用户不填密码时取「系统配置 / 平台配置」里的默认密码（兜底 123456）。
            // 必须在确定租户之后解析，否则会读到别的租户的配置行。
            if (string.IsNullOrWhiteSpace(data.Password))
            {
                data.Password = RuntimeSettingHelper.ResolveDefaultPassword(Db, data.TenantId);
            }

            data.Password = PasswordHelper.HashPassword(data.Password);

            // 用户级数据范围只接受 0(跟随角色)/1/2/4，其它值一律按 0 处理，
            // 避免非法值混进范围解析（枚举里没有 3/5 之类的档位）
            if (data.DataScope != 1 && data.DataScope != 2 && data.DataScope != 4)
            {
                data.DataScope = 0;
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 新增用户后的业务处理：按 DTO 里的 RoleIds 建立用户-角色关联（表为空则跳过）
        /// </summary>
        protected override async Task<(bool, string)> AddCheckAfter(SysUserSaveDto data)
        {
            await SaveRoleLinksAsync(data, replace: true);
            await SaveTenantLinksAsync(data);
            // 新用户与其角色/组织被解析进数据范围缓存，改动后立刻失效
            DataScopeContext.InvalidateAll();
            return (true, string.Empty);
        }

        /// <summary>
        /// 修改用户前的业务处理：
        /// 1. 传了密码就重新哈希，没传（null/空）就地清空，交给“补丁语义”跳过该列，避免把密码写成空；
        /// 2. 改账号时做一次唯一性校验。
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(SysUserSaveDto data)
        {
            // 租户侧修改用户时同样不允许改归属：tenantId 置 null 走补丁语义（不写库），
            // userType 也一律清空，避免把租户用户升级成平台管理员。
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatformUser)
            {
                // 先把当前租户记下来：下面会把 data.TenantId 置 null 走补丁语义，之后就取不到了
                var tenantCode = HttpContextHelper.TenantId;
                data.TenantId = null;
                data.UserType = default;

                // 修改时同样不允许把用户留在“空组织”上（顶层组织允许）：
                // 补丁式更新没传 orgId 时用库里的现值校验，校验通过再把有效值写回。
                var effectiveOrgId = data.OrgId;
                if (effectiveOrgId <= 0)
                {
                    effectiveOrgId = await Db.Queryable<SysUser>()
                        .NotDel()
                        .Where(x => x.Id == data.Id)
                        .Select(x => x.OrgId)
                        .FirstAsync();
                }

                if (effectiveOrgId <= 0)
                {
                    return (false, "请选择所属组织（不能为空）！");
                }

                var org = await Db.Queryable<SysOrg>()
                    .ForPlatform()
                    .NotDel()
                    .Where(x => x.Id == effectiveOrgId)
                    .Select(x => new { x.TenantId })
                    .FirstAsync();

                if (org is null || !string.Equals(org.TenantId, tenantCode, StringComparison.OrdinalIgnoreCase))
                {
                    return (false, "所属组织不存在，或不属于当前租户！");
                }

                data.OrgId = effectiveOrgId;
            }

            if (!string.IsNullOrWhiteSpace(data.Password))
            {
                data.Password = PasswordHelper.HashPassword(data.Password);
            }
            else
            {
                data.Password = null;
            }

            if (!string.IsNullOrWhiteSpace(data.UserCode))
            {
                var userCode = data.UserCode.Trim();
                var duplicated = await Db.Queryable<SysUser>()
                    .NotDel()
                    .Where(x => x.Id != data.Id && x.UserCode == userCode)
                    .AnyAsync();

                if (duplicated)
                {
                    return (false, $"账号 {userCode} 已存在！");
                }
            }

            // 数据范围是 NOT NULL 的 int 列：补丁式更新（只传了别的字段）会把未传的 DataScope 变成 0，
            // 这里对“非法值”回填库里的原值；0/1/2/4 是合法输入（0 就是“跟随角色”，允许显式清空）。
            if (data.DataScope != 0 && data.DataScope != 1 && data.DataScope != 2 && data.DataScope != 4)
            {
                data.DataScope = await Db.Queryable<SysUser>()
                    .NotDel()
                    .Where(x => x.Id == data.Id)
                    .Select(x => x.DataScope)
                    .FirstAsync();
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 修改用户后的业务处理：DTO 带了 RoleIds 就整体替换用户-角色关联
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckAfterAsync(SysUserSaveDto data)
        {
            await SaveRoleLinksAsync(data, replace: true);
            await SaveTenantLinksAsync(data);
            // 组织/角色一改，「本组织及下级」的可见范围就变了，缓存必须失效
            DataScopeContext.InvalidateAll();
            return (true, string.Empty);
        }

        /// <summary>
        /// 删除用户前的业务处理：不允许删除当前登录人，也不允许删除内置超级管理员
        /// </summary>
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var currentUserId = HttpContextHelper.UserId;
            if (ids.Contains(currentUserId))
            {
                return (false, "不能删除当前登录的用户！");
            }

            var protectedCount = await Db.Queryable<SysUser>()
                .NotDel()
                .Where(x => ids.Contains(x.Id) && x.UserType == SysUserTypeEnum.SuperAdmin)
                .CountAsync();

            return protectedCount > 0 ? (false, "内置超级管理员不允许删除！") : (true, string.Empty);
        }

        /// <summary>
        /// 删除用户后的业务处理：连带清理该用户的角色关联，避免下次建同账号时继承旧角色
        /// </summary>
        protected override async Task<(bool, string)> DelCheckAfterAsync(List<decimal>? ids)
        {
            if (ids is { Count: > 0 })
            {
                await DbNow.Updateable<SysRoleUser>()
                    .SetColumns(x => x.IsDeleted == true)
                    .Where(x => ids.Contains(x.UserId))
                    .ExecuteCommandAsync();

                await DbNow.Updateable<PlatRoleUser>()
                    .SetColumns(x => x.IsDeleted == true)
                    .Where(x => ids.Contains(x.UserId))
                    .ExecuteCommandAsync();
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 保存用户与角色的关联：平台管理员写 SYS_PLAT_ROLE_USER，租户用户写 SYS_ROLE_USER
        /// </summary>
        private async Task SaveRoleLinksAsync(SysUserSaveDto data, bool replace)
        {
            if (data.RoleIds is null)
            {
                return;
            }

            var userId = data.Id;
            if (userId <= 0)
            {
                var created = await Db.Queryable<SysUser>()
                    .NotDel()
                    .Where(x => x.UserCode == data.UserCode)
                    .OrderBy(x => x.Id, OrderByType.Desc)
                    .FirstAsync();

                if (created is null)
                {
                    return;
                }

                userId = created.Id;
            }

            var roleIds = data.RoleIds.Where(x => x > 0).Distinct().ToList();

            if (data.UserType == SysUserTypeEnum.PlatformAdmin || data.UserType == SysUserTypeEnum.SuperAdmin)
            {
                if (replace)
                {
                    await DbNow.Updateable<PlatRoleUser>()
                        .SetColumns(x => x.IsDeleted == true)
                        .Where(x => x.UserId == userId && !x.IsDeleted)
                        .ExecuteCommandAsync();
                }

                if (roleIds.Count > 0)
                {
                    await DbNow.Insertable(roleIds.Select(roleId => new PlatRoleUser { Id = Yitter.IdGenerator.YitIdHelper.NextId(), UserId = userId, RoleId = roleId }).ToList())
                        .ExecuteCommandAsync();
                }
            }
            else
            {
                if (replace)
                {
                    await DbNow.Updateable<SysRoleUser>()
                        .SetColumns(x => x.IsDeleted == true)
                        .Where(x => x.UserId == userId && !x.IsDeleted)
                        .ExecuteCommandAsync();
                }

                if (roleIds.Count > 0)
                {
                    await DbNow.Insertable(roleIds.Select(roleId => new SysRoleUser { Id = Yitter.IdGenerator.YitIdHelper.NextId(), UserId = userId, RoleId = roleId }).ToList())
                        .ExecuteCommandAsync();
                }
            }
        }

        /// <summary>
        /// 维护用户与租户的授权关联（SYS_TENANT_USER）：
        /// 登录时 SysTenantUserService.CheckUserHasPermision 只认这张表（外加“超级管理员”兜底），
        /// 界面新增的租户用户如果不在这里落一行，登录会报“无权限访问租户”。
        /// 平台管理员（PLATFORM）不需要租户关联，直接跳过。
        /// </summary>
        private async Task SaveTenantLinksAsync(SysUserSaveDto data)
        {
            if (data.UserType == SysUserTypeEnum.PlatformAdmin || data.UserType == SysUserTypeEnum.SuperAdmin)
            {
                return;
            }

            var tenantCode = string.IsNullOrWhiteSpace(data.TenantId) ? HttpContextHelper.TenantId : data.TenantId;
            if (string.IsNullOrWhiteSpace(tenantCode))
            {
                return;
            }

            var tenantDbId = await Db.Queryable<SysTenant>()
                .Where(x => x.Code == tenantCode)
                .Select(x => x.Id)
                .FirstAsync();

            if (tenantDbId <= 0)
            {
                return;
            }

            var userId = data.Id;
            if (userId <= 0)
            {
                var created = await Db.Queryable<SysUser>()
                    .NotDel()
                    .Where(x => x.UserCode == data.UserCode)
                    .OrderBy(x => x.Id, OrderByType.Desc)
                    .FirstAsync();

                if (created is null)
                {
                    return;
                }

                userId = created.Id;
            }

            var exists = await Db.Queryable<SysTenantUser>()
                .Where(x => x.UserId == userId && x.TenantDbId == tenantDbId)
                .NotDel()
                .AnyAsync();

            if (exists)
            {
                return;
            }

            // Id 必须显式生成：直接 Insertable 绕过了基类 InitAdd 的雪花号赋值，Id 会全是 0，
            // 第二次写就报 “duplicate key value violates unique constraint sys_tenant_user_pkey”。
            await DbNow.Insertable(new SysTenantUser
            {
                Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                UserId = userId,
                TenantDbId = tenantDbId,
            }).ExecuteCommandAsync();
        }

        /// <summary>
        /// 修改密码（管理员为当前租户范围内的用户重置密码）
        /// </summary>
        /// <remarks>
        /// 只对管理员开放：平台身份（<c>IsPlatformUser</c>）或租户管理员（角色带 <c>IsSuperAdmin</c>）。
        /// 注意 JWT 里<b>没有</b>“是否超管”的 claim（<c>TokenEnum</c> 只有 <c>IsPlatformUser</c>），
        /// 超管身份只能按用户-角色关联现查——和 <c>SysMenuService.GetMyMenusAsync</c> 的做法一致。
        /// 校验点：①身份；②密码非空且至少 6 位；③目标用户必须在<b>当前租户范围</b>内
        /// （否则租户管理员能重置别的租户甚至平台账号的密码）；④非平台身份不得改平台/超管账号。
        /// 只更新 <c>Password / UpdatedId / UpdatedTime</c> 三列，避免把没加载的字段写成空。
        /// </remarks>
        public async Task<bool> ChangePasswordAsync(SysUserPasswordDto data)
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (!isPlatformUser && !await IsTenantAdminAsync())
            {
                throw Oops.Err(403, "只有平台管理员或租户管理员可以修改用户密码");
            }

            var password = data.Password?.Trim();
            if (string.IsNullOrWhiteSpace(password))
            {
                throw Oops.Err(400, "新密码不能为空");
            }

            if (password.Length < 6)
            {
                throw Oops.Err(400, "新密码至少 6 位");
            }

            var user = await ApplyTenantScope(DbNow.Queryable<SysUser>().NotDel(), true)
                .Where(x => x.Id == data.Id)
                .FirstAsync();

            if (user is null)
            {
                throw Oops.Err(404, "用户不存在，或不在当前租户范围内");
            }

            if (!isPlatformUser
                && (user.UserType == SysUserTypeEnum.PlatformAdmin || user.UserType == SysUserTypeEnum.SuperAdmin))
            {
                throw Oops.Err(403, "租户管理员不能修改平台账号的密码");
            }

            user.Password = PasswordHelper.HashPassword(password);
            user.UpdatedId = HttpContextHelper.UserId;
            user.UpdatedTime = DateTime.Now;

            var rows = await Db.Updateable(user)
                .UpdateColumns(x => new { x.Password, x.UpdatedId, x.UpdatedTime })
                .ExecuteCommandAsync();

            return rows > 0;
        }

        /// <summary>
        /// 当前登录用户是否是租户管理员（其角色里带 <c>IsSuperAdmin</c>）
        /// </summary>
        /// <remarks>
        /// 平台身份不走这里（平台角色在 <c>PlatRole</c> 里），调用方先判 <c>IsPlatformUser</c>。
        /// </remarks>
        private async Task<bool> IsTenantAdminAsync()
        {
            var userId = HttpContextHelper.UserId;
            if (userId <= 0)
            {
                return false;
            }

            var roleIds = await DbNow.Queryable<SysRoleUser>()
                .NotDel()
                .Where(x => x.UserId == userId)
                .Select(x => x.RoleId)
                .ToListAsync();

            if (roleIds.Count == 0)
            {
                return false;
            }

            return await DbNow.Queryable<SysRole>()
                .NotDel()
                .Where(x => roleIds.Contains(x.Id) && x.IsSuperAdmin)
                .AnyAsync();
        }

        /// <summary>
        /// 把用户主键翻译成“昵称(账号)”，供网格「详情」弹窗显示创建人/修改人
        /// </summary>
        /// <remarks>
        /// 走的是和列表相同的租户范围过滤：租户管理员看不到别的租户（含平台账号）的名字，
        /// 翻译不到的主键前端会原样显示主键值，不会泄露越界账号。
        /// </remarks>
        public async Task<Dictionary<decimal, string>> GetDisplayNamesAsync(IdsRequest request)
        {
            var result = new Dictionary<decimal, string>();
            var ids = (request?.Ids ?? new List<decimal>())
                .Where(x => x > 0)
                .Distinct()
                .Take(50)
                .ToList();

            if (ids.Count == 0)
            {
                return result;
            }

            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            var users = await ApplyTenantScope(DbNow.Queryable<SysUser>().NotDel(), true)
                .Where(x => ids.Contains(x.Id))
                .WhereIF(!isPlatformUser, x => x.UserType != SysUserTypeEnum.PlatformAdmin
                    && x.UserType != SysUserTypeEnum.SuperAdmin)
                .Select(x => new SysUser { Id = x.Id, UserCode = x.UserCode, NickName = x.NickName, UserName = x.UserName })
                .ToListAsync();

            foreach (var user in users)
            {
                var account = user.UserCode ?? user.UserName ?? user.Id.ToString();
                result[user.Id] = string.IsNullOrWhiteSpace(user.NickName)
                    ? account
                    : $"{user.NickName}({account})";
            }

            return result;
        }

        /// <summary>
        /// 获取用户信息列表（原始实现，保留兼容）
        /// </summary>
        /// <returns></returns>
        public async Task<List<SysUserOutDto>> GetSysUsers()
        {
            var SysUsers = await Db.Queryable<SysUser>()
                .AddUser()
                .ToListAsync();
            return SysUsers.Adapt<List<SysUserOutDto>>();
        }

        public override async Task<PagedRes<SysUserOutDto>> GetPageListAsync(SysUserSearchDto data, bool withTenant = true)
        {
            // 租户侧（withTenant = true）由服务层租户范围过滤，只能看到本租户的用户；
            // 平台侧（PlatUserController.List）同样传 withTenant = true，平台身份登录时
            // HttpContextHelper.TenantId == "PLATFORM"，过滤后只剩平台管理员账号。
            // 历史实现无条件 withTenant = false，导致两个方向都串号：
            // 租户接口能看到别的租户用户，平台管理员列表里混进租户用户。
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;

            var query = ApplyTenantScope(DbNow.Queryable<SysUser>().NotDel(), withTenant);

            // 第二道防线：无论租户上下文是否完整，非平台身份都不允许看到平台/超管账号。
            // 只靠 TenantId 过滤不够稳妥——一旦某条平台账号被写成某个租户的 TenantId（历史脏数据、
            // 或者将来某个新增入口漏了强制归属），它就会重新出现在租户管理员的列表里。
            if (!isPlatformUser)
            {
                query = query.Where(x => x.UserType != SysUserTypeEnum.PlatformAdmin
                    && x.UserType != SysUserTypeEnum.SuperAdmin);
            }

            var result = await query
                .Where(data)
                .Select(x => new SysUserOutDto { Id = x.Id }, true)
                .ToPageListAsync(data);

            // 与基类一致：列表直接带回创建人/修改人昵称（详情弹窗要显示人名而不是主键）
            await FillAuditNamesAsync(result.Datas);

            return result;
        }

        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<SysUserOutDto> GetUserInfo(LoginDto data)
        {
            var result = new SysUserOutDto();
            result = await Db.Queryable<SysUser>()
               .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
               .NotDel()
               .IsActived()
               .Select(x => new SysUserOutDto
               {
                   Id = x.Id.SelectAll(),
               })
               .FirstAsync();

            return result;
        }

        /// <summary>
        /// 检查用户是否存在和密码，存在则返回用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<(bool IsOk, string ErrMsg, SysUserOutDto? User)> CheckByLogin(LoginDto data)
        {
            // 用户
            var user = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
                .AddUser()
                .IsActived()
                .FirstAsync();

            if (user == null)
            {
                // 防账号枚举：账号不存在时也做一次等价的哈希计算，避免通过响应时间区分账号是否存在
                PasswordHelper.MockVerify(data.Password);

                return (false, LoginFailedMessage, null);
            }

            // 检查密码
            var isOk = PasswordHelper.VerifyPassword(data.Password, user.Password);
            if (!isOk)
            {
                // 与“账号不存在”返回同一提示，避免账号枚举
                return (false, LoginFailedMessage, null);
            }

            return (true, string.Empty, user.Adapt<SysUserOutDto>());
        }

        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> CheckByAccount(LoginDto data)
        {
            var result = true;
            result = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
                .NotDel()
                .IsActived()
                .AnyAsync();

            return result;
        }

        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<bool> CheckByPsw(LoginDto data)
        {
            var user = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account)
                    )
                .NotDel()
                .IsActived()
                .FirstAsync();

            // 原实现未判空，用户不存在时 user.Password 直接抛 NRE
            if (user == null)
            {
                PasswordHelper.MockVerify(data.Password);
                return false;
            }

            return PasswordHelper.VerifyPassword(data.Password, user.Password);
        }

        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<SysUserOutDto?> GetByAccount(LoginDto data)
        {
            // 密码是加盐哈希（salt:hash），每次加盐随机，无法在 SQL 里用等值比较，
            // 原实现 `x.Password == PasswordHelper.HashPassword(...)` 永远不成立且恒返回 null。
            // 正确做法：先按账号取回实体（带密码），再用 VerifyPassword 校验。
            var user = await Db.Queryable<SysUser>()
                .Where(x => (x.UserCode == data.Account || x.Email == data.Account || x.Phone == data.Account))
                .NotDel()
                .IsActived()
                .FirstAsync();

            if (user == null)
            {
                PasswordHelper.MockVerify(data.Password);
                return null;
            }

            return PasswordHelper.VerifyPassword(data.Password, user.Password)
                ? user.Adapt<SysUserOutDto>()
                : null;
        }

        /// <summary>
        /// 获取待审核的用户信息列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        public async Task<PagedRes<SysUserOutDto>> GetWaitAudits(SysUserSearchDto data)
        {
            data = data ?? new SysUserSearchDto();

            var result = await DbNow.Queryable<SysUser>()
                    .NotDel()
                    .WithTenant()
                    .Where(data)
                    .Select(x => new SysUserOutDto
                    {
                        Id = x.Id,
                    }, true)
                    .ToPageListAsync(data);

            return result;
        }

        /// <summary>
        /// 注册新用户
        /// </summary>
        public async Task<bool> RegisterAsync(RegisterDto data)
        {
            var exists = await Db.Queryable<SysUser>()
                .Where(x => x.UserCode == data.Account
                    || x.Phone == data.Account
                    || x.Email == data.Account)
                .NotDel()
                .IsActived()
                .AnyAsync();

            if (exists)
            {
                throw Oops.Oh($"账号 {data.Account} 已存在！");
            }

            // 获取用户编号


            var saveDto = new SysUserSaveDto
            {
                UserCode = data.Account,
                UserName = data.Account,
                NickName = data.Account,
                Password = PasswordHelper.HashPassword(data.Password),
                Status = SysUserEnum.WaitAudit,
                TenantId = data.TenantId,
                Phone = data.Account,
            };

            return await AddAsync(saveDto);
        }

    }

    public interface ISysUserService : IBaseServiceT<SysUser, SysUserSaveDto, SysUserOutDto, SysUserSearchDto>
    {
        /// <summary>
        /// 获取用户信息列表
        /// </summary>
        /// <returns></returns>
        Task<List<SysUserOutDto>> GetSysUsers();
        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<SysUserOutDto> GetUserInfo(LoginDto data);
        /// <summary>
        /// 检查用户是否存在和密码，存在则返回用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<(bool IsOk, string ErrMsg, SysUserOutDto? User)> CheckByLogin(LoginDto data);
        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<bool> CheckByAccount(LoginDto data);
        /// <summary>
        /// 检查用户是否存在，存在则返回用户信息详情，不存在则返回null
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<bool> CheckByPsw(LoginDto data);
        /// <summary>
        /// 获取用户信息详情
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<SysUserOutDto?> GetByAccount(LoginDto data);
        /// <summary>
        /// 获取待审核的用户信息列表
        /// </summary>
        /// <param name="data"></param>
        /// <returns></returns>
        Task<PagedRes<SysUserOutDto>> GetWaitAudits(SysUserSearchDto data);

        /// <summary>
        /// 注册新用户
        /// </summary>
        Task<bool> RegisterAsync(RegisterDto data);

        /// <summary>
        /// 修改密码（仅平台管理员 / 租户管理员可用）
        /// </summary>
        Task<bool> ChangePasswordAsync(SysUserPasswordDto data);

        /// <summary>
        /// 用户主键 → “昵称(账号)”，供网格「详情」弹窗显示创建人/修改人
        /// </summary>
        Task<Dictionary<decimal, string>> GetDisplayNamesAsync(IdsRequest request);

    }
}
