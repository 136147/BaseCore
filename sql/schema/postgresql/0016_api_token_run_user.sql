-- =============================================================================
-- 0016_api_token_run_user.sql —— 接口令牌的「运行账号」（SYS_API_TOKEN.USERID）
-- -----------------------------------------------------------------------------
-- 令牌调用接口时，业务表的创建人/修改人取的是令牌身份。历史实现直接用「签发人」
-- （CreatedId），所以某位管理员签发的令牌在别处被自动任务调用时，数据也会记成他本人。
-- 现在令牌可以绑定一个运行账号（通常是 SysUserTypeEnum.Service 服务账号）：
--   userid 非空  → 以该账号身份执行（审计字段、数据范围、数据权限都按它算）
--   userid 为空  → 沿用签发人（与升级前完全一致）
--
-- 说明：列由 DBInit 的自愈逻辑（EnsureNullableDecimalColumn）在启动时补，
--       存量令牌的 userid 也由启动迁移一次性回填成 createdid（标记 sys.apiTkUserBf）；
--       本脚本是 DDL 兜底（手工部署 / 只跑迁移脚本的环境）。
-- =============================================================================

ALTER TABLE sys_api_token
    ADD COLUMN IF NOT EXISTS userid numeric NULL;

COMMENT ON COLUMN sys_api_token.userid IS '运行账号（SYS_USER.ID）；为空表示沿用签发人 CREATEDID';
