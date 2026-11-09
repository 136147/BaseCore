-- 定时任务「服务地址」列：调外部系统时填完整前缀（IP:端口 + 可选路径前缀），
-- 任务表只存相对路径；两者拼起来就是最终请求地址。留空 = 用调度服务的 JobHost:ApiBaseUrl。
--
-- 说明：
--   * 正常升级由 DBInit.cs 的自愈段（EnsureNullableVarcharColumn）补齐，本脚本是 Migrate 模式与手工部署的兜底；
--   * 只追加、不改历史脚本（SchemaMigrator 会比对 SYS_SCHEMA_VERSION 里记录的 SHA256）。

ALTER TABLE sys_job ADD COLUMN IF NOT EXISTS baseurl varchar(300) NULL;

COMMENT ON COLUMN sys_job.baseurl IS '服务地址（完整 http(s):// 前缀，空=用调度服务的默认地址）';
