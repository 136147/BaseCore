using Furion.FriendlyException;
using SqlSugar;
using System;
using System.Threading.Tasks;
using BaseCore.DBCore.Model;
using BaseCore.DBCore.ViewModel;

namespace BaseCore.Biz.Application.Controller
{
    /// <summary>
    /// 后台界面表格偏好（列顺序 / 列显隐 / 列宽 / 默认排序）
    /// </summary>
    /// <remarks>
    /// 动作名写成 Pref / SavePref（不落 Get/List/Add/Upd/Del 前缀），
    /// 因此只要求登录、不额外要求权限码 —— 列宽这类个人偏好不该再要一个菜单按钮权限。
    /// <para>三层设置：个人偏好（SYS_USER_GRID_PREF）→ 管理员默认（SYS_GRID_DEFAULT）→ 页面声明。</para>
    /// <para>「设为默认」「恢复出厂」只对管理员开放，在方法内部校验，不加权限码（否则每个页面都得配一条按钮权限）。</para>
    /// </remarks>
    [ApiDescriptionSettings("系统服务", Tag = "界面表格偏好", Description = "后台界面表格列配置与排序偏好")]
    public class UiGridController(ISqlSugarClient Db) : IDynamicApiController
    {
        /// <summary>当前租户编码（平台身份为空时落到 PLATFORM，与 SavePref 保持一致）</summary>
        private string CurrentTenantId
            => string.IsNullOrWhiteSpace(HttpContextHelper.TenantId) ? "PLATFORM" : HttpContextHelper.TenantId;

        /// <summary>
        /// 读取当前登录用户在该页面的表格偏好；没设过时回落到管理员设置的页面默认
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<UiGridPrefData> Pref(UiGridPrefRequest request)
        {
            var result = new UiGridPrefData { PageKey = request?.PageKey ?? string.Empty };
            var userId = HttpContextHelper.UserId;
            if (userId <= 0 || string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return result;
            }

            var pageKey = request!.PageKey.Trim();
            var pref = await FindUserPrefAsync(userId, pageKey);
            var pageDefault = await FindDefaultAsync(pageKey);

            // 是否「已有管理员默认」与本次命中哪一层无关：界面据此提示「恢复默认」会套用哪套列
            result.HasDefault = pageDefault is not null;

            if (pref is not null)
            {
                result.Found = true;
                Fill(result, pref.ColumnsJson, pref.SortField, pref.SortDesc, pref.PageSize, pref.ShowFilterRow);
                return result;
            }

            if (pageDefault is not null)
            {
                result.Found = true;
                result.IsDefault = true;
                Fill(result, pageDefault.ColumnsJson, pageDefault.SortField, pageDefault.SortDesc, null, pageDefault.ShowFilterRow);
            }

            return result;
        }

        /// <summary>
        /// 保存当前登录用户在该页面的表格偏好（按 用户 + 页面 唯一，存在则覆盖）
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SavePref(UiGridPrefSave request)
        {
            var userId = HttpContextHelper.UserId;
            if (userId <= 0 || string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return false;
            }

            var pageKey = request!.PageKey.Trim();
            var now = DateTime.Now;
            var tenantId = CurrentTenantId;

            var existing = await FindUserPrefAsync(userId, pageKey);

            if (existing is null)
            {
                // 直接 Insertable 不经过 BaseServiceT.InitAdd，雪花号必须自己赋
                var entity = new SysUserGridPref
                {
                    Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                    UserId = userId,
                    PageKey = pageKey,
                    ColumnsJson = request.ColumnsJson,
                    SortField = request.SortField,
                    SortDesc = request.SortDesc,
                    PageSize = request.PageSize > 0 ? request.PageSize : null,
                    ShowFilterRow = request.ShowFilterRow,

                    TenantId = tenantId,
                    CreatedId = userId,
                    CreatedTime = now,
                    IsEnabled = true
                };

                return await Db.Insertable(entity).ExecuteCommandAsync() > 0;
            }

            existing.ColumnsJson = request.ColumnsJson;
            existing.SortField = request.SortField;
            existing.SortDesc = request.SortDesc;
            existing.PageSize = request.PageSize > 0 ? request.PageSize : null;
            existing.ShowFilterRow = request.ShowFilterRow;

            existing.UpdatedId = userId;
            existing.UpdatedTime = now;

            return await Db.Updateable(existing).ExecuteCommandAsync() > 0;
        }

        /// <summary>
        /// 把当前列设置保存为该页面的「默认」（管理员）：没设过个人偏好的用户、以及点「恢复默认」的用户都套用它
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> SaveDefault(UiGridPrefSave request)
        {
            await EnsureGridAdminAsync();

            if (string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return false;
            }

            var pageKey = request!.PageKey.Trim();
            var userId = HttpContextHelper.UserId;
            var now = DateTime.Now;
            var tenantId = CurrentTenantId;

            var existing = await FindDefaultAsync(pageKey);
            if (existing is null)
            {
                var entity = new SysGridDefault
                {
                    Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                    PageKey = pageKey,
                    ColumnsJson = request.ColumnsJson,
                    SortField = request.SortField,
                    SortDesc = request.SortDesc,
                    ShowFilterRow = request.ShowFilterRow,

                    TenantId = tenantId,
                    CreatedId = userId,
                    CreatedTime = now,
                    IsEnabled = true
                };

                return await Db.Insertable(entity).ExecuteCommandAsync() > 0;
            }

            existing.ColumnsJson = request.ColumnsJson;
            existing.SortField = request.SortField;
            existing.SortDesc = request.SortDesc;
            existing.ShowFilterRow = request.ShowFilterRow;
            existing.UpdatedId = userId;
            existing.UpdatedTime = now;

            return await Db.Updateable(existing).ExecuteCommandAsync() > 0;
        }

        /// <summary>
        /// 一键下发（管理员）：把当前列设置写成本租户该页面的默认，并覆盖本租户所有已有用户在该页面的个人偏好
        /// </summary>
        /// <param name="request"></param>
        /// <returns>被覆盖的个人偏好行数</returns>
        [HttpPost]
        public async Task<int> PushAll(UiGridPrefSave request)
        {
            await EnsureGridAdminAsync();

            if (string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return 0;
            }

            var pageKey = request!.PageKey.Trim();
            var userId = HttpContextHelper.UserId;
            var now = DateTime.Now;
            var tenantId = CurrentTenantId;

            // 先落「默认」：之后新建/恢复默认的用户也按这套打开
            var existing = await FindDefaultAsync(pageKey);
            if (existing is null)
            {
                var entity = new SysGridDefault
                {
                    Id = Yitter.IdGenerator.YitIdHelper.NextId(),
                    PageKey = pageKey,
                    ColumnsJson = request.ColumnsJson,
                    SortField = request.SortField,
                    SortDesc = request.SortDesc,
                    ShowFilterRow = request.ShowFilterRow,

                    TenantId = tenantId,
                    CreatedId = userId,
                    CreatedTime = now,
                    IsEnabled = true
                };

                await Db.Insertable(entity).ExecuteCommandAsync();
            }
            else
            {
                existing.ColumnsJson = request.ColumnsJson;
                existing.SortField = request.SortField;
                existing.SortDesc = request.SortDesc;
                existing.ShowFilterRow = request.ShowFilterRow;
                existing.UpdatedId = userId;
                existing.UpdatedTime = now;

                await Db.Updateable(existing).ExecuteCommandAsync();
            }

            // 再覆盖本租户所有用户：这是「一键下发」与「设为默认」的区别——主动覆盖，不是只给没设过的人用。
            // 列宽/页码这类用户自己的字段也一起被覆盖，符合用户要求（主动给所有用户覆盖它的）。
            var rows = await Db.Updateable<SysUserGridPref>()
                .SetColumns(x => new SysUserGridPref
                {
                    ColumnsJson = request.ColumnsJson,
                    SortField = request.SortField,
                    SortDesc = request.SortDesc,
                    ShowFilterRow = request.ShowFilterRow,
                    UpdatedId = userId,
                    UpdatedTime = now
                })
                .Where(x => x.TenantId == tenantId && x.PageKey == pageKey && !x.IsDeleted)
                .ExecuteCommandAsync();

            return rows;
        }

        /// <summary>
        /// 恢复默认：硬删当前用户在该页面的个人偏好，返回管理员默认（没有默认时返回页面声明）
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<UiGridPrefData> ResetPref(UiGridPrefRequest request)
        {
            var userId = HttpContextHelper.UserId;
            if (userId <= 0 || string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return new UiGridPrefData();
            }

            // 必须硬删：软删行仍会被「存在则覆盖」的旧逻辑当成已有行，用户点完恢复默认再改一次就存不进去
            await Db.Deleteable<SysUserGridPref>()
                .Where(x => x.UserId == userId && x.PageKey == request!.PageKey.Trim())
                .ExecuteCommandAsync();

            // 删完复用 Pref 的回落逻辑：有管理员默认就返回默认，否则回 Found=false（前端按页面声明重建）
            return await Pref(request);
        }

        /// <summary>
        /// 恢复出厂（管理员）：清掉该页面的管理员默认，以及本租户所有用户的个人偏好
        /// </summary>
        /// <param name="request"></param>
        /// <returns></returns>
        [HttpPost]
        public async Task<bool> ResetAll(UiGridPrefRequest request)
        {
            await EnsureGridAdminAsync();

            if (string.IsNullOrWhiteSpace(request?.PageKey))
            {
                return false;
            }

            var pageKey = request!.PageKey.Trim();
            var tenantId = CurrentTenantId;

            await Db.Deleteable<SysGridDefault>()
                .Where(x => x.TenantId == tenantId && x.PageKey == pageKey)
                .ExecuteCommandAsync();

            // 只清本租户：同名页面在不同租户下是两套列，不能互相波及
            await Db.Deleteable<SysUserGridPref>()
                .Where(x => x.TenantId == tenantId && x.PageKey == pageKey)
                .ExecuteCommandAsync();

            return true;
        }

        /// <summary>按 用户 + 页面 取个人偏好</summary>
        private Task<SysUserGridPref> FindUserPrefAsync(decimal userId, string pageKey)
            => Db.Queryable<SysUserGridPref>()
                .Where(x => !x.IsDeleted && x.UserId == userId && x.PageKey == pageKey)
                .FirstAsync();

        /// <summary>按 租户 + 页面 取管理员默认（重复行取第一条，见实体注释）</summary>
        private Task<SysGridDefault> FindDefaultAsync(string pageKey)
        {
            var tenantId = CurrentTenantId;
            return Db.Queryable<SysGridDefault>()
                .Where(x => !x.IsDeleted && x.TenantId == tenantId && x.PageKey == pageKey)
                .FirstAsync();
        }

        /// <summary>把偏好/默认里的一行列配置填进出参</summary>
        private static void Fill(UiGridPrefData result, string? columnsJson, string? sortField, bool sortDesc, int? pageSize, bool? showFilterRow)
        {
            result.ColumnsJson = columnsJson;
            result.SortField = sortField;
            result.SortDesc = sortDesc;
            result.PageSize = pageSize ?? 0;
            result.ShowFilterRow = showFilterRow;
        }

        /// <summary>
        /// 校验「设默认 / 恢复出厂」的身份：平台身份直接放行，租户侧要求角色里带 IsSuperAdmin
        /// </summary>
        /// <remarks>
        /// JWT 里没有「是否超管」的 claim，只能现查 用户-角色 → 角色表，
        /// 与 <c>SysUserService.ChangePasswordAsync</c> 的判定完全一致。
        /// </remarks>
        private async Task EnsureGridAdminAsync()
        {
            var isPlatformUser = App.User?.HasClaim(TokenEnum.IsPlatformUser, "true") ?? false;
            if (isPlatformUser)
            {
                return;
            }

            var userId = HttpContextHelper.UserId;
            if (userId > 0)
            {
                var roleIds = await Db.Queryable<SysRoleUser>()
                    .NotDel()
                    .Where(x => x.UserId == userId)
                    .Select(x => x.RoleId)
                    .ToListAsync();

                if (roleIds.Count > 0
                    && await Db.Queryable<SysRole>()
                        .NotDel()
                        .Where(x => roleIds.Contains(x.Id) && x.IsSuperAdmin)
                        .AnyAsync())
                {
                    return;
                }
            }

            throw Oops.Err(403, "只有管理员可以设置或恢复页面默认列");
        }
    }
}
