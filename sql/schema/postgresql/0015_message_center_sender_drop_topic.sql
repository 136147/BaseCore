-- =============================================================================
-- 0015：消息中心加「发送人」、删除「主题编码」
-- 方言：PostgreSQL（其他库请按方言改写类型）
--
-- 背景：
--   * 「主题编码（topiccode）」不再作为业务字段暴露：模板/订阅本来就按 templateid + 按钮动作关联，
--     站内消息只需要记录来源（source）。旧列在模板、订阅两张表上是 NOT NULL，留着会让新行插入失败，
--     所以存量库要真删（建在它上面的 index_<表>_topic 随列一起丢弃）。
--   * 「发送人」是新建能力：senderid/sendername 记录入队时的登录用户快照，
--     为空 = 系统自动发送（如按钮动作触发的通知），界面上显示「系统」。
--
-- 正常升级由 DBInit.cs 的 CodeFirst 增量补列 + DropColumnIfExists 幂等处理，
-- 本脚本只用于 Migrate 模式或手工部署兜底，全部语句幂等。
-- 注意：不要改历史脚本（SchemaMigrator 比对 SHA256），新增改动一律追加新文件。
-- =============================================================================

-- 1. 发送人快照（站内消息 + 发送日志各一份，日志里按渠道逐行记录）
ALTER TABLE sys_message     ADD COLUMN IF NOT EXISTS senderid   bigint       NULL;
ALTER TABLE sys_message     ADD COLUMN IF NOT EXISTS sendername varchar(50)  NULL;

ALTER TABLE sys_message_log ADD COLUMN IF NOT EXISTS senderid   bigint       NULL;
ALTER TABLE sys_message_log ADD COLUMN IF NOT EXISTS sendername varchar(50)  NULL;

COMMENT ON COLUMN sys_message.senderid IS '发送人ID';
COMMENT ON COLUMN sys_message.sendername IS '发送人';
COMMENT ON COLUMN sys_message_log.senderid IS '发送人ID';
COMMENT ON COLUMN sys_message_log.sendername IS '发送人';

-- 2. 删除主题编码列（含索引）
DROP INDEX IF EXISTS index_sys_message_subscription_topic;

ALTER TABLE sys_message              DROP COLUMN IF EXISTS topiccode;
ALTER TABLE sys_message_log          DROP COLUMN IF EXISTS topiccode;
ALTER TABLE sys_message_template     DROP COLUMN IF EXISTS topiccode;
ALTER TABLE sys_message_subscription DROP COLUMN IF EXISTS topiccode;
