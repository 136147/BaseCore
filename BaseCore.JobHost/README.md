# BaseCore.JobHost

独立运行的定时任务宿主：**Quartz 调度 + 任务管理页面 + JSON API 都在同一个进程里，直连 BaseCore 用的那个数据库**，
不再通过 HTTP 从 BaseCore 拉任务、也不再回传执行结果。

- 只读写已有的 `SYS_JOB` / `SYS_JOB_LOG` / `SYS_TENANT` 三张表，不建表、不改表结构。
- 不引用 BaseCore 的其它工程（自带一套与实体列名一致的 POCO），因此不会把整栈拖进来。
- 同一套 `AddBaseCoreJobHost()` 扩展方法仍可供 BaseCore 进程内托管调度器（`JobHost:AutoStart=true`），
  那种情况下**不会注册任何 HTTP 端点**。

## 启动方式

独立运行（开发）：

```powershell
dotnet run --project BaseCore.JobHost
```

发布后直接跑 exe：

```powershell
dotnet publish BaseCore.JobHost -c Release -o out\jobhost
out\jobhost\BaseCore.JobHost.exe
```

- 默认监听 **http://127.0.0.1:5299**（`JobHost:Urls`，多个地址用 `;` 或 `,` 分隔）。
- 配置文件名固定为 **`jobhost.appsettings.json`**（不能叫 `appsettings.json`：会和 BaseCore 的发布目录撞名）。
  程序目录下同时带有 `jobhost.appsettings.Development.json`（把 `JobHost:Enabled` 打开）与 `jwt.json`（JWT 签名配置）。
- `JobHost:Enabled=false` 时进程打印提示后**直接退出**，适合「只由 BaseCore 进程内托管」的部署。
- 日志里会打印实际监听地址、数据库类型与（密码已掩码的）连接串，便于确认连的是哪个库。

## 配置项（`jobhost.appsettings.json` 的 `JobHost` 节）

| 键 | 默认值 | 说明 |
| --- | --- | --- |
| `Enabled` | `false` | 独立运行的开关；`false` 时进程直接退出并打印提示 |
| `AutoStart` | `false` | 供 BaseCore 读取：为 `true` 时 BaseCore 进程内调用 `AddBaseCoreJobHost` |
| `Urls` | `http://127.0.0.1:5299` | 监听地址，多个用 `;` 或 `,` 分隔 |
| `ConnectionString` | `Server=localhost;Database=BaseCoreDb;User Id=ywz;Password=1234;` | 与 BaseCore 同一个库 |
| `DbType` | `PostgreSQL` | 映射到 SqlSugar `DbType`（支持 PostgreSQL/MySql/SqlServer/Oracle/Sqlite 及常见别名） |
| `ApiBaseUrl` | `http://127.0.0.1:5199` | 任务 URL 以 `/` 开头时，按它拼成绝对地址 |
| `BaseCoreBaseUrl` | `http://127.0.0.1:5199` | 登录页代理调用 `/api/auth/login`、票据兑换用的 BaseCore 站点地址 |
| `JwtFile` | `jwt.json` | 相对程序目录的 JWT 签名配置（与 `BaseCore.Core/jwt.json` 同内容） |
| `PollIntervalSeconds` | `30` | 轮询数据库同步 Quartz 任务的间隔 |
| `MaxConcurrency` | `4` | Quartz 线程池并发 |
| `DefaultTimeoutSeconds` | `30` | 任务未配置超时时的默认值 |
| `DefaultRetryCount` | `0` | 任务未配置重试时的默认值 |
| `Token` / `TenantId` | 空 | 保留的兼容配置项（旧的 HTTP 对接方式用），新链路不再使用 |

## 进入方式

### 1. 登录页（用户名密码）

浏览器打开 <http://127.0.0.1:5299/> → 填「租户编码 / 账号 / 密码」→ 服务端代理调用 BaseCore 的
`POST {BaseCoreBaseUrl}/api/auth/login`（body：`{ tenantId, account, password, deviceType: 1, timestamp }`），
拿到令牌后由本服务**再次验签**并写入加密 Cookie（`bc_jobhost_token`），跳转到 `/jobs`。

### 2. 页面地址带令牌（后台菜单直接配 URL）

```
http://127.0.0.1:5299/jobs?token=<BaseCore JWT>
```

服务端用 `jwt.json` 的对称密钥校验签名与过期时间，取 `TenantId` claim 作为当前租户，**不要求已登录 Cookie**；
校验通过后顺手写一次加密 Cookie，并把地址里的 `token` 去掉（302）；令牌无效直接 401 + 中文提示。

### 3. BaseCore 后台「外部应用承载页」票据（推荐：令牌不落地址栏）

后台菜单把 `SYS_APP.AppUrl` 配成 JobHost 站点地址（例如 `http://127.0.0.1:5299`）、菜单路由配 `/jobs`，
承载页打开 `http://127.0.0.1:5299/jobs` 并通过 `#Ticket=xxx` 或 `postMessage({type:'bc-extapp-ticket', ticket})` 投递一次性票据。
页面收到后：

1. 由**浏览器直接** `POST {BaseCoreBaseUrl}/api/ExtAppTicket/Exchange`（body `{ ticket }`，`[AllowAnonymous]`），
   返回里的 `token` 就是要用的 JWT；
2. 令牌存 `sessionStorage` 并 `history.replaceState` 清掉 hash，再 `POST /api/session` 换成加密 Cookie；
3. 主动给 `window.parent` 发一次 `postMessage({type:'bc-extapp-ready'}, '*')`，承载页据此收起 loading。

> **部署注意**：票据绑定了「菜单所属应用地址」，兑换时 BaseCore 会校验请求 `Origin` 必须与之一致。
> 所以 JobHost 站点地址必须与菜单所属应用的地址完全一致（scheme + host + port），且 BaseCore 侧要允许该来源
> 跨域（CORS）。若 JobHost 与 BaseCore 不同源又没有配 CORS，票据兑换会被浏览器预检挡住。

## 页面与 API

- `/`、`/login`：登录页；`/jobs`：任务列表；`/health`：健康检查。
- `GET /api/jobs`：当前租户任务列表（平台身份/PLATFORM 租户可见全部并带租户列）。
- `POST /api/jobs/save`：新增/编辑（校验 Cron、URL、HTTP 方法、授权方式、超时 1-600、重试 0-10、编码唯一）。
- `POST /api/jobs/delete`：软删除（同时停用，调度里会被移除）。
- `POST /api/jobs/toggle`：启用/停用。
- `POST /api/jobs/run`：立即执行一次（`{ id }`，Id 用字符串传，避免 JS 大整数精度丢失）。
- `GET /api/jobs/logs?jobId=`：该任务最近 100 条执行明细。
- `POST /api/login`、`POST /api/session`、`POST /api/logout`：登录代理、令牌换会话、退出。

写操作保存成功后会**立即同步一次调度器**，失败只记警告，下一轮轮询会补上。

## 调度与写库

- 每 `PollIntervalSeconds` 从 `SYS_JOB` 读所有租户 `IsEnabled && !IsDeleted` 且 Cron 合法的任务；
  按任务 Id 建 `JobKey`（`jobs` 组，名 `job-{Id}`），按签名（cron/url/method/params/headers/auth*/timeout/retry）比对，
  变了就重建触发器；停用、删除的任务直接移除触发器。
- 执行完**直接写库**：更新 `SYS_JOB` 的 `LastRunTime/NextRunTime/LastStatus/LastMessage/RunCount`，
  并插入一条 `SYS_JOB_LOG`（`TenantId` 取任务自身，消息截断 1000 字符）。
- 授权头按 `AuthType` 构造：`0` 不加、`1` Bearer、`2` 自定义头（默认 `X-Api-Token`）、`3` Basic（`用户名:密码` 取 base64），
  再合并 `Headers` 里的 JSON 头（同名以 `Headers` 为准）。

## 常见问题

- **页面 401 / 一直要求登录**：Cookie 用的是数据保护密钥，换机器或清空密钥环后旧 Cookie 会失效；重新登录或重新打开票据即可。
- **令牌无效**：`jwt.json` 必须与 BaseCore 正在使用的那份**完全一致**（`IssuerSigningKey` / `Issuer` / `Audience`）。
- **任务不执行**：确认 `SYS_JOB.IsEnabled=true`、`IsDeleted=false`，Cron 合法（Quartz 6/7 段，例如 `0 0/5 * * * ?`），
  并看页面「最近结果」与「日志」；停用的任务不会出现在调度里。
