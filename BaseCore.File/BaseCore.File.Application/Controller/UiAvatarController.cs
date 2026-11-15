using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;
using BaseCore.Files.Domain;
using BaseCore.Files.Model;
using BaseCore.Files.ViewModel;
using Furion.DynamicApiController;
using Furion.FriendlyException;
using LogHelper;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using SqlSugar;
using System.ComponentModel.DataAnnotations;

namespace BaseCore.Files.Application
{
    /// <summary>
    /// 个人头像上传 / 重置（自助）
    /// </summary>
    /// <remarks>
    /// <para>
    /// 头像属于「我的资料」的一部分：每个登录账号都要能传自己的头像，而管理端的
    /// <c>File.Upload</c> 要求 <c>file:upload</c> 权限（普通账号没有）。
    /// </para>
    /// <para>
    /// 所以这里单独开一个自服务接口：请求里没有「改谁」，只按令牌里的用户 ID 定位当前用户，
    /// 文件以 <c>BizType=avatar</c> 落 <c>SYS_FILE</c>，随后把地址写回 <c>SYS_USER.AVATARURL</c>。
    /// 该控制器已在 <c>JwtHandler.SelfServiceControllers</c> 登记为免权限码。
    /// </para>
    /// </remarks>
    [ApiDescriptionSettings("文件服务", Tag = "个人头像", Description = "当前登录用户上传头像")]
    public class UiAvatarController(IFileService FileService, ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>
        /// 允许的头像扩展名
        /// </summary>
        private static readonly string[] AllowedExtensions = [".png", ".jpg", ".jpeg", ".gif", ".webp", ".bmp"];

        /// <summary>
        /// 头像大小上限（2MB）
        /// </summary>
        private const long MaxBytes = 2L * 1024 * 1024;

        /// <summary>
        /// 上传头像并立即写回当前用户
        /// </summary>
        /// <param name="file">头像文件（图片）</param>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>头像访问地址</returns>
        [HttpPost]
        [Consumes("multipart/form-data")]
        public async Task<string> Upload([Required] IFormFile file, CancellationToken cancellationToken = default)
        {
            if (file is null || file.Length <= 0)
            {
                throw Oops.Err(400, "请选择要上传的头像图片");
            }

            if (file.Length > MaxBytes)
            {
                throw Oops.Err(400, "头像不能超过 2MB");
            }

            var extension = Path.GetExtension(file.FileName)?.ToLowerInvariant();
            if (string.IsNullOrWhiteSpace(extension) || !AllowedExtensions.Contains(extension))
            {
                throw Oops.Err(400, "头像只支持 png / jpg / gif / webp / bmp");
            }

            var userId = HttpContextHelper.UserId;
            if (userId <= 0)
            {
                throw Oops.Err(401, "登录状态已失效，请重新登录");
            }

            await using var stream = file.OpenReadStream();

            // 头像强制走本地磁盘存储：SYS_USER.AVATARURL 只有 200 字符，而 MinIO/云存储给的是
            // 预签名地址（演示环境实测 ~350 字符，且 UrlExpireSeconds 一到就失效），存进去既塞不下、
            // 也会让顶栏头像过一小时变成裂图。本地存储的地址是 /api/file/stream?fileKey=…，短且稳定。
            var uploaded = await FileService.UploadAsync(
                stream, file.FileName, file.ContentType, "avatar", userId.ToString(), true,
                FileStorageProviderEnum.Local, cancellationToken);
            var url = uploaded?.Url;

            if (string.IsNullOrWhiteSpace(url))
            {
                throw Oops.Err(500, "头像上传失败，请稍后重试");
            }

            // SYS_USER.AVATARURL 只有 200 字符：本地存储的稳定地址约 60 字符，
            // 云存储的预签名地址可能超长，超了就明确拒绝，不能截断成一个坏地址。
            if (url.Length > 200)
            {
                throw Oops.Err(400, "头像地址超过 200 字符，请改用本地存储后再上传");
            }

            await Db.Updateable<SysUser>()
                .SetColumns(x => new SysUser { AvatarUrl = url, UpdatedTime = DateTime.Now, UpdatedId = userId })
                .Where(x => x.Id == userId)
                .ExecuteCommandAsync();

            // 换头像是「替换」语义：新文件写库成功后，把这个人以前上传过的头像文件删掉，
            // 否则每换一次就在 SYS_FILE 与磁盘上多留一份再也访问不到的文件。
            await DeleteAvatarFilesAsync(userId, url, uploaded!.Id);

            return url;
        }

        /// <summary>
        /// 把当前用户的头像重置为系统默认（清空 <c>SYS_USER.AVATARURL</c>）
        /// </summary>
        /// <remarks>
        /// 界面上的「默认头像」不是一个真实文件地址，而是「这一列为空」时的兜底图
        /// （<c>/_content/BaseCore.Admin/img/avatar-default.svg</c>，顶栏与个人信息页共用同一张）。
        /// 所以重置只需把自己那一行清空，别写死默认图的地址——哪天换图，存量数据会指向旧文件。
        /// </remarks>
        /// <param name="cancellationToken">取消令牌</param>
        /// <returns>是否重置成功</returns>
        [HttpPost]
        public async Task<bool> Reset(CancellationToken cancellationToken = default)
        {
            var userId = HttpContextHelper.UserId;
            if (userId <= 0)
            {
                throw Oops.Err(401, "登录状态已失效，请重新登录");
            }

            // 用列级赋值（x => x.AvatarUrl == null）而不是 new SysUser{ AvatarUrl = null }：
            // 后者把 null 当成「这次没填」，SQL 里根本不带这一列，重置看起来成功但值没变。
            var rows = await Db.Updateable<SysUser>()
                .SetColumns(x => x.AvatarUrl == null)
                .SetColumns(x => x.UpdatedTime == DateTime.Now)
                .SetColumns(x => x.UpdatedId == userId)
                .Where(x => x.Id == userId)
                .ExecuteCommandAsync(cancellationToken);

            if (rows > 0)
            {
                // 清空头像后这些文件没人再引用，一并删掉（先改库再删文件：库失败时至少头像还看得见）
                await DeleteAvatarFilesAsync(userId, null, null);
            }

            return rows > 0;
        }

        /// <summary>
        /// 删除该用户以前上传的头像文件，保留本次新上传的那一份
        /// </summary>
        /// <param name="userId">用户 ID（= SYS_FILE.BizId）</param>
        /// <param name="keepUrl">本次新头像地址（null 表示全部删除）</param>
        /// <param name="keepId">本次新头像的 SYS_FILE.Id</param>
        private async Task DeleteAvatarFilesAsync(decimal userId, string? keepUrl, decimal? keepId)
        {
            var bizId = userId.ToString();

            try
            {
                var files = await Db.Queryable<SysFile>()
                    .ForPlatform()
                    .Where(x => x.BizType == "avatar" && x.BizId == bizId)
                    .ToListAsync();

                foreach (var file in files)
                {
                    if (keepId.HasValue && file.Id == keepId.Value)
                    {
                        continue;
                    }

                    if (!string.IsNullOrWhiteSpace(keepUrl) && string.Equals(file.Url, keepUrl, StringComparison.Ordinal))
                    {
                        continue;
                    }

                    try
                    {
                        await FileService.DelByIdAsync(file.Id);
                    }
                    catch (Exception ex)
                    {
                        // 单个文件清理失败不影响其余文件（最多留一个孤儿文件）
                        LogSaveHelper.LogSaveError(ex, $"[降级] 删除旧头像文件失败：userId={userId} fileId={file.Id}");
                    }
                }
            }
            catch (Exception ex)
            {
                LogSaveHelper.LogSaveError(ex, $"[降级] 查询旧头像文件失败：userId={userId}");
            }
        }
    }
}
