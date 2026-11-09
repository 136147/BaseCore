# BaseCore.Admin

BaseCore 框架的**可选**后台管理界面（Razor 类库 + BootstrapBlazor），一个包同时提供两套管理区：

- **系统管理区**（`/admin/sys/*`、`/admin/file`、`/admin/log`）：租户管理员使用，10 个页面
- **平台管理区**（`/admin/plat/*`）：平台管理员使用，6 个页面
- 两套首页 `/admin/home`、`/admin/plat/home`，共 18 个页面 + 登录页

登录身份由框架的 `/api/Auth/Login`（租户）与 `/api/PlatAuth/Login`（平台）决定：
租户令牌只能进系统区，平台令牌只能进平台区，越区访问会被重定向到 `/admin/denied`。

## 使用方式（宿主两行接线）

```csharp
// Program.cs
using BaseCore.Admin.Extensions;

builder.Services.AddBaseCoreAdmin();   // 注册界面服务、Cookie 认证、HTTP 客户端
// ...
app.MapBaseCoreAdmin();                // 映射 /admin 路由、登录/登出端点、区域守卫
```

项目引用：

```xml
<ProjectReference Include="..\BaseCore.Admin\BaseCore.Admin.csproj" />
```

不接入界面时删掉上面引用与这两行代码即可，框架行为完全不变。

## 设计约束

1. **数据一律走 HTTP**：页面不注入 `ISys*Service`/`ISqlSugarClient`。框架的租户过滤依赖
   `App.HttpContext`，而 Blazor 交互式渲染阶段没有 HttpContext，直连服务会导致跨租户数据泄漏。
2. **令牌不出服务端**：JWT 存在 Redis（`UiSession:{sid}`），浏览器只有 HttpOnly Cookie
   `BaseCore.Admin.Session`，只放一个不透明的会话 ID。
3. **权限两层**：区域由 Cookie 身份 + claim 判定（中间件），按钮级由 `PermissionCodes` 控制显隐，
   真正的接口鉴权仍由框架的 `JwtHandler` 按权限码执行。

## 依赖

- `BaseCore`（框架包，必须同时引用）
- `BootstrapBlazor`、`BootstrapBlazor.FontAwesome`（静态资源通过 `_content/{包名}/` 自动挂载）
## 宿主必须打开 RequiresAspNetWebAssets

界面全部在本类库里，宿主项目通常没有任何 `.razor` 文件，Web SDK 因此不会自动打开
`RequiresAspNetWebAssets`，`Microsoft.AspNetCore.App.Internal.Assets` 不会被还原，
表现为 `GET /_framework/blazor.web.js` 返回 404、页面停在静态 SSR（外壳正常但按钮点了没反应）。

在宿主 csproj 里显式加一行（该属性影响 restore 的包解析，无法由本包自动设置）：

```xml
<PropertyGroup>
  <RequiresAspNetWebAssets>true</RequiresAspNetWebAssets>
</PropertyGroup>
```

并且在 `Program.cs` 里用 `app.MapStaticAssets()`（`MapBaseCoreAdmin()` 内部已经调用）而不是只调 `app.UseStaticFiles()`。