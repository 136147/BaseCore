namespace BaseCore.DBCore.ViewModel
{
    public class PlatRolePermissionOutDto : PlatRolePermission
    {
            /// <summary>
            /// PermissionCode: not a column of this table, derived from PlatMenu.PermissionCode
            /// (filled by PlatRolePermissionService after Includes(PlatMenu))
            /// </summary>
            public new string? PermissionCode { get; set; }
    }

    public class PlatRolePermissionSaveDto : PlatRolePermission
    {
    }

    public class PlatRolePermissionSearchDto : BaseSearch
    {
    }
}
