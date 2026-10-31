# BaseCore.File 文件服务模块

统一的文件上传 / 下载 / 访问地址服务。存储后端可插拔：默认落本地磁盘，可切换 MinIO，
后续可继续扩展阿里云 OSS、华为云 OBS 等外部对象存储。

## 一、分层

```
BaseCore.File.Model/        实体与枚举（SysFile → SYS_FILE 表、FileStorageProviderEnum）
BaseCore.File.ViewModel/    DTO（SysFileOutDto / SysFileSaveDto / SysFileSearchDto）
BaseCore.File.Domain/       存储抽象 + 提供方实现 + FileService
    Storage/
        IFileStorageProvider.cs        存储提供方契约
        LocalFileStorageProvider.cs    本地磁盘（默认）
        MinioFileStorageProvider.cs    MinIO / S3 兼容
        FileStorageProviderResolver.cs 按配置/入参选择提供方
        FileStorageOptions.cs          配置模型
        FileContentTypes.cs            扩展名 ↔ Content-Type
    Service/FileService.cs             业务编排（校验、校验和、落库、删除）
BaseCore.File.Application/  控制器（FileController，Furion 动态 API）
```

命名空间统一用 `BaseCore.Files.*`（不是 `BaseCore.File`，避免与 `System.IO.File` 冲突）。

## 二、接口

| 方法 | 路由 | 说明 |
| --- | --- | --- |
| POST | `/api/File/Upload` | 上传，`multipart/form-data`；查询参数 `bizType`、`bizId`、`isPublic`、`provider` |
| GET | `/api/File/Download/{id}` | 按 ID 下载（附件） |
| GET | `/api/File/Stream?fileKey=...` | 按对象键流式读取，本地存储的 `url` 指向它；`isPublic=false` 时要求登录 |
| POST | `/api/File/List` | 分页查询（`pageIndex`/`pageSize` + 强类型过滤） |
| GET | `/api/File/Get/{id}` | 元数据详情 |
| POST | `/api/File/Del` | 批量删除（软删元数据 + 删除存储对象） |
| GET | `/api/File/GetUrl/{id}?expireSeconds=60` | 访问地址；云存储返回预签名 URL |

上传成功后返回的 `data` 里带 `fileKey`、`url`、`sha256`、`size` 等元数据。

## 三、配置

`appsettings.json` 根节点 `FileStorage`：

```jsonc
"FileStorage": {
  "Provider": "Local",              // Local / Minio
  "MaxSizeMB": 50,                  // 单文件上限
  "AllowedExtensions": [],          // 空 = 不限制；否则如 [".jpg", ".pdf"]
  "UrlExpireSeconds": 3600,         // 预签名有效期
  "Local": {
    "RootPath": "Data/Files",       // 相对程序运行目录
    "PublicBaseUrl": "/api/file/stream"
  },
  "Minio": {
    "Endpoint": "http://localhost:9000",
    "AccessKey": "minioadmin",
    "SecretKey": "minioadmin",
    "Bucket": "basecore",
    "UseSSL": false,
    "Region": ""
  }
}
```

要点：

- `Provider` 写枚举名（`Local` / `Minio`），大小写不敏感；写不认识的提供方会抛“尚未实现”的友好异常。
- MinIO 的桶在首次写入时自动创建，桶保持私有，读取走预签名地址（有效期上限 7 天）。
- 本地存储的对象键形如 `{bizType}/{yyyy}/{MM}/{dd}/{雪花Id}{扩展名}`，路径做了越界校验，`..` 之类会被拒绝。
- 上传时先落临时文件并以流式 SHA256 校验和计算，超过 `MaxSizeMB` 立即中断，元数据表只记一份。

## 四、扩展新的存储后端

1. 在 `BaseCore.File.Domain/Storage` 新建 `XxxFileStorageProvider : IFileStorageProvider, ISingleton`，
   实现 `PutAsync` / `GetAsync` / `RemoveAsync` / `ExistsAsync` / `GetUrlAsync`。
2. 在 `FileStorageProviderEnum` 里加成员（如 `AliyunOss = 3`）。
3. 在 `FileStorageProviderResolver._types` 里登记枚举 → 类型。
4. 在 `FileStorageOptions` 里加对应配置块，并在 `appsettings.json` 补默认值。

`ISingleton` 由 Furion 自动注册，解析器通过 `IServiceProvider` 取实例，不需要手工注册。

## 五、数据表

`SYS_FILE`（CodeFirst 自动创建，实体 `BaseCore.File.Model/文件/SysFile.cs`）：

| 字段 | 说明 |
| --- | --- |
| `StorageProvider` | 存储提供方（1=Local，2=Minio） |
| `Bucket` / `FileKey` | 桶与对象键 |
| `OriginalName` / `Ext` / `ContentType` | 原始文件名、扩展名、MIME |
| `Size` / `Sha256` | 字节数与校验和 |
| `Url` | 上传时生成的访问地址（云存储为预签名快照，可能过期，取新地址请调 `GetUrl`） |
| `BizType` / `BizId` | 业务归属，便于按业务清理 |
| `IsPublic` | 是否允许匿名访问 |

表继承 `BaseModel`，自带租户、组织、软删、审计与扩展列；租户隔离由全局过滤器自动生效
（`Security:UseGlobalTenantFilter`）。
