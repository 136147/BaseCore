// EntityCrud（partial）：[Parameter] 属性 / 状态字段 / 生命周期（OnParametersSet、OnAfterRenderAsync、BuildLoadSignature、Dispose）
// 由 EntityCrud.razor 的 @code 区块机械搬迁而来：逐行原样，仅去掉 @code 包裹与首尾空行，未改任何逻辑。
// 类型解析范围与原 .razor 完全一致：
//   ① BaseCore.Admin/GlobalUsing.cs 的 global using 已覆盖 Microsoft.AspNetCore.Components(.Web/.Forms/.Routing)、
//      Microsoft.JSInterop、System.Text.Json、BaseCore.Admin.Infrastructure、BaseCore.DBCore.ViewModel；
//   ② 下面 9 条与 Components/_Imports.razor 一一对应（.razor 的 @using 不作用于 .cs，必须显式重复一遍）。
using BootstrapBlazor.Components;
using BaseCore.Admin.Extensions;
using BaseCore.Admin.Components;
using BaseCore.Admin.Components.Layout;
using BaseCore.Admin.Components.Shared;
using BaseCore.Admin.Components.Pages.Sys;
using BaseCore.Admin.Components.Pages.Plat;
using BaseCore.Admin.Components.Pages;
using Microsoft.AspNetCore.Components.Web.Virtualization;

namespace BaseCore.Admin.Components.Shared;

public partial class EntityCrud
{
    private readonly List<Dictionary<string, JsonElement>> _rows = new();
    private readonly List<UiFieldDefinition> _fields = new();
    private readonly List<UiFieldDefinition> _formFields = new();
    private readonly Dictionary<string, string?> FormValues = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 「复制」时打开的表单：来源行主键。保存走新增接口，同时把这个值提交给后端，
    /// 让它继承列表里被打码的字段（如授权令牌的明文），掩码本身不能当值用。
    /// </summary>
    private decimal? _copyFromId;
    private readonly Dictionary<string, string> _labels = new(StringComparer.OrdinalIgnoreCase);
    private bool _initialized;

    /// <summary>上次加载数据时的查询上下文指纹（控制器 + 刷新标记 + 固定过滤）</summary>
    private string? _loadedSignature;

    /// <summary>是否正在等接口（首次渲染就是 true：先盖上等待层，别让用户先看到一屏「暂无数据」再跳变）。</summary>
    private bool _loading = true;

    /// <summary>
    /// 首次列表查询是否已经返回（成功、失败都算）。
    /// 操作列要等它之后才渲染：以前首帧就把「操作」表头摆出来，数据回来再填按钮，
    /// 表现出来就是「列先出现、数据后到」；需求是操作列跟数据一起出现。
    /// </summary>
    private bool _firstQueryDone;

    /// <summary>
    /// 等待层是否还盖着。和 <see cref="_loading"/> 分开，是因为从别的途径还原数据（页签现场 / 行缓存 /
    /// 恢复失败）时只收 <see cref="_loading"/> 不会经过 <c>LoadAsync</c> 尾部；但接口返回时两者
    /// **在同一个渲染批次里一起落地**（数据行与等待层同帧替换）。
    /// </summary>
    /// <remarks>
    /// 2026-12-17 去掉了「数据落地后再停留 200ms 才收等待层」：那一帧表格已按新数据撑出横/纵滚动条、
    /// 数据却被等待层盖着，用户看到的就是「先冒出滚动条，过一会儿数据才出现」。等待层只在接口在途期间留着。
    /// </remarks>
    private bool _busyOverlay = true;
    /// <summary>当前这批行是不是从会话缓存直接渲染回来的（命中时本次没请求列表接口）</summary>
    private bool _rowsFromCache;

    /// <summary>
    /// 本次是不是用「页签级网格现场」（<see cref="UiGridTabCache"/>）整份还原的：
    /// 行和查询条件都已就位，后面的 sessionStorage 行缓存比对直接跳过。
    /// </summary>
    private bool _restoredFromTabCache;

    /// <summary>
    /// 首次加载链路（元数据 / 列偏好 / 权限 / 恢复现场 / 列表）是否已经跑完。
    /// </summary>
    /// <remarks>
    /// 这条链路里有一串 await，期间子组件渲染会触发额外的 OnAfterRenderAsync；
    /// 那时 <c>firstRender</c> 已经是 false，而 <c>_loadedSignature</c> 还没写进去，
    /// 「签名变了 → 重新拉一次列表」就会误触发，表现就是切回页签先闪「加载中」、再出现数据（或无数据）。
    /// 用这个标记把非首帧分支挡在初始化完成之后。
    /// </remarks>
    private bool _initialLoadDone;

    /// <summary>
    /// 写操作成功后，等这么久再刷新列表。
    /// 新增/编辑/删除/导入/上传这类操作刚返回时，服务端的读接口可能还看不到刚提交的数据
    /// （事务提交、缓存失效、对象存储元数据落库都有延迟），立刻查一次容易把旧数据画回去，
    /// 用户看着就像“没生效、要再刷新一下”。200ms 是实测够用的最小值，再长就有卡顿感。
    /// </summary>
    private const int RefreshDelayMs = 200;

    private bool _saving;

    /// <summary>
    /// 删除请求在途：删除不是幂等操作，连点会并发发出两次删除、并弹出两个确认框，
    /// 第二次要么报「记录不存在」、要么把别的行删掉。这里用标志把并发的第二次点击挡在确认框之前。
    /// </summary>
    private bool _deleting;

    /// <summary>「设置」下拉是否展开（列设置 / 批量删除开关 / 模板 / 导出 / 导入）</summary>
    private bool _settingsOpen;

    /// <summary>批量删除模式是否开启：从「设置」里开启后才显示批量删除按钮与首列勾选框，关闭时清空已勾选</summary>
    private bool _batchMode;

    /// <summary>批量删除已勾选的行主键（每次列表重载按当前页行裁剪，不会误删看不见的历史勾选）</summary>
    private readonly HashSet<string> _batchSelection = new(StringComparer.OrdinalIgnoreCase);

    private string? _error;
    private int _pageIndex = 1;
    private int _totalPages;
    private int _totalCount;

    /// <summary>页码跳转输入框里的原文（用户输入什么就存什么，点「跳转」/回车时才解析并夹紧到合法范围）</summary>
    private string _jumpText = "1";

    /// <summary>
    /// 数据版本号：每次列表重新加载后自增，并作为行元素的 @key 后缀。
    /// 行内按钮组件（例如租户状态按钮组）会在 OnInitialized 里缓存行数据，
    /// 重拉后同一位置的组件实例被复用、不会重新初始化，按钮就会停在旧状态
    /// （历史缺陷：点「启用」后状态列刷新了，按钮还是「启用」）。换 key 强制重建行内组件。
    /// </summary>
    private int _dataVersion;

    /// <summary>
    /// 查询条件持久化的 sessionStorage 键（路由 + 控制器 + 列表动作 + 固定过滤）。
    /// 切换页签 / 刷新页面后按这个键恢复关键字、页码、每页条数、排序与枚举筛选，
    /// 避免“刚筛好的数据一刷新就回到默认列表”导致的显示滞后。
    /// </summary>
    private string? _queryStateKey;

    /// <summary>用户选的每页条数（null = 用页面默认值）</summary>
    private int? _userPageSize;

    /// <summary>分页数量下拉的候选值</summary>
    private static readonly int[] PageSizeChoices = [10, 15, 30, 100, 200];
    private string? _keyword;
    private bool _formOpen;

    /// <summary>「交互关闭」：勾选（默认）时保存成功就关弹窗，取消勾选则留在弹窗里连续录入</summary>
    private bool _formAutoClose = true;
    private string? _editingId;
    private bool _canCreate = true;
    private bool _canEdit = true;
    private bool _canDelete = true;
    // 导入导出的三个按钮也要按权限码显隐：{前缀}:template / :export / :import
    private bool _canTemplate = true;
    private bool _canExport = true;
    private bool _canImport = true;

    /// <summary>当前页面命中的导入配置（用来在权限算完之后再收窄导入/导出按钮）</summary>
    private ImportConfigView? _transferConfig;

    /// <summary>列偏好 JSON 的序列化选项（camelCase，与后端 JSON 一致）</summary>
    private static readonly JsonSerializerOptions PrefJson = new(JsonSerializerDefaults.Web);

    /// <summary>实体字段元数据缓存（按实体名）：枚举选项 / bool 开关 / 必填 / 长度</summary>
    private static readonly Dictionary<string, Dictionary<string, UiFieldMeta>> MetaCache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>当前实体的字段元数据（camelCase 属性名 → 元数据）</summary>
    private readonly Dictionary<string, UiFieldMeta> _meta = new(StringComparer.OrdinalIgnoreCase);

    private bool _metaLoaded;

    /// <summary>
    /// 页面声明的全部列（不含本页强制隐藏的内部列）。
    /// 这份清单**只由 Fields 参数生成**、不受显隐影响，否则“隐藏一列”之后
    /// 该列会从清单里一起消失，列设置里就再也勾不回来了。
    /// </summary>
    private readonly List<UiFieldDefinition> _fieldCatalog = new();

    /// <summary>页面声明的全部列，按用户偏好排好序（列设置面板按这个列表展示，含被隐藏的列）</summary>
    private readonly List<UiFieldDefinition> _allFields = new();

    /// <summary>列宽（像素），来自用户偏好或拖动表头</summary>
    private readonly Dictionary<string, int> _widths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>用户列偏好（顺序 / 显隐 / 列宽）</summary>
    private readonly List<UiColumnPreference> _columnPrefs = new();

    private bool _columnPanelOpen;

    /// <summary>
    /// 用户在「列设置 → 快捷查询」里勾选成快捷查询控件的列（字段名）。
    /// 存 SYS_USER_QUERY_PREF（与列设置 SYS_USER_GRID_PREF 是两张表）：
    /// 列设置管表格本身，这里只管网格上方这排控件；空集合 = 只有模糊查询框。
    /// </summary>
    private readonly HashSet<string> _quickFields = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>「详情」弹窗是否打开</summary>
    private bool _detailOpen;

    /// <summary>「详情」弹窗里的那一行数据</summary>
    private Dictionary<string, JsonElement>? _detailRow;

    /// <summary>正在把创建人/修改人的主键翻译成名字</summary>
    private bool _detailNamesLoading;

    /// <summary>主键 → “昵称(账号)”缓存（创建人/修改人重复率很高，缓存省得每次都请求）</summary>
    private static readonly Dictionary<string, string> UserNameCache = new(StringComparer.Ordinal);

    /// <summary>枚举筛选（字段名 → 值），只放用户在下拉里选中的状态/类型列</summary>
    private readonly Dictionary<string, string> _enumFilters = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>表头查询行里用户填的值（字段名 → 原文）。条件类型按字段类型在 LoadAsync 里决定</summary>
    private readonly Dictionary<string, string> _columnFilters = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>时间列按「日期范围」查询时的结束日期（字段名 → yyyy-MM-dd）</summary>
    private readonly Dictionary<string, string> _columnFilterTo = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>时间列快捷查询当前选中的范围类型（字段名 → 编码，见 UiDateRange）；没选过时取列偏好里的默认值</summary>
    private readonly Dictionary<string, string> _quickRanges = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>「某月」范围选中的月份（字段名 → yyyy-MM），为空表示当月</summary>
    private readonly Dictionary<string, string> _quickMonths = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>整行查询行是否显示（列设置里有开关，按用户持久化）</summary>
    private bool _filterRowVisible = true;

    /// <summary>列设置「手动维护字段」里当前选中的实体字段名</summary>
    private string? _manualFieldPick;
    /// <summary>列设置里手输的字段名：接口返回了、但实体元数据里没有的联表字段就靠它加列</summary>
    private string? _manualFieldName;

    /// <summary>创建时间范围（yyyy-MM-dd，空表示该侧不限制）</summary>
    private string? _createdFrom;
    private string? _createdTo;

    /// <summary>数据字典候选值缓存（字典类型编码 → 选项），供 select 列在查询行里匹配字典项</summary>
    private readonly Dictionary<string, List<KeyValuePair<string, string>>> _dictOptions = new(StringComparer.OrdinalIgnoreCase);

    private bool _prefsLoaded;

    /// <summary>当前登录身份是否管理员（超管 / 平台用户）：「设为默认」「恢复出厂」只给管理员看</summary>
    private bool _isGridAdmin;

    /// <summary>
    /// 能不能看见「垃圾站」入口：超管直通，其它角色看 <c>ui_recycle:list</c> 是否已授权。
    /// 恢复/永久删除是高危数据操作，这批权限码由 <c>DBInit.Menus.cs</c> 的权限码补齐种在「系统配置」页签下
    /// （菜单管理里可见、角色授权里可勾），页面上没有常驻按钮 —— 属于「隐藏按钮」。
    /// </summary>
    private bool _canRecycle;

    /// <summary>该页面是否已有管理员设置的默认列（用于提示与按钮文案）</summary>
    private bool _hasGridDefault;

    /// <summary>当前列设置是不是套用的管理员默认（不是用户自己的偏好）</summary>
    private bool _usingGridDefault;

    private string? _sortField;
    private bool _sortDesc;
    private ElementReference _tableRef;

    /// <summary>垃圾站弹窗里那张表的元素引用（弹窗列宽可拖，见 grid.js 的 bcGrid.initResizable）</summary>
    private ElementReference _recycleTableRef;
    private DotNetObjectReference<EntityCrud>? _selfRef;

    /// <summary>multiselect 字段的候选项（值 → 显示文本）</summary>
    private readonly Dictionary<string, List<KeyValuePair<string, string>>> _multiOptions = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>multiselect 字段当前勾选的值</summary>
    private readonly Dictionary<string, HashSet<string>> _multiValues = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>用户动过的 multiselect 字段（没动过就不提交，保持“不改关联”的补丁语义）</summary>
    private readonly HashSet<string> _multiTouched = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>由 <see cref="JoinFields"/> 声明的联表字段名（默认不显示，只在列设置里出现）</summary>
    private readonly HashSet<string> _joinFieldNames = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// 由 <see cref="QueryColumns"/> 声明的「列名 → (表别名, 真实列名)」：
    /// 联表页把条件/排序指向带别名的列，显示键仍是接口返回的 JSON 字段名。
    /// </summary>
    private readonly Dictionary<string, (string TableAs, string Field)> _queryColumns = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>手动添加列时顺手填的「查询字段」（别名.列名，如 <c>t.Name</c>；空 = 用列名本身）</summary>
    private string? _manualQueryField;

    /// <summary>页面标题</summary>
    [Parameter, EditorRequired] public string Title { get; set; } = string.Empty;

    /// <summary>页面说明</summary>
    [Parameter] public string? Description { get; set; }

    /// <summary>框架控制器名（路由 /api/{Controller}/{Action}）</summary>
    [Parameter, EditorRequired] public string Controller { get; set; } = string.Empty;

    /// <summary>权限码前缀（如 sys_user）；为空表示不按权限码控制按钮</summary>
    [Parameter] public string? PermissionPrefix { get; set; }

    /// <summary>模糊查询字段（camelCase）；为空则不显示搜索框</summary>
    [Parameter] public string? SearchField { get; set; }

    /// <summary>搜索框提示</summary>
    [Parameter] public string? SearchPlaceholder { get; set; }

    /// <summary>
    /// 首次加载时预置的模糊查询关键字（如通知点进来带的租户编码）。
    /// </summary>
    /// <remarks>
    /// 优先于会话里缓存的查询条件与页签现场：从消息通知跳过来时，用户要看的就是这一条，
    /// 不能被上次留在页面上的筛选条件盖掉。为空则按原逻辑恢复现场。
    /// </remarks>
    [Parameter] public string? InitialKeyword { get; set; }

    /// <summary>
    /// 首屏加载完成后自动打开「新增」弹窗（页面带 <c>?create=1</c> 时用）。
    /// </summary>
    /// <remarks>
    /// 场景：接口令牌页的「新增用户」跳过来，落地就该看见新增用户表单，而不是让人再找右上角的按钮。
    /// 没有新增权限时**不弹**（按钮本来也不渲染），避免出现「弹窗能填、保存 403」。
    /// </remarks>
    [Parameter] public bool AutoCreate { get; set; }

    /// <summary>表格列与表单字段规格：name|标题|kind|1=正常,2=禁用|required</summary>
    [Parameter] public string[] Fields { get; set; } = Array.Empty<string>();

    /// <summary>
    /// 联表字段规格（与 <see cref="Fields"/> 同格式）：接口额外返回、但不在实体表里的列（如 tenantName/orgName）。
    /// </summary>
    /// <remarks>
    /// 这些列**默认不显示**，只出现在「列设置」里：勾选后才进表格，可以改列名、调宽、加表头查询条件，
    /// 与实体列走同一套偏好（SYS_USER_GRID_PREF.ColumnsJson），不需要另写一套列管理。
    /// 声明的名字必须与接口返回的 JSON 字段名（camelCase）一致。
    /// </remarks>
    [Parameter] public string[] JoinFields { get; set; } = Array.Empty<string>();

    /// <summary>
    /// 查询列映射：把表格列名翻译成联表里的真实列（多列用逗号分隔，如 <c>tenantName=t.Name,orgName=o.Name</c>）。
    /// </summary>
    /// <remarks>
    /// 列名（表格里显示的键）必须保持接口返回的 JSON 字段名，否则 <c>Cell()</c> 取不到值会显示「—」；
    /// 而服务端的动态条件只认 SQL 列名。所以**查询目标单独声明**：表头查询行/枚举筛选/模糊查询/排序
    /// 发出去的是 <c>{filedName:"Name", tableAs:"t"}</c>，显示与列设置仍用 <c>tenantName</c>。
    /// 左侧没登记过的列按原名、不带别名发送（单表页不用写这个参数）。
    /// </remarks>
    [Parameter] public string? QueryColumns { get; set; }

    /// <summary>表单字段规格（不填则与 Fields 相同）</summary>
    [Parameter] public string[]? FormFields { get; set; }

    /// <summary>
    /// 「留空 = 保持原值」的字段名（不提交空值）。
    /// </summary>
    /// <remarks>
    /// 文本类字段默认是「清空就提交空串」，后端登记过 <c>ClearableStringColumns</c> 的列会真的清掉；
    /// 密码列自动例外（编辑时留空 = 不改密码）。还有「留空 = 沿用原值」语义的文本字段
    /// （典型：定时任务的授权凭据 —— 列表只回掩码，留空表示沿用库里明文）要列在这里，
    /// 否则编辑时把框留空保存会把已有凭据清空。
    /// 数字/日期/开关不参与：它们的「空」本来就按「不改」处理。
    /// </remarks>
    [Parameter] public string[] KeepEmptyFields { get; set; } = Array.Empty<string>();

    /// <summary>枚举列的显示文本：name=1=正常,2=禁用</summary>
    [Parameter] public string[] LabelSpecs { get; set; } = Array.Empty<string>();

    /// <summary>额外不上表格的列</summary>
    [Parameter] public string[] Hidden { get; set; } = Array.Empty<string>();

    /// <summary>
    /// 「详情」弹窗里额外不显示的字段（页面声明的列与接口多余返回的字段都认）。
    /// 公共内部列（id / mstId / tenantId / 审计与扩展列…）已经由 <c>UiFieldCatalog.IsInternal</c> 统一不进详情，
    /// 这里只放**业务上重复或对使用者没意义**的字段：比如消息订阅的 6 个渠道布尔位（已由「接收渠道」汇总）、
    /// 派生文案的原值、迁移遗留的 0 值列。<c>Hidden</c> 只管表格，两件事不要混。
    /// </summary>
    [Parameter] public string[] DetailHidden { get; set; } = Array.Empty<string>();

    /// <summary>
    /// 只在「详情」弹窗里显示的字段：规格 <c>name|标题</c>，不占列表列。
    /// </summary>
    /// <remarks>
    /// 接口多返回、页面不想在表格里铺开、但详情里需要用中文名看到的字段用它
    ///（处方详情的医生、科室、用法…）。声明过的字段按这里给的标题渲染，不再走英文原名。
    /// 和 <see cref="DetailShowUndeclared"/> 搭配：把后者关掉，详情就只剩页面认识的字段。
    /// </remarks>
    [Parameter] public string[] DetailFields { get; set; } = Array.Empty<string>();

    /// <summary>
    /// 详情里是否显示「接口多返回、页面没声明」的字段（默认显示）。
    /// </summary>
    /// <remarks>
    /// 日志、打印记录这类页面需要看到报文/参数，所以默认摊开全部；
    /// 业务页如果接口返回一堆内部字段、详情里显示成英文 camelCase 没意义，
    /// 把这里设为 <c>false</c>，详情就只显示页面声明的列（<see cref="Fields"/>）与 <see cref="DetailFields"/>。
    /// 审计四行（创建人/时间、修改人/时间）不受影响。
    /// </remarks>
    [Parameter] public bool DetailShowUndeclared { get; set; } = true;

    /// <summary>每页条数</summary>
    [Parameter] public int PageSize { get; set; } = 15;

    /// <summary>列表动作名</summary>
    [Parameter] public string ListAction { get; set; } = "List";

    /// <summary>新增动作名</summary>
    [Parameter] public string AddAction { get; set; } = "Add";

    /// <summary>修改动作名</summary>
    [Parameter] public string UpdateAction { get; set; } = "Upd";

    /// <summary>删除动作名</summary>
    [Parameter] public string DeleteAction { get; set; } = "Dels";

    /// <summary>删除请求体形态：ids（{"ids":[…]}）/ id（{"id":…}）/ mstId（{"mstId":…}）</summary>
    [Parameter] public string DeleteMode { get; set; } = "ids";

    /// <summary>主键字段名</summary>
    [Parameter] public string IdField { get; set; } = "id";

    /// <summary>强制允许新增（否则按权限码判定）</summary>
    [Parameter] public bool? AllowCreate { get; set; }

    /// <summary>强制允许修改</summary>
    [Parameter] public bool? AllowEdit { get; set; }

    /// <summary>强制允许删除</summary>
    [Parameter] public bool? AllowDelete { get; set; }

    /// <summary>新增按钮文案（默认「新增」）</summary>
    /// <remarks>页面把「新增」做得和内置表单不一样时（如打印模板改成「新增模板」直接打开设计器）用它改文案。</remarks>
    [Parameter] public string AddText { get; set; } = "新增";

    /// <summary>新增按钮的自定义行为</summary>
    /// <remarks>
    /// 给了回调就不再打开内置的新增表单弹窗，改由页面自己处理（打印模板：申票据后跳打印服务的网页设计器）。
    /// 没有回调时仍是原来的「弹出表单 → 提交 Add」流程。
    /// </remarks>
    [Parameter] public EventCallback OnAddClick { get; set; }

    /// <summary>
    /// 按行控制「删除」按钮是否可用：返回 <c>false</c> 的行按钮置灰、不响应点击。
    /// </summary>
    /// <remarks>
    /// 用于“某种状态不允许删除”的业务约束（租户列表：启用状态必须先禁用才能删）。
    /// 这里只是界面第一道门，服务层 <c>DelCheckBeforeAsync</c> 必须再校验一次——
    /// 直接调接口的人绕不过去。
    /// </remarks>
    [Parameter] public Func<Dictionary<string, JsonElement>, bool>? RowDeletable { get; set; }

    /// <summary>行不可删除时，删除按钮上的悬停说明（配合 <see cref="RowDeletable"/>）</summary>
    [Parameter] public string? RowDeleteDisabledHint { get; set; }

    /// <summary>
    /// 按行控制「编辑」按钮是否可用：返回 <c>false</c> 的行按钮置灰、不响应点击。
    /// </summary>
    /// <remarks>
    /// 用于“某种状态不允许修改”的业务约束（随访计划：已完成的不能再编辑）。
    /// 和 <see cref="RowDeletable"/> 一样只是界面第一道门，服务层仍要再校验。
    /// </remarks>
    [Parameter] public Func<Dictionary<string, JsonElement>, bool>? RowEditable { get; set; }

    /// <summary>行不可编辑时，编辑按钮上的悬停说明（配合 <see cref="RowEditable"/>）</summary>
    [Parameter] public string? RowEditDisabledHint { get; set; }

    /// <summary>行内自定义操作按钮</summary>
    [Parameter] public RenderFragment<Dictionary<string, JsonElement>>? RowActions { get; set; }

    /// <summary>
    /// 是否显示最右边的「操作」列（含行内自定义按钮、详情、删除）。默认显示。
    /// </summary>
    /// <remarks>
    /// 纯查询页（自定义报表）要「操作列去掉」：查询入口放在列内容里（报表名称做成链接），
    /// 不给操作列——留一条空白操作列只会让人以为按钮没加载出来。
    /// 置 false 后整列（表头、colgroup、行内单元格）都不渲染。
    /// </remarks>
    [Parameter] public bool AllowActions { get; set; } = true;

    /// <summary>
    /// 单元格文本接管：页面按「行 + 列」返回自定义文本，返回 <c>null</c> 表示这一列仍走默认格式化。
    /// </summary>
    /// <remarks>
    /// 用于一个列位要按行改写的页面（租户列表把「到期时间」写成「永久有效 / 日期 / —」）。
    /// 列名仍然写真实列名，排序/列设置不受影响。
    /// </remarks>
    [Parameter] public Func<Dictionary<string, JsonElement>, UiFieldDefinition, string?>? CellFormatter { get; set; }

    /// <summary>
    /// 单元格模板接管：键=列名，值=按行渲染的内容（可以放按钮/开关等交互控件）。
    /// </summary>
    /// <remarks>
    /// 和 <see cref="CellFormatter"/> 的分工：那个只改文本，这个能渲染任意组件（消息订阅的「每个渠道一列开关」）。
    /// 两种列都能用：
    /// 1) 真实列（kind 仍是 text/number/…）：显示走模板，排序与表头查询仍按真实列走，互不影响；
    /// 2) 规格里把 kind 写成 <c>custom</c> 的派生列（数据来自接口里的非实体字段，如 channelInternal/subscriberName）：
    ///    只显示模板内容 —— **不进表头查询行、不给排序**，否则用户一填条件服务端就报
    ///    「不支持的查询字段」（动态条件只认实体上真实存在的列）。
    /// </remarks>
    [Parameter] public IReadOnlyDictionary<string, RenderFragment<Dictionary<string, JsonElement>>>? CellTemplates { get; set; }

    /// <summary>
    /// 允许出现在表头查询行里的「派生列」（kind=custom 的列名）。
    /// </summary>
    /// <remarks>
    /// 派生列默认不进查询行，因为动态条件只认实体真实列。但有些派生列是页面能正确翻译的：
    /// 消息订阅把「订阅人」「消息模板」两个名字列翻成子查询（名字包含 → id IN (...)）再交给标准管线。
    /// 这类列要在页面里显式声明，查询行才会给它们出输入框；排序仍然不给（排序字段必须是实体列）。
    /// </remarks>
    [Parameter] public IReadOnlyList<string>? FilterableCustomColumns { get; set; }

    /// <summary>工具栏自定义按钮</summary>
    [Parameter] public RenderFragment? Toolbar { get; set; }

    /// <summary>实体类型名（如 SysUser）：填了才会自动取枚举下拉、bool 开关、必填与长度上限</summary>
    [Parameter] public string? Entity { get; set; }

    /// <summary>偏好存储的页面标识（默认取 Entity，其次 Controller）</summary>
    [Parameter] public string? PageKey { get; set; }

    /// <summary>是否允许点击表头排序</summary>
    [Parameter] public bool AllowSort { get; set; } = true;

    /// <summary>是否显示「列设置」（列显隐 / 顺序 / 列宽，按用户持久化）</summary>
    [Parameter] public bool AllowColumnSettings { get; set; } = true;

    /// <summary>
    /// 是否允许配置网格上方那组快捷查询控件（按用户持久化到 SYS_USER_QUERY_PREF）。
    /// 入口已并入「列设置」弹窗的「快捷查询」列，不再单独占工具栏按钮。
    /// </summary>
    [Parameter] public bool AllowQuerySettings { get; set; } = true;

    /// <summary>是否允许切换每页条数（10/15/30/100/200，按用户持久化）</summary>
    [Parameter] public bool AllowPageSize { get; set; } = true;

    /// <summary>
    /// 是否在工具栏显示「创建时间范围」筛选（默认显示）。
    /// 只做创建时间：所有实体都有这一列，不需要每个页面重复声明。
    /// </summary>
    [Parameter] public bool AllowCreatedRange { get; set; } = true;

    /// <summary>
    /// 是否显示整条查询栏（关键字/枚举下拉/创建时间/重置）与表头查询行，默认显示。
    /// 主子表的子表、树形页右侧明细这类嵌在小区域里的网格设成 false：
    /// 一行查询控件加一行查询行会把子表挤掉一大半，只用主子联动过滤就够了。
    /// </summary>
    [Parameter] public bool AllowQueryBar { get; set; } = true;

    /// <summary>
    /// 固定过滤条件：键=字段名、值=等值匹配，永远拼在查询条件最前面
    /// （菜单管理左侧树选中某个节点后，右侧只列该节点的下级）
    /// </summary>
    [Parameter] public IReadOnlyDictionary<string, object?>? FixedFilters { get; set; }

    /// <summary>
    /// 页面动态提供的下拉候选项：键=字段名、值=候选列表（Key 当筛选值、Value 当显示文字）。
    /// 有些列的候选值来自数据本身而不是写死的枚举——比如「日志管理」要按 API Token 筛选，
    /// 令牌清单是运行时查出来的，写不进字段规格里的 options，就由页面查好后从这里传进来。
    /// 字段规格里把该列写成 select（形如 <c>tokenCode|令牌|select</c>），查询行里就会出这个下拉。
    /// </summary>
    [Parameter] public IReadOnlyDictionary<string, IReadOnlyList<KeyValuePair<string, string>>>? FilterOptionSources { get; set; }

    /// <summary>
    /// 外部刷新标记：值变化时重新拉一次列表。
    /// 用来从外部驱动刷新（父组件传被选中的节点主键），不需要调用方持有组件引用。
    /// </summary>
    [Parameter] public string? RefreshKey { get; set; }

    /// <summary>
    /// 导入配置编码（SYS_IMPORT_CONFIG.Code）：给了就显示「模板 / 导出 / 导入」按钮。
    /// 列映射、主子表关系都在「导入配置」页面维护，这里只按配置执行。
    /// </summary>
    /// <remarks>
    /// 留空也可以：只要「导入配置」里存在一条 entity 与当前组件 <see cref="Entity"/> 相同的
    /// 主表配置，就会自动挂上按钮（<see cref="ResolveTransferCodeAsync"/>）——
    /// 否则每加一个实体都要回来改页面参数，“配置完就生效”这句话就不成立。
    /// </remarks>
    [Parameter] public string? TransferCode { get; set; }

    /// <summary>
    /// 编辑时回填多选值：入参是当前行数据，返回「字段名 → 已选中值集合」。
    /// 用户与角色的关联不在列表接口里返回，只能编辑时单独查一次。
    /// </summary>
    [Parameter] public Func<Dictionary<string, JsonElement>, Task<Dictionary<string, List<string>>>>? MultiValueProvider { get; set; }

    /// <summary>
    /// 列表数据发生变化后的回调（新增/编辑/删除成功后触发）。
    /// 左右结构的页面靠它刷新左侧树：树上的名称、图标、子节点数都来自同一批数据，
    /// 只刷新右侧列表会让两边对不上（比如刚改名，树里还是旧名字）。
    /// </summary>
    [Parameter] public EventCallback AfterChanged { get; set; }

    /// <summary>是否显示关键字搜索框（主子结构的子表要关掉：范围已经由主表选中限定）</summary>
    [Parameter] public bool AllowSearch { get; set; } = true;

    /// <summary>
    /// 是否允许「垃圾站」（恢复软删除数据）入口：默认允许，但真正显示还要服务端开关 <c>sys.recycle</c> 打开。
    /// </summary>
    /// <remarks>特殊网格可以关掉（例如在线用户，行数据不是业务数据，恢复没有意义）。</remarks>
    [Parameter] public bool AllowRecycle { get; set; } = true;

    /// <summary>
    /// 行点击回调：把整行数据丢给父组件（主子结构靠它刷新下半部分的子表）。
    /// </summary>
    [Parameter] public EventCallback<Dictionary<string, JsonElement>> RowSelected { get; set; }

    /// <summary>当前高亮的行主键（父组件选中行后回传，用于视觉反馈）</summary>
    [Parameter] public string? SelectedRowKey { get; set; }

    /// <summary>
    /// 选中的行没了时的回调（行被删掉、或换了查询条件后不在当前页）。
    /// </summary>
    /// <remarks>
    /// 主子结构必须接这个回调把父键清掉：否则下半部分会继续按一个已经不存在的父键查明细，
    /// 用户看到的是「父记录删了，明细还挂着」。
    /// </remarks>
    [Parameter] public EventCallback SelectionCleared { get; set; }

    /// <summary>
    /// 首次加载完成后自动选中第一行（主子结构用）：刷新页面/切页签后下半部分的子表
    /// 立刻有数据，不用先手动点一次主表行。
    /// </summary>
    [Parameter] public bool SelectFirstRowOnLoad { get; set; }

    /// <summary>表格可视高度（CSS 值）：单表用固定高度，主子结构上下各占一半</summary>
    [Parameter] public string TableHeight { get; set; } = string.Empty;

    /// <summary>空数据时的引导文案（默认按「有没有查询条件」自动给一句；页面想说得更具体就传这个）。</summary>
    [Parameter] public string? EmptyHint { get; set; }

    /// <inheritdoc />
    protected override void OnParametersSet()
    {
        if (_initialized)
        {
            return;
        }

        _initialized = true;
        BuildFields();
    }

    /// <inheritdoc />
    protected override async Task OnAfterRenderAsync(bool firstRender)
    {
        // 每次渲染后都补一次列宽拖拽手柄：排序、列设置之后 thead 会重建，手柄要重新挂上。
        await InitResizableAsync();
        // 「正在查询 / 暂无数据」覆盖层要钉在「当前可视区」里：.bc-table-wrap 自己就是滚动容器，
        // 绝对定位的覆盖层会跟着内容卷走（网格滚到下面再刷新就看不到加载框）。
        // 覆盖层是这次渲染才挂上的，所以渲染后必须重算一次位置（见 grid.js 的 pinOverlays）。
        await PinGridOverlayAsync();

        if (firstRender)
        {
            // 数据加载放在首次交互式渲染之后：静态预渲染阶段没有 HttpContext，
            // 也拿不到组件认证状态（会话与令牌都在服务端 Redis 里，需要登录 Cookie 才取得到），
            // 在 OnParametersSetAsync 里直接请求框架 API 只会拿到 401。
            _selfRef = DotNetObjectReference.Create(this);
            try
            {
                await LoadMetaAsync();
                await ResolveTransferCodeAsync();
                // 「设为默认 / 恢复出厂」只给管理员：超管或平台身份（与列表按钮的权限判定同源）
                var session = await SessionAccessor.GetAsync();
                _isGridAdmin = session?.IsSuperAdmin == true || session?.IsPlatformUser == true;
                // 垃圾站入口按权限码显隐：ui_recycle:list 已由 DBInit 的权限码补齐种进「系统配置」页签，
                // 角色授权里能勾；超管直通（平台身份不一定是超管，不能拿 _isGridAdmin 顶替）。
                var recycleHidden = new HashSet<string>(session?.HiddenPermissionCodes ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
                _canRecycle = session?.IsSuperAdmin == true
                              || ((session?.PermissionCodes?.Any(x => string.Equals(x, "ui_recycle:list", StringComparison.OrdinalIgnoreCase)) ?? false)
                                  && !recycleHidden.Contains("ui_recycle:list"));
                await LoadPrefsAsync();
                await EnsureQueryRowDictOptionsAsync();
                // 垃圾站入口：开关存在系统配置里（sys.recycle），只在开启时显示「刷新」右侧的按钮
                await LoadRecycleStatusAsync();
                // 网格上方快捷查询控件（SYS_USER_QUERY_PREF）：与列设置分开加载，配置坏了不影响列表
                await LoadQueryPrefsAsync();
                _loading = true;
                await ResolvePermissionsAsync();
                // 恢复上次的查询条件（菜单打开「切换时刷新界面」时不恢复，直接清掉重建）
                await RestoreQueryStateAsync();
                // 消息/外部链接带进来的定位参数（?userCode=xxx）：落到表头查询行，命中就重新查一次，
                // 不能再用上一次缓存的列表行盖住。
                var deepLinked = await ApplyDeepLinkFiltersAsync();
                // 外部带进来的定位关键字优先：通知点进来要直接看到那一条，不能被缓存条件盖住
                var initialKeyword = InitialKeyword?.Trim();
                if (!string.IsNullOrWhiteSpace(initialKeyword))
                {
                    _keyword = initialKeyword;
                    _pageIndex = 1;
                    _restoredFromTabCache = false;
                    await LoadAsync();
                }
                else if (deepLinked)
                {
                    await LoadAsync();
                }
                // 开关没勾时，切页签回来直接用上次的结果渲染，不再白跑一次列表接口
                else if (!await TryRestoreRowsAsync())
                {
                    await LoadAsync();
                }
                _loading = false;
                _loadedSignature = BuildLoadSignature();

                // 外部页面带过来的「直接开新增」（?create=1）：权限判定完再开，没新增权限就不弹
                if (AutoCreate && _canCreate)
                {
                    await OpenFormAsync(null);
                }
            }
            catch (Exception ex)
            {
                // 首次加载链路任何一环炸了（元数据 / 列偏好 / 权限 / 列表接口），都不能把页面卡在「正在查询」上
                System.Console.WriteLine($"[EntityCrud] 首次加载失败：{ex}");
                _error = $"加载失败：{ex.Message}";
                _loading = false;
                _busyOverlay = false;
            }

            _initialLoadDone = true;
            StateHasChanged();
            return;
        }

        // 首次加载还在跑（元数据/权限/恢复现场都没就位）时不要按签名判定「需要重查」，
        // 否则会和首帧那次加载并发，多打一次列表接口
        if (!_initialLoadDone)
        {
            return;
        }

        // 固定过滤条件或外部刷新标记变了（例如左侧菜单树换了父节点）：重新拉一次列表。
        var signature = BuildLoadSignature();
        if (!string.Equals(signature, _loadedSignature, StringComparison.Ordinal))
        {
            _loadedSignature = signature;
            _pageIndex = 1;
            _loading = true;
            // 外部改完数据再触发刷新（例如文件上传成功、左侧树换节点）也留 200ms 给服务端落地
            await DelayRefreshAsync();
            await LoadAsync();
            _loading = false;
            StateHasChanged();
        }

        // 垃圾站弹窗可能是这一帧才挂上的表格（打开 / 翻页 / 换每页条数都会重渲染），
        // 列宽手柄要在 DOM 就位后再挂，所以放在每次渲染之后（脚本内部幂等）。
        await InitRecycleResizableAsync();
    }

    /// <summary>
    /// 当前“查询上下文”的指纹：控制器 + 外部刷新标记 + 固定过滤条件值，
    /// 只在这三者变化时才重新请求，避免每帧轮询。
    /// </summary>
    private string BuildLoadSignature()
    {
        var filterPart = FixedFilters is null || FixedFilters.Count == 0
            ? string.Empty
            : string.Join(";", FixedFilters
                .OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => x.Key + "=" + (x.Value?.ToString() ?? string.Empty)));

        return $"{Controller}|{RefreshKey}|{filterPart}";
    }

    /// <inheritdoc />
    public void Dispose() => _selfRef?.Dispose();
}
