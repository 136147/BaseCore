namespace BaseCore.DBCore.ViewModel
{
    /// <summary>
    /// 界面下拉要读的数据字典（入参）
    /// </summary>
    /// <remarks>
    /// 只认编码：前端规格里写 <c>dict:USER_STATUS</c>，这里把 USER_STATUS 传上来即可，
    /// 不需要先查类型 Id —— 那是管理接口 SysParamType/List 的用法，普通租户用户没有那个权限。
    /// </remarks>
    public class UiDictRequest
    {
        /// <summary>字典类型编码，例如 USER_STATUS / MENU_TYPE</summary>
        public string? Code { get; set; }
    }

    /// <summary>
    /// 一次取多个字典（入参）：页面/页签打开时把这一页需要的字典编码一次传上来
    /// </summary>
    /// <remarks>
    /// 为什么要批量：网格页要的字典通常不止一个（状态、类型、打开方式…），
    /// 逐个请求会在打开页签时打一串小请求；批量接口一次取齐，界面侧再按电路缓存，
    /// 之后刷新列表、重开表单都不再请求。
    /// </remarks>
    public class UiDictBatchRequest
    {
        /// <summary>字典类型编码集合，例如 ["USER_STATUS", "USER_TYPE"]</summary>
        public List<string>? Codes { get; set; }
    }

    /// <summary>
    /// 一个字典候选项：Value 用于提交，Label 用于显示
    /// </summary>
    public class UiDictOptionData
    {
        /// <summary>值（字典项的 Value，为空时用 Code）</summary>
        public string Value { get; set; } = string.Empty;

        /// <summary>文本（字典项的名称）</summary>
        public string Label { get; set; } = string.Empty;
    }
}
