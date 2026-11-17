-- =============================================================================
-- BaseCore 报表服务：分享链接增加「过期时间」
-- 方言：PostgreSQL
--
-- 说明：
--   1. 分享链接是「拿到就能看」的匿名凭据，发出去之后只能靠人工停用/重置收回。
--      新增 expirestime 后，新建链接默认 30 天到期（SysReportShareDefaults.ExpiresDays），
--      到期由服务端在 /s/{token} 与取数接口上直接拒掉（不是靠前端判断）。
--   2. 老数据一律为 NULL = 永不过期（保持历史行为）；要收紧就在界面上「改有效期」或重新生成。
--   3. CodeFirst（Ensure 模式）会按实体自动补列；本脚本是手工部署 / Migrate 模式的兜底，
--      ADD COLUMN IF NOT EXISTS 幂等。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 的 SHA256。
-- =============================================================================

ALTER TABLE sys_report_share
    ADD COLUMN IF NOT EXISTS expirestime timestamp NULL;

COMMENT ON COLUMN sys_report_share.expirestime IS '过期时间（NULL = 永不过期；到期后链接打不开）';
