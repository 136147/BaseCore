# BaseCore 对外功能清单

本文档供 AI 在引用 BaseCore NuGet 包的项目中自动获知可用的服务和功能。每个模块列出所有 public 服务接口、实现类、控制器、工具类及其关键方法。

---

## 一、基础设施与启动配置

### 1.1 WebApplicationBuilder 扩展 (BaseCore.Core.Ex)

**文件**: `BaseCore.Core/Ex/WebApplicationBuilderExtensions.cs`

```csharp
// 一键初始化所有基础设施（Redis、JWT、限流、CORS、统一结果等）
builder.AddCustomInit()

// 单独启用 IP 限流（根据配置 IsUseIpRateLimit 判断）
builder.AddIpRateLimit()

// 单独注册 Redis 连接（IConnectionMultiplexer 单例 + 分布式缓存）
builder.AddRedis()
```

### 1.2 WebApplication 扩展 (BaseCore.Core.Ex)

**文件**: `BaseCore.Core/Ex/WebApplicationExtensions.cs`

```csharp
// 配置中间件管道（ForwardedHeaders → CORS → Auth → 雪花ID → 限流 → DB初始化 → Routing → Controllers）
app.AddCustomInit()

// 启用限流中间件
app.AddIpRateLimit()
```

### 1.3 统一 API 响应格式

**`CustomUnifyResultProvider`** (`BaseCore.Core/Provider/`) — 实现 `IUnifyResultProvider`，所有 API 返回统一包装为：

```json
{ "code": 200, "succeeded": true, "data": {...}, "message": "...", "timestamp": 1700000000 }
```

### 1.4 JWT 认证处理器

**`JwtHandler`** (`BaseCore.Core/Middle/`) — 继承 `AppAuthorizeHandler`：
- 放行 OPTIONS 预检请求
- 验证 JWT 签名和有效期
- 检查 Redis 登录缓存是否存在
- 自动刷新 Token（`JWTEncryption.AutoRefreshToken`）
- Token 刷新次数超限时强制下线
- 防盗用校验（Token 与缓存一致性）

### 1.5 分布式锁+事务拦截器

**`[DlsTranLock]`** (`BaseCore.Core/Filter/DlsTranLockAttribute.cs`) — 作用在方法上的特性：
- 先获取 Redis 分布式锁，再开启 SqlSugar 数据库事务
- 成功提交事务，失败回滚，finally 释放锁
- 支持重试机制、等待模式
- 配置项：`Key`（锁模板）、`TimeoutSeconds`、`RetryCount`、`ErrorMessage`

**`DlsTranProxy`** (`BaseCore.Core/Proxy/`) — AOP 动态代理，自动拦截标记了 `[DlsTranLock]` 的方法

---

## 二、Redis 服务体系

### 继承结构

```
RedisService (IScoped)
 ├── UserCacheService      (UserDb, 菜单/权限缓存)
 ├── DistributedLockService (DlsDb, 分布式锁)
 ├── SequenceService       (DlsDb, 流水号原子操作)
 ├── CaptchaService        (CaptchaDb, 验证码缓存)
 └── LoginCacheService     (LoginDb, 登录态管理)
```

### 2.1 RedisService — 核心 Redis 操作

**注入方式**: `RedisService` 实现 `IScoped`，直接注入或通过子类注入。

**基础键值**:
```csharp
Task<string?> GetStringAsync(string key)
Task<bool> SetStringAsync(string key, string value)
Task<bool> SetTTLAsync(string key, string value, int expirySeconds)
Task<bool> SetIfNotExistsAsync(string key, string value, int? expirySeconds) // SETNX

// 对象序列化
Task<bool> SetObjectAsync<T>(string key, T value, int? expirySeconds)
Task<T?> GetObjectAsync<T>(string key)

// 批量操作
Task<string?[]> GetStringsAsync(params string[] keys)
Task<long> DeleteKeysAsync(params string[] keys)
```

**键管理**:
```csharp
Task<bool> KeyExistsAsync(string key) / KeyExists(string) (同步)
Task<bool> DeleteKeyAsync(string key)
Task<TimeSpan?> GetKeyTTLAsync(string key)
Task<bool> SetKeyExpiryAsync(string key, int expirySeconds)
Task<bool> RemoveKeyExpiryAsync(string key)  // PERSIST
Task<string[]> GetKeysAsync(string pattern)
```

**计数器**:
```csharp
Task<long> IncrementAsync / IncrementByAsync(string key, long step)
Task<long> DecrementAsync / DecrementByAsync(string key, long step)
Task<double> IncrementByFloatAsync(string key, double step)
```

**Hash**:
```csharp
Task<bool> HashSetAsync(string hashKey, string field, string value)
Task HashSetBatchAsync(string hashKey, Dictionary<string,string> entries)
Task<string> HashGetAsync(string hashKey, string field)
Task<Dictionary<string,string>> HashGetAllAsync(string hashKey)
Task<long> HashDeleteAsync(string hashKey, params string[] fields)
Task<bool> HashExistsAsync(string hashKey, string field)
Task<long> HashIncrementAsync(string hashKey, string field, long step=1)
```

**List**:
```csharp
Task<long> ListLeftPushAsync / ListRightPushAsync(string key, string value)
Task<string?> ListLeftPopAsync / ListRightPopAsync(string key)
Task<string[]> ListRangeAsync(string key, int start=0, int stop=-1)
Task<long> ListLengthAsync(string key)
```

**Set**:
```csharp
Task<bool> SetAddAsync(string key, string value)
Task<long> SetAddBatchAsync(string key, params string[] values)
Task<string[]> SetMembersAsync(string key)
Task<bool> SetContainsAsync(string key, string value)
Task<bool> SetRemoveAsync(string key, string value)
Task<string?> SetRandomMemberAsync(string key)
```

**SortedSet**:
```csharp
Task<bool> SortedSetAddAsync(string key, string value, double score)
Task<long> SortedSetAddBatchAsync(string key, Dictionary<string,double> entries)
Task<string[]> SortedSetRangeByScoreAsync(string key, double min, double max)
Task<double?> SortedSetScoreAsync(string key, string value)
Task<double> SortedSetIncrementAsync(string key, string value, double step=1)
Task<bool> SortedSetRemoveAsync(string key, string value)
```

**分布式锁**:
```csharp
Task<bool> AcquireLockAsync(string lockKey, string lockValue, int expiryMs=30000)
Task<bool> ReleaseLockAsync(string lockKey, string lockValue)
Task<bool> ExtendLockAsync(string lockKey, string lockValue, int additionalMs=30000)
Task<string?> QueryLockAsync(string lockKey)
// 推荐：自动获取+执行+释放
Task<bool> TryLockAsync(string lockKey, int expiryMs, Func<Task> action)
// 带重试
Task<string?> AcquireLockWithRetryAsync(string lockKey, int expiryMs=30000, int retry=3, int delayMs=100)
```

**发布订阅**:
```csharp
Task<long> PublishAsync(string channel, string message)
Task SubscribeAsync(string channel, Action<RedisChannel, RedisValue> handler)
Task SubscribePatternAsync(string pattern, Action<RedisChannel, RedisValue> handler) // PSUBSCRIBE
Task UnsubscribeAsync(string channel)
Task UnsubscribeAllAsync()
```

**管道/事务/工具**:
```csharp
IBatch CreateBatch()
ITransaction CreateTransaction()
static string GenerateKey(params string[] parts)  // "a:b:c"
Task<bool> FlushDatabaseAsync()  // 清空当前库，慎用
```

**公开属性**: `RedisDb` (IDatabase)、`Server` (IServer) — 可直接执行原生 StackExchange.Redis 命令

### 2.2 RedisHashExtensions — 对象↔Hash 映射

**命名空间**: `BaseCore`

```csharp
// 对象存为 Hash（属性→HashEntry，复杂类型 JSON 序列化）
static Task<bool> HashSetObjectAsync<T>(this IDatabase db, string key, T obj, TimeSpan? expiry)
static bool HashSetObject<T>(this IDatabase db, string key, T obj, TimeSpan? expiry)  // 同步

// 从 Hash 还原对象
static Task<T?> HashGetObjectAsync<T>(this IDatabase db, string key) where T : class, new()
static T? HashGetObject<T>(this IDatabase db, string key) where T : class, new()  // 同步

// 单字段操作
static Task<TField?> HashGetFieldAsync<TField>(this IDatabase db, string key, string fieldName)
static TField? HashGetField<TField>(this IDatabase db, string key, string fieldName)  // 同步
static Task<bool> HashUpdateFieldAsync(this IDatabase db, string key, string fieldName, object value)
```

### 2.3 RedisChannelHelper — Redis 频道创建

**命名空间**: `BaseCore`

```csharp
static RedisChannel Literal(string channelName)          // 精确匹配
static RedisChannel Pattern(string pattern)              // 模式匹配 (*, ?, [])
static RedisChannel KeySpaceChannel(string key, int db)  // 键空间通知
static RedisChannel KeyEventChannel(KeyNotificationType type, int? db)
static RedisChannel UserNotificationChannel(long userId, string type="all")
static RedisChannel OrderEventChannel(long orderId)
static RedisChannel ChatRoomChannel(string roomId)
static RedisChannel GlobalNotificationPattern()
```

### 2.4 UserCacheService — 用户/菜单/权限缓存

**注入**: `UserCacheService` (IScoped)

```csharp
// 菜单缓存
Task<bool> SetMenuCache(string tenantId, decimal menuId, object value)
Task<T?> GetMenuCache<T>(string tenantId, decimal menuId)

// 菜单配置项缓存
Task<bool> SetMenuConfigCache(string tenantId, decimal menuId, object value)
Task<T?> GetMenuConfigCache<T>(string tenantId, decimal menuId)

// 用户-菜单配置缓存
Task<bool> SetUserMenuCache(string tenantId, string userId, object value)
Task<T?> GetUserMenuCache<T>(string tenantId, string userId)

// 角色权限缓存
Task<bool> SetRolePermisionCache(string tenantId, decimal roleId, object value)
Task<T?> GetRolePermisionCache<T>(string tenantId, decimal roleId)

// 用户权限缓存
Task<bool> SetUserPermisionCache(string tenantId, decimal userId, object value)
Task<T?> GetUserPermisionCache<T>(string tenantId, decimal userId)
```

### 2.5 SequenceService — 原子流水号

```csharp
// Lua 脚本原子执行 INCRBY + 首次 EXPIRE
Task<long> IncrWithExpireAsync(string key, int count, int ttlSeconds)
```

### 2.6 DistributedLockService

通用分布式锁服务，继承 `RedisService` 的全部锁方法，使用 DlsDb 数据库。

---

## 三、配置与工具类 (BaseCore.Dependencies)

### 3.1 AppSettingsConfigHelper — 配置读取

**命名空间**: `BaseCore`，静态类

| 属性 | 配置键 | 说明 |
|------|--------|------|
| `RedisConnStr` | `Redis:ConnectionString` | Redis 连接串 |
| `LoginDb` | `Redis:LoginDb` | 登录缓存库号 (默认1) |
| `CaptchaDb` | `Redis:CaptchaDb` | 验证码库号 (默认2) |
| `DlsDb` | `Redis:DlsDb` | 分布式锁库号 (默认3) |
| `DlsDbTime` | `Redis:DlsDbTime` | 锁超时分钟数 |
| `SequenceDb` | `Redis:SequenceDb` | 流水号库号 (默认4) |
| `UserDb` | `Redis:UserDb` | 用户缓存库号 (默认5) |
| `UserDbTime` | `Redis:UserDbTime` | 用户缓存过期分钟数 |
| `UserTokenRfTime` | `Redis:UserTokenRfTime` | Token刷新次数上限 |
| `WorkerId` | `IdGenerator:WorkerId` | 雪花ID WorkerId |
| `IsUseIpRateLimit` | `IpRateLimiting:Use` | 是否启用限流 |
| `EsUrl` / `EsIndexName` | `Elasticsearch:*` | ES 配置 |
| `Neo4jUrl` / `Neo4jUser` / `Neo4jPassword` / `Neo4jDatabase` | `Neo4j:*` | Neo4j 配置 |

### 3.2 JWTConfigHelper — JWT 配置

**命名空间**: `BaseCore`，静态类

```csharp
int ExpiredTime       // JWTSettings:ExpiredTime — Token 过期时间（分钟）
int RfExpiredDay      // JWTSettings:RfExpiredDay — RefreshToken 过期天数
int RedisExpiredTime  // 计算: RfExpiredDay * 24 * 60
```

### 3.3 LogSaveHelper — 文件日志

**命名空间**: `LogHelper`，静态类，异步队列写入 `Data/` 目录

```csharp
// 错误日志
LogSaveHelper.LogSaveError(Exception ex, string msg2="")
LogSaveHelper.LogSaveError(string msg1, string msg2="")

// 调试日志
LogSaveHelper.LogSaveDebug(string method, string msg="")

// 性能日志
LogSaveHelper.LogSaveRecordPerformance(string method, long ms)

// 系统数据日志
LogSaveHelper.LogSysData(string field, string value)

// 超时/JS/检测/离线日志
LogSaveHelper.LogSaveTimeOut(...) / LogSaveJSLog(...) / LogSaveTestNet(...) / LogSaveOfflineData(...)

// 计时
LogSaveHelper.StartTiming(Stopwatch sw, string name="T1")
await LogSaveHelper.StopTiming(Stopwatch sw, string name="T1")
```

### 3.4 SnowflakeIdConfigurator — 雪花 ID

**命名空间**: `BaseCore`

```csharp
SnowflakeIdConfigurator.Init()   // 启动时调用，初始化 YitIdHelper
// WorkerId 优先从配置 IdGenerator:WorkerId 读取，失败则从 MAC 地址生成
// 之后可直接使用 YitIdHelper.NextId() 生成分布式 ID
```

### 3.5 CaptchaGenerator — 图形验证码

**命名空间**: `BaseCore`

```csharp
var captcha = new CaptchaGenerator().Generate(width:200, height:80, codeLength:4);
// captcha.Code         — 验证码文本
// captcha.Base64Image  — "data:image/png;base64,..."
// captcha.ImageBytes   — byte[]
```

### 3.6 DescHelper — 描述获取

```csharp
// 获取常量/枚举描述，优先 [Description]，其次 XML 注释，最后字段名
"某值".GetDescription<MyConstants>()
```

### 3.7 TokenEnum — Token 常量定义

**命名空间**: `BaseCore`

```csharp
TokenEnum.TokenHeader = "access-token"     // 响应头中的 Token
TokenEnum.RfTokenHeader = "x-access-token" // 响应头中的 RefreshToken
TokenEnum.Authorization = "Authorization"
TokenEnum.SplitStr = "|"                  // JWT Claim 中多值分隔符
TokenEnum.UserId / TenantId / RoleIds / MenuIds / DeviceType / PermissionIds / OnlineId
TokenEnum.PlatformRoleIds / PlatformMenuIds / PlatformPermissionIds
```

---

## 四、数据访问层 (BaseCore.DBCore)

### 4.1 实体基类继承链

```
IDeleded (IsDeleted)
ITenantInfo (TenantId, OrgId)
  └── BaseEntity (Id, IsDeleted, IsEnabled, CreatedId/Time, UpdatedId/Time, Att1-3, Num1-3, Date1-3)
        └── BaseModel (CreatedUser/By, UpdatedUser/By 导航属性)
              ├── BaseCode (Code, Name, Code+TenantId 唯一索引)
              ├── BaseMst (MstId — 主子表子表)
              │     └── BaseMstCode (Code, Name)
              └── 所有业务实体
```

### 4.2 泛型服务基类

**`IBaseServiceT<TDb, TSave, TOut, TSearch>`** — CRUD 基础接口 (IScoped)

```csharp
Task<bool> AddAsync(TSave data)
Task<decimal> AddRtIdAsync(TSave data)          // 新增并返回ID
Task<bool> Adds(List<TSave> data)
Task<bool> UpdAsync(TSave data)
Task<bool> UpdsAsync(List<TSave> data)
Task<bool> DelByIdsAsync(List<decimal> ids)
Task<TOut> GetByIdAsync(decimal id)
Task<List<TOut>> GetListAsync(TSearch data, bool withTenant=true)
Task<PagedRes<TOut>> GetPageListAsync(TSearch data, bool withTenant=true)
Task<List<TOut>> GetListByIdsAsync(List<decimal> ids)
```

**`BaseServiceT<TDb, TSave, TOut, TSearch>`** — CRUD 实现类

```csharp
// 可重写的检查虚方法
protected virtual Task<(bool,string)> AddCheckBefore(TSave data)
protected virtual Task<(bool,string)> AddCheckAfter(TSave data)
protected virtual Task<(bool,string)> UpdCheckBeforeAsync(TSave data)
protected virtual Task<(bool,string)> DelCheckBeforeAsync(List<decimal> ids)

// 工具
List<List<T>> GetBatch<T>(List<T> ids, int count=200)  // 分批处理
```

**`IBaseMstServiceT<TDb, TSave, TObjSave, TOut, TSearch>`** — 主子表接口

```csharp
// 继承 IBaseServiceT 全部方法，额外增加：
Task<List<TOut>> GetByMstId(decimal mstId)
Task<bool> DelByMstId(decimal mstId)
Task<bool> AddMst(TSave data)     // 新增子表列表
Task<bool> SaveMst(TSave data)    // 全量保存（增+改+删）
```

**`BaseMstServiceT`** — 主子表实现类（继承 BaseServiceT + 实现 IBaseMstServiceT）

### 4.3 UserContextService — 用户上下文

**注入**: `UserContextService` (IScoped)

```csharp
decimal UserId { get; set; }
string TenantId { get; set; }
DeviceTypeEnum DeviceType { get; set; }
bool IsTran { get; }

void InitData(decimal userId, string tenantId, DeviceTypeEnum deviceType)
void SetTran(bool isTran)
```

### 4.4 SqlSugarUnitOfWork — 工作单元

实现 `IUnitOfWork`，管理 SqlSugar 事务的 Begin/Commit/Rollback/Dispose。

### 4.5 数据库初始化

```csharp
// 自动建表（当配置 InitDB=true 时）
DBInit.InitDBTable()

// 手动获取新 DB 实例（需自行释放）
using var db = ConnInit.GetDbNew();

// 注册 SqlSugar AOP
services.DBAopInit()  // SQL日志、错误日志、软删除过滤器
```

### 4.6 关键查询扩展方法

**命名空间**: `BaseCore.DBCore.Domain.Ex`

```csharp
// SqlSugar 查询扩展
query.NotDel<T>()          // 过滤 IsDeleted
query.IsActived<T>()        // 过滤 IsEnabled
query.WithTenant<T>(bool)   // 租户过滤
query.WithMstId<T>(decimal) // 主表ID过滤
query.AddUser<T>()          // 包含 CreatedUser/UpdatedUser 导航

// 动态条件查询
search.ToConditionalModels() // BaseSearch → SqlSugar ConditionalModels
search.ToOrderByModels()

// 分页
query.ToPageListAsync<T>(BaseSearch search)

// CodeFirst 建表
db.InitTablesWithSugarTables(List<Assembly> assemblies)
```

### 4.7 通用数据模型

| 类 | 说明 |
|----|------|
| `BaseSearch` | 查询基类 — `PageIndex`, `PageSize`, `QueryParams`, `All` |
| `QueryParams` | 动态查询参数 — `List<FiledParam>` |
| `FiledParam` | 字段条件 — `FiledName`, `FiledValue`, `ConditionalType`, `IsDesc` |
| `PagedRes<T>` | 分页结果 — `PageIndex`, `PageSize`, `TotalCount`, `TotalPages`, `Datas`, `HasPrev`, `HasNext` |
| `ApiRepData<T>` | API 统一返回 — `Code`, `Succeeded`, `Data`, `Message`, `Timestamp` |
| `DBConnModel` | 数据库连接配置 — `Tenant`, `ConnectionString`, `DbType` |

### 4.8 枚举类型

| 枚举 | 值 | 说明 |
|------|-----|------|
| `SysMenuEnum` | 菜单=0, 页签=1, 按钮=2 | 菜单类型 |
| `SysUserEnum` | WaitAudit, Normal, Disabled, Locked | 用户状态 |
| `SysUserTypeEnum` | TenantUser=0, PlatformAdmin=1, SuperAdmin=2 | 用户类型 |
| `SysTenantEnum` | 待审核=0, 启用=1, 试用中=2, 已过期=3, 已禁用=4, 已注销=5 | 租户状态 |
| `DeviceTypeEnum` | Web=1, Ios=2, Android=3, Pc=4, TV=5, PAD=6, Sys=7 | 设备类型 |
| `OnlineStatusEnum` | Online=1, Offline=2 | 在线状态 |
| `GenderEnum` | Male=0, Female=1 | 性别 |
| `ResetTypeEnum` | None=0, Daily=1, Monthly=2, Yearly=3 | 流水号重置策略 |
| `SysRoleTypeEnum` | TenantRole=0, PlatformRole=1 | 角色类型 |
| `NetworkTypeEnum` | Wifi=1, FourG=2, FiveG=3, Ethernet=4 | 网络类型 |
| `DdEnum` | Y, N | 是否删除常量 |
| `EdEnum` | Y, N | 是否启用常量 |

### 4.9 工具类

```csharp
// 密码哈希 (PBKDF2+SHA256, 格式: salt:hash)
string hash = PasswordHelper.HashPassword("123456")
bool ok = PasswordHelper.VerifyPassword("123456", storedHash)

// HTTP 上下文提取
HttpContextHelper.RequestIpv4 / RequestIpv6   // 请求IP
HttpContextHelper.UserId                       // Token 中的用户ID
HttpContextHelper.TenantId                     // Token 中的租户ID
HttpContextHelper.DeviceType                   // Token 中的设备类型

// 类型转换
value.ToDecimal() / .ToDecimalN()              // 安全转 decimal
value.ToString() / .ToStringN()                // 安全转 string
obj.ConvertTo<T>()                             // JSON 类型转换

// 日期格式化
dt.ToDString(DateTimeFormatType.ChineseDateTime)
dt.ToFriendlyRelativeTime()                    // "2分钟前"
dt.ToCustomString(includeMilliseconds:true)

// 枚举扩展
enumValue.GetDescription()                     // 获取 [Description]
intValue.ToEnum<MyEnum>()
intValue.ToNullableEnum<MyEnum>()
nullable.EnsureNotNull()

// 类型结构比对
TypeStructureComparer.AreStructuresEqual<T1, T2>()
```

---

## 五、业务服务层 (BaseCore.Base)

### 5.1 租户端授权

**接口**: `IAuthService` (ITransient)

```csharp
Task<LoginOutDto> Login(LoginDto data)        // 登录 → 返回 Token/RfToken/用户/角色/权限/菜单
Task<bool> Logout()                            // 登出 → 清理缓存+在线表
Task<bool> Register(RegisterDto data)          // 注册新用户
Task<LoginOutDto> Validate(ValidateReqDto data) // 校验 Token 有效性
```

### 5.2 平台端授权

**接口**: `IPlatAuthService` (ITransient)

```csharp
Task<PlatLoginOutDto> Login(PlatLoginDto data) // 平台管理员登录
Task<bool> Logout()                             // 平台管理员登出
```

### 5.3 流水号服务

**接口**: `ISysNumberRuleService` (继承 IBaseServiceT)

```csharp
// 继承标准 CRUD 方法 + 额外方法：
Task<NumberSequenceOutDto> GenerateAsync(NumberSequenceReqDto data)
// 使用 Redis Lua 脚本原子生成，支持按日/月/年/永不重置
```

### 5.4 系统业务服务清单 (IScoped)

所有 Sys* 服务均继承 `IBaseServiceT` 或 `IBaseMstServiceT`，拥有标准 CRUD 方法，额外扩展方法如下：

| 接口 | 基类型 | 额外方法 |
|------|--------|---------|
| `ISysUserService` | BaseServiceT | `GetSysUsers()`, `CheckByLogin(LoginDto)`, `CheckByAccount(LoginDto)`, `CheckByPsw(LoginDto)`, `GetByAccount(LoginDto)`, `GetWaitAudits(SearchDto)`, `RegisterAsync(RegisterDto)` |
| `ISysRoleService` | BaseServiceT | `CheckIsAdmin(List<decimal> ids)` |
| `ISysRoleUserService` | BaseServiceT | `GetRoleIdsByUserId(decimal userId)` → `(List<decimal> Ids, bool IsSuperAdmin)` |
| `ISysMenuService` | BaseMstServiceT | `GetPermissionCodesByIds(...)`, `JsonToObj(...)`, `GetAllTypes()`, `SaveUserMenuConfigs(...)`, `GetMenuConfigItemsByUserId(...)`, `SaveMenuConfigs(...)`, `GetMenuConfigItems(...)` |
| `ISysMenuConfigService` | BaseMstServiceT | — (纯 CRUD) |
| `ISysMenuConfigUserService` | BaseMstServiceT | `GetMenuIdByUserId(decimal userId, decimal menuId)` |
| `ISysOrgService` | BaseMstServiceT | — (纯 CRUD) |
| `ISysTenantService` | BaseServiceT | `GetByTenantId(string? tenantId)` |
| `ISysTenantUserService` | BaseServiceT | `CheckUserHasPermision()` |
| `ISysConfigService` | BaseServiceT | — (纯 CRUD) |
| `ISysParamService` | BaseMstServiceT | — (纯 CRUD) |
| `ISysParamTypeService` | BaseMstServiceT | — (纯 CRUD) |
| `ISysOnlineService` | BaseServiceT | `GetOnlineUserAsync(userId, type)`, `UpdTokenAsync(id, token, rfToken)`, `Offline(id)`, `GetOnlineByIp(ip)`, `CheckAnddelIpLogins(ip)` |
| `ISysPermisionService` | 独立(ITransient) | `GetUserMenus()` — 聚合用户+角色的菜单权限列表 |
| `ISysRolePermissionService` | BaseMstServiceT | `GetListByRoleIds(List<decimal>)`, `GetRolePermissions(List<decimal>)` (带缓存) |
| `ISysUserPermissionService` | BaseMstServiceT | `GetUserPermissions()` (带缓存) |
| `IApiAccessLogService` | BaseServiceT | — (纯 CRUD，API 访问日志) |
| `ISysNumberLogService` | BaseServiceT | — (纯 CRUD，流水号审计日志) |

### 5.5 平台管理服务清单 (ITransient)

| 接口 | 基类型 | 额外方法 |
|------|--------|---------|
| `IPlatConfigService` | BaseServiceT | `GetValueByCode(string code)`, `GetListByGroup(string groupName)` |
| `IPlatMenuService` | BaseServiceT | `GetTreeAsync()` — 获取平台菜单树 |
| `IPlatRoleService` | BaseServiceT | — (重写删除检查，禁止删系统内置角色) |
| `IPlatRolePermissionService` | BaseServiceT | `GetListByRoleIds(List<decimal> roleIds)` |
| `IPlatRoleUserService` | BaseServiceT | `GetRoleIdsByUserId(decimal userId)`, `GetRolesByUserId(decimal userId)` → `(Ids, IsSuperAdmin)` |

### 5.6 控制器路由约定

所有控制器通过 Furion `IDynamicApiController` 自动注册，方法名决定 HTTP 动词：

| 方法前缀 | HTTP 动词 |
|----------|----------|
| `Post*/Add*/Create*/Insert*/Submit*/Change*` | POST |
| `Get*/Find*/Fetch*/Query*` | GET |
| `Put*/Update*` | PUT |
| `Delete*/Remove*` | DELETE |
| `Patch*` | PATCH |
| 其他 | POST (默认) |

---

## 六、实体模型速览

### 6.1 系统架构实体

| 实体 | 表名 | 基类 | 关键字段 |
|------|------|------|---------|
| `SysUser` | SYS_USER | BaseModel | UserCode, UserName, NickName, Password, Salt, Email, Phone, Status, UserType |
| `SysUserConfig` | SYS_USER_CONFIG | BaseMst | Password(明文备份) |
| `SysRole` | SYS_ROLE | BaseModel | Name, IsSys, IsSuperAdmin, RoleType |
| `SysRoleUser` | SYS_ROLE_USER | BaseModel | RoleId, UserId |
| `SysMenu` | SYS_MENU | BaseMst | Code, Name, PermissionCode, Path, Icon, Type, IsVisible, OrderNo |
| `SysMenuConfig` | SYS_MENU_CONFIG | BaseMst | FieldName, DisplayName, FieldType, ColumnWidth, IsRequired |
| `SysMenuConfigUser` | SYS_MENU_CONFIG_USER | BaseMst | MenuConfigId, MenuId, IsVisible |
| `SysOrg` | SYS_ORG | BaseMstCode | OrgLevel, OrgPath, Description, Children, Parent |
| `SysTenant` | SYS_TENANT | BaseCode | Code, Name, RegionCode, Status, DbConnectionString, DbType |
| `SysTenantUser` | SYS_TENANT_USER | BaseModel | UserId, TenantDbId |
| `SysConfig` | SYS_CONFIG | BaseCode | Code, Name, Value |
| `SysOnline` | SYS_ONLINE | BaseModel | UserId, Token, RefreshToken, LoginTime, OnlineStatus, ClientIp |
| `SysParam` | SYS_PARAM | BaseMstCode | Code, Name, Value, Description |
| `SysParamType` | SYS_PARAM_TYPE | BaseMstCode | Code, Name |
| `SysRolePermission` | SYS_ROLE_PERMISSION | BaseMst | MenuId, PermissionCode(只读) |
| `SysUserPermission` | SYS_USER_PERMISSION | BaseMst | MenuId, PermissionCode(只读) |
| `SysNumberRule` | SYS_NUMBER_RULE | BaseCode | Prefix, Suffix, DateFormat, SequenceDigit, ResetType |
| `SysNumberLog` | SYS_NUMBER_LOG | BaseEntity | RuleCode, StartNumber, EndNumber, Nums |
| `SysTable` | SYS_TABLE | BaseMstCode | Type, Format, OrderNo |
| `SysTableConfig` | SYS_TABLE_CONFIG | BaseMst | 待扩展 |
| `ApiAccessLog` | API_ACCESS_LOG | BaseEntity | 待扩展 |

### 6.2 平台管理实体

| 实体 | 表名 | 基类 | 关键字段 |
|------|------|------|---------|
| `PlatConfig` | PLAT_CONFIG | BaseModel | Code, Name, Value, GroupName |
| `PlatMenu` | PLAT_MENU | BaseMst | Code, Name, PermissionCode, Path, Icon, Type |
| `PlatRole` | PLAT_ROLE | BaseModel | Name, Code, IsSys, IsSuperAdmin |
| `PlatRolePermission` | PLAT_ROLE_PERMISSION | BaseMst | MenuId, PermissionCode(只读) |
| `PlatRoleUser` | PLAT_ROLE_USER | BaseModel | UserId, RoleId |

---

## 七、ASP.NET Core 启动模板

引用 BaseCore 包后，Program.cs 最小启动模板：

```csharp
var builder = WebApplication.CreateBuilder(args);

builder.AddServiceDefaults();    // Aspire 健康检查、OTel、服务发现、弹性
builder.Services.AddOpenApi();   // OpenAPI/Swagger
builder.AddCustomInit();         // ⬅ BaseCore 全部基础设施

var app = builder.Build().UseDefaultServiceProvider();

if (app.Environment.IsDevelopment()) app.MapOpenApi();

app.AddCustomInit();             // ⬅ BaseCore 中间件管道
app.MapDefaultEndpoints();       // /health, /alive
app.Run();
```

appsettings.json 需要的配置节点：

```json
{
  "JWTSettings": { "ExpiredTime": 120, "RfExpiredDay": 7 },
  "Redis": {
    "ConnectionString": "127.0.0.1:6379,defaultDatabase=0",
    "LoginDb": 1, "CaptchaDb": 2, "DlsDb": 3, "SequenceDb": 4, "UserDb": 5,
    "DlsDbTime": 3, "UserDbTime": 720, "UserTokenRfTime": 10
  },
  "DBConfig": [
    { "Tenant": "DefaultDb", "ConnectionString": "...", "DbType": "PostgreSQL" }
  ],
  "IdGenerator": { "WorkerId": 1 },
  "InitDB": true
}
```
