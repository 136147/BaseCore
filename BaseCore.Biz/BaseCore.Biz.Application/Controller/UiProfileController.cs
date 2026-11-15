using BaseCore.DBCore.Model;
using BaseCore.DBCore.Method;
using BaseCore.DBCore.Domain.Method;
using BaseCore.Files.Domain;
using BaseCore.Files.Model;
using Furion.FriendlyException;
using LogHelper;
using SqlSugar;
using System;
using System.Linq;
using System.Threading.Tasks;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 当前登录用户的个人信息（自助读取 / 保存 / 改密码）
    /// </summary>
    /// <remarks>
    /// 后台所有账号都能改自己的资料，所以这一整类登记为免权限码（JwtHandler 的 SelfServiceControllers），
    /// 服务内部只用令牌里的用户 ID 定位行——请求体里没有“改谁”的字段，天然不可能改到别人。
    /// 动作名取 Load/Save/ChangePassword：都落不到 Get/List/Add/Upd/Del 前缀，不会误挂到用户管理的权限码上。
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "个人信息", Description = "当前登录用户的资料与密码")]
    public class UiProfileController(ISqlSugarClient Db, IFileService FileService) : IDynamicApiController
    {
        /// <summary>
        /// 读取当前登录用户的个人信息
        /// </summary>
        [HttpPost]
        public async Task<UiMyProfileOut> Load()
        {
            var user = await CurrentUserAsync();

            return new UiMyProfileOut
            {
                UserId = user.Id,
                Account = user.UserCode,
                UserName = user.UserName,
                NickName = user.NickName,
                Email = user.Email,
                Phone = user.Phone,
                AvatarUrl = user.AvatarUrl,
                TenantId = HttpContextHelper.IsPlatformUser ? "PLATFORM" : user.TenantId,
                TenantName = await TenantNameAsync(user.TenantId),
                IsPlatformUser = HttpContextHelper.IsPlatformUser,
                UserTypeText = UserTypeText(user.UserType)
            };
        }

        /// <summary>
        /// 保存当前登录用户可自助修改的资料（昵称 / 邮箱 / 手机号 / 头像）
        /// </summary>
        /// <remarks>
        /// 账号、用户名、状态、角色、数据范围都不在这里改——那些属于「用户管理」，
        /// 走 SysUser/Upd（要 sys_user:upd 权限码），自助接口放开它们等于越权。
        /// </remarks>
        [HttpPost]
        public async Task<bool> Save(UiMyProfileSave data)
        {
            if (data is null)
            {
                throw Oops.Err(400, "请求内容不能为空");
            }

            var user = await CurrentUserAsync();

            var nickName = (data.NickName ?? string.Empty).Trim();
            var email = (data.Email ?? string.Empty).Trim();
            var phone = (data.Phone ?? string.Empty).Trim();
            var avatarUrl = (data.AvatarUrl ?? string.Empty).Trim();

            if (nickName.Length > 20)
            {
                throw Oops.Err(400, "昵称最多 20 个字符");
            }

            if (email.Length > 50)
            {
                throw Oops.Err(400, "邮箱最多 50 个字符");
            }

            // 邮箱是消息中心邮件渠道的收件地址，格式不对会让发送在消费端失败，这里先挡掉
            if (email.Length > 0
                && (email.IndexOf('@') <= 0 || email.EndsWith("@", StringComparison.Ordinal) || email.Contains(' ')))
            {
                throw Oops.Err(400, "邮箱格式不正确");
            }

            if (phone.Length > 20)
            {
                throw Oops.Err(400, "手机号最多 20 个字符");
            }

            if (avatarUrl.Length > 200)
            {
                throw Oops.Err(400, "头像地址最多 200 个字符");
            }

            var now = DateTime.Now;
            await Db.Updateable<SysUser>()
                .SetColumns(x => new SysUser
                {
                    NickName = nickName.Length == 0 ? null : nickName,
                    Email = email.Length == 0 ? null : email,
                    Phone = phone.Length == 0 ? null : phone,
                    AvatarUrl = avatarUrl.Length == 0 ? null : avatarUrl,
                    UpdatedTime = now,
                    UpdatedId = user.Id
                })
                .Where(x => x.Id == user.Id)
                .ExecuteCommandAsync();

            // 头像地址被手改（文本框）或清空时，把「头像上传」留下、现在已没人引用的文件删掉，
            // 否则换一次地址就多一份孤儿文件；外部 http(s) 地址不碰。
            await DeleteReplacedAvatarAsync(user.Id, user.AvatarUrl, avatarUrl.Length == 0 ? null : avatarUrl);

            return true;
        }

        /// <summary>
        /// 删除该用户以前的头像文件（保留当前地址指向的那一份）
        /// </summary>
        private async Task DeleteReplacedAvatarAsync(decimal userId, string? oldUrl, string? newUrl)
        {
            if (string.IsNullOrWhiteSpace(oldUrl) || string.Equals(oldUrl, newUrl, StringComparison.Ordinal))
            {
                return;
            }

            var bizId = userId.ToString();

            try
            {
                var files = await Db.Queryable<SysFile>()
                    .ForPlatform()
                    .Where(x => x.BizType == "avatar" && x.BizId == bizId)
                    .ToListAsync();

                foreach (var file in files)
                {
                    if (!string.IsNullOrWhiteSpace(newUrl) && string.Equals(file.Url, newUrl, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    try
                    {
                        await FileService.DelByIdAsync(file.Id);
                    }
                    catch (Exception ex)
                    {
                        LogSaveHelper.LogSaveError(ex, $"[降级] 删除旧头像文件失败：userId={userId} fileId={file.Id}");
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"[降级] 查询旧头像文件失败：userId={userId}");
            }
        }

        /// <summary>
        /// 自助修改密码（必须提供正确的原密码）
        /// </summary>
        /// <remarks>
        /// 管理端给别人改密码走 SysUser/ChangePassword（要 sys_user:upd）；这条只改自己的，
        /// 所以校验原密码而不是校验权限码。
        /// </remarks>
        [HttpPost]
        public async Task<bool> ChangePassword(UiMyPasswordDto data)
        {
            if (data is null)
            {
                throw Oops.Err(400, "请求内容不能为空");
            }

            var user = await CurrentUserAsync();

            var oldPassword = data.OldPassword ?? string.Empty;
            var newPassword = (data.NewPassword ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(oldPassword))
            {
                throw Oops.Err(400, "原密码不能为空");
            }

            if (!PasswordHelper.VerifyPassword(oldPassword, user.Password))
            {
                throw Oops.Err(400, "原密码不正确");
            }

            if (string.IsNullOrWhiteSpace(newPassword))
            {
                throw Oops.Err(400, "新密码不能为空");
            }

            if (newPassword.Length < 6 || newPassword.Length > 32)
            {
                throw Oops.Err(400, "新密码长度需在 6-32 位之间");
            }

            if (string.Equals(oldPassword, newPassword, StringComparison.Ordinal))
            {
                throw Oops.Err(400, "新密码不能与原密码相同");
            }

            await Db.Updateable<SysUser>()
                .SetColumns(x => new SysUser
                {
                    Password = PasswordHelper.HashPassword(newPassword),
                    UpdatedTime = DateTime.Now,
                    UpdatedId = user.Id
                })
                .Where(x => x.Id == user.Id)
                .ExecuteCommandAsync();

            return true;
        }

        /// <summary>
        /// 取当前令牌对应的用户行（平台账号的 TenantId 是空串，所以不能套全局租户过滤器）
        /// </summary>
        private async Task<SysUser> CurrentUserAsync()
        {
            var userId = HttpContextHelper.UserId;
            if (userId <= 0)
            {
                throw Oops.Err(401, "登录状态已失效，请重新登录");
            }

            // 平台账号的 TenantId 是空串，全局租户过滤器会把它当成「别的租户」；
            // 这里只摘租户过滤器（软删过滤器保留），并显式排除已软删行。
            var user = await Db.Queryable<SysUser>()
                .ForPlatform()
                .Where(x => x.Id == userId && !x.IsDeleted)
                .FirstAsync();

            return user ?? throw Oops.Err(404, "账号不存在或已被删除");
        }

        /// <summary>
        /// 租户名称（平台账号显示「平台」）
        /// </summary>
        private async Task<string?> TenantNameAsync(string? tenantId)
        {
            if (string.IsNullOrWhiteSpace(tenantId))
            {
                return "平台";
            }

            if (string.Equals(tenantId, "PLATFORM", StringComparison.OrdinalIgnoreCase))
            {
                return "平台";
            }

            var name = await Db.Queryable<SysTenant>()
                .ForPlatform()
                .Where(x => x.Code == tenantId && !x.IsDeleted)
                .Select(x => x.Name)
                .FirstAsync();

            return string.IsNullOrWhiteSpace(name) ? tenantId : name;
        }

        private static string UserTypeText(SysUserTypeEnum userType) => userType switch
        {
            SysUserTypeEnum.PlatformAdmin => "平台管理员",
            SysUserTypeEnum.SuperAdmin => "超级管理员",
            _ => "租户用户"
        };
    }
}
