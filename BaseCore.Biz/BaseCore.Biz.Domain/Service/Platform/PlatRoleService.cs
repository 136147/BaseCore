namespace BaseCore.Biz.Domain
{
    /// <summary>
    /// 平台角色服务
    /// </summary>
    public class PlatRoleService : BaseServiceT<PlatRole, PlatRoleSaveDto, PlatRoleOutDto, PlatRoleSearchDto>, IPlatRoleService, ITransient
    {
        /// <summary>
        /// 初始化数据内置的平台角色编码：只保护这几个，不拿“是否是内置角色(IsSys)”这个**可变标记**作保护依据
        /// （界面上勾一下 isSys 就会让任意角色删不掉、改不了）。
        /// </summary>
        private static readonly string[] BuiltInCodes = ["SUPERADMIN", "AUDITOR", "OPERATOR"];

        /// <summary>
        /// 新增平台角色前：编码/名称必填、编码唯一、强制非内置
        /// </summary>
        protected override async Task<(bool, string)> AddCheckBefore(PlatRoleSaveDto data)
        {
            var (ok, error) = await NormalizeAsync(data, isAdd: true);
            if (!ok)
            {
                return (false, error);
            }

            // 新建的平台角色一律不是“内置”：内置标记只由 DBInit 的种子数据写入
            data.IsSys = false;

            // 超级管理员标记只允许平台超管手动维护，默认按传入值保留
            return (true, string.Empty);
        }

        /// <summary>
        /// 修改平台角色前：补丁语义回填 + 内置角色保护
        /// </summary>
        protected override async Task<(bool, string)> UpdCheckBeforeAsync(PlatRoleSaveDto data)
        {
            var existing = await DbNow.Queryable<PlatRole>().NotDel().Where(x => x.Id == data.Id).FirstAsync();
            if (existing is null)
            {
                return (false, "角色不存在或已被删除！");
            }

            // 内置角色只允许改名称/描述，不允许改编码、不允许取消内置标记。
            // 注意编码要**忽略大小写**比较：种子数据里的编码是 SuperAdmin/Auditor/Operator（大小写混合），
            // 而界面保存时会被统一转成大写，若按大小写敏感比较，改个名字都会被判成“改了编码”。
            var incomingCode = string.IsNullOrWhiteSpace(data.Code) ? existing.Code ?? string.Empty : data.Code.Trim();
            var builtIn = IsBuiltIn(existing);
            if (builtIn && !string.Equals(incomingCode, existing.Code, StringComparison.OrdinalIgnoreCase))
            {
                return (false, "系统内置角色的编码不允许修改！");
            }

            data.Code = builtIn ? existing.Code : incomingCode.ToUpperInvariant();
            data.Name = string.IsNullOrWhiteSpace(data.Name) ? existing.Name : data.Name?.Trim();
            data.IsSys = existing.IsSys;

            return await NormalizeAsync(data, isAdd: false);
        }

        /// <summary>
        /// 删除平台角色前：内置角色（按编码判定）不允许删除；已被管理员引用的不允许删除
        /// </summary>
        protected override async Task<(bool, string)> DelCheckBeforeAsync(List<decimal> ids)
        {
            var codes = await DbNow.Queryable<PlatRole>()
                .NotDel()
                .Where(x => ids.Contains(x.Id))
                .Select(x => x.Code)
                .ToListAsync();
            if (codes.Any(code => BuiltInCodes.Contains((code ?? string.Empty).ToUpperInvariant())))
            {
                return (false, "系统内置角色不允许删除");
            }

            var used = await DbNow.Queryable<PlatRoleUser>()
                .NotDel()
                .Where(x => ids.Contains(x.RoleId))
                .AnyAsync();
            if (used)
            {
                return (false, "该角色已分配给平台管理员，请先解除角色关联！");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// 判定是否为内置角色：内置标记，或编码命中种子编码（忽略大小写）。
        /// </summary>
        /// <remarks>
        /// 不能只看 <c>IsSys</c>：界面上勾一下 isSys 就能让任意角色“变成内置”而删不掉/改不了。
        /// </remarks>
        private static bool IsBuiltIn(PlatRole role)
            => role.IsSys || BuiltInCodes.Contains((role.Code ?? string.Empty).Trim().ToUpperInvariant());

        /// <summary>
        /// 平台角色字段规范化：编码大写、必填校验、编码唯一
        /// </summary>
        private async Task<(bool, string)> NormalizeAsync(PlatRoleSaveDto data, bool isAdd)
        {
            // 种子编码是大小写混合的（SuperAdmin/Auditor/Operator），内置角色的编码不能在这里被改成大写，
            // 否则每次保存内置角色都会让编码大小写漂移一次。
            var trimmedCode = data.Code?.Trim();
            data.Code = string.IsNullOrEmpty(trimmedCode)
                ? trimmedCode
                : (BuiltInCodes.Contains(trimmedCode.ToUpperInvariant()) ? trimmedCode : trimmedCode.ToUpperInvariant());
            data.Name = data.Name?.Trim();

            if (isAdd && string.IsNullOrWhiteSpace(data.Code))
            {
                return (false, "角色编码不能为空！");
            }

            if (string.IsNullOrWhiteSpace(data.Name))
            {
                return (false, "角色名称不能为空！");
            }

            // 编码唯一必须**忽略大小写**：种子数据的编码是大小写混合的（SuperAdmin），
            // 界面保存时统一转成大写（SUPERADMIN），按大小写敏感比较会漏判，能建出重复编码。
            var codes = await DbNow.Queryable<PlatRole>()
                .NotDel()
                .Where(x => isAdd || x.Id != data.Id)
                .Select(x => x.Code)
                .ToListAsync();
            if (codes.Any(code => string.Equals((code ?? string.Empty).Trim(), data.Code, StringComparison.OrdinalIgnoreCase)))
            {
                return (false, $"角色编码 {data.Code} 已存在！");
            }

            return (true, string.Empty);
        }
    }

    public interface IPlatRoleService : IBaseServiceT<PlatRole, PlatRoleSaveDto, PlatRoleOutDto, PlatRoleSearchDto>
    {
    }
}
