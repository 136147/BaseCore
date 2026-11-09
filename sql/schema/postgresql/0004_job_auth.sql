-- =============================================================================
-- BaseCore 定时任务：授权方式与授权凭据
-- 方言：PostgreSQL（其他库按方言改写：text→nvarchar(max)、integer→int 等）
--
-- 说明：
--   1. 定时任务调接口时可能需要携带授权头，所以 SYS_JOB 新增三列：
--        authtype       授权方式（0=无 / 1=Bearer 令牌 / 2=自定义请求头 / 3=Basic 认证）
--        authtoken      授权凭据（Bearer/Basic 的令牌原文、Basic 的「用户名:密码」明文；
--                       列表接口一律回掩码 ******，编辑时留空或回掩码 = 沿用库里的原值）
--        authheadername 自定义请求头名称（仅 authtype=2 使用，默认 X-Api-Token）
--   2. authtype 是 NOT NULL：先带 DEFAULT 0 补列，存量任务即「不带授权头」，行为与升级前一致。
--   3. 许可证/凭证文件不进库，authtoken 明文只在本表内，接口不回显。
--   4. 只追加脚本、不改历史脚本（SchemaMigrator 比对 SYS_SCHEMA_VERSION 里的 SHA256，
--      改历史文件会导致启动直接失败）。正常升级由 DBInit.cs 的自愈段补齐，本脚本是 Migrate 模式兜底。
-- =============================================================================

ALTER TABLE sys_job ADD COLUMN IF NOT EXISTS authtype integer NOT NULL DEFAULT 0;
ALTER TABLE sys_job ADD COLUMN IF NOT EXISTS authtoken text NULL;
ALTER TABLE sys_job ADD COLUMN IF NOT EXISTS authheadername varchar(50) NULL;

COMMENT ON COLUMN sys_job.authtype IS '授权方式：0=无 1=Bearer 2=自定义请求头 3=Basic';
COMMENT ON COLUMN sys_job.authtoken IS '授权凭据（列表接口回掩码）';
COMMENT ON COLUMN sys_job.authheadername IS '自定义授权头名称（默认 X-Api-Token）';
