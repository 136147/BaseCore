namespace BaseCore.DBCore.ViewModel
{
    public class PlatConfigOutDto : PlatConfig
    {

    }

    public class PlatConfigSaveDto : PlatConfig
    {
    }

    public class PlatConfigSearchDto : BaseSearch
    {
        /// <summary>
        /// 配置分组筛选
        /// </summary>
        public string? GroupName { get; set; }
    }
}
