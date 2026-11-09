-- 0007：定时任务执行日志补「完整请求地址 / 传入参数」
--
-- 背景：SYS_JOB_LOG 原来只记配置里的 Url（可能是相对路径），排查问题时看不出请求到底打到了哪个主机：
-- 相对地址要靠任务的「服务地址」或 JobHost:ApiBaseUrl 拼，只看配置值毫无意义。
-- 参数同理——GET 的查询串是运行时拼出来的，POST 的请求体也只在执行那一刻存在，不落库就没法复盘。
--
-- 正常升级由 DBInit.cs 的自愈段（EnsureNullableVarcharColumn / EnsureNullableTextColumn）补齐，
-- 本脚本只用于 Migrate 模式或手工部署兜底；两列都可空，存量行不受影响。
-- 注意：不要改历史脚本（SchemaMigrator 比对 SYS_SCHEMA_VERSION 里记录的 SHA256），新增改动一律追加新文件。

ALTER TABLE sys_job_log ADD COLUMN IF NOT EXISTS fullurl varchar(500) NULL;
ALTER TABLE sys_job_log ADD COLUMN IF NOT EXISTS requestparams text NULL;

COMMENT ON COLUMN sys_job_log.fullurl IS '完整请求地址（含 http(s)://主机:端口 与查询串）';
COMMENT ON COLUMN sys_job_log.requestparams IS '传入参数（GET 为查询串，POST 等为请求体原文）';
