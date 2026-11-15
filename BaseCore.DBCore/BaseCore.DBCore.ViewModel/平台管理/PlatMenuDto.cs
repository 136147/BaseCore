namespace BaseCore.DBCore.ViewModel
{
    public class PlatMenuOutDto : PlatMenu
    {

    }

    public class PlatMenuSaveDto : PlatMenu
    {
    }

    public class PlatMenuSearchDto : BaseSearch
    {
    }

    /// <summary>
    /// 平台菜单-启用/停用参数
    /// </summary>
    public class PlatMenuSetStatusRequest
    {
        /// <summary>菜单主键</summary>
        public decimal Id { get; set; }

        /// <summary>是否启用</summary>
        public bool Enabled { get; set; }
    }
}
