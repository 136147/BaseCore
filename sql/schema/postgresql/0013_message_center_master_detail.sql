-- =============================================================================
-- 0013：消息中心改主子表
-- 方言：PostgreSQL（其他库请按方言改写类型）
--
-- 背景：消息模板的「按钮动作」、消息订阅的「订阅人/角色」从主表内联列拆成独立子表，
--       方便后续按动作/按订阅人扩展字段。
--   * SYS_MESSAGE_TEMPLATE_ACTION：一条模板 N 个按钮动作；主表 actioncode/actioncodes 仍保留为
--     派发用的冗余缓存（第一个动作 + JSON 数组），由服务层保存动作时同步。
--   * SYS_MESSAGE_SUBSCRIPTION_TARGET：一条订阅（主表 = 模板 + 渠道）N 个订阅人/角色；
--     主表旧的 subscribertype/subscriberid 仅为迁移保留，新数据固定 0。
--
-- 正常升级由 DBInit.cs 的 incrementalEntity 建表 + MigrateMessageCenterMasterDetail 回填老数据，
-- 本脚本只用于 Migrate 模式或手工部署兜底，全部语句幂等。
-- 注意：不要改历史脚本（SchemaMigrator 比对 SHA256），新增改动一律追加新文件。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_message_template_action (
    id               bigint         NOT NULL,
    mstid            bigint         NOT NULL,
    actioncode       varchar(100)   NOT NULL,
    orderno          numeric(18, 4) NOT NULL DEFAULT 0,
    tenantid         varchar(50)    NULL,
    orgid            bigint         NOT NULL DEFAULT 0,
    isdeleted        boolean        NOT NULL DEFAULT false,
    isenabled        boolean        NOT NULL DEFAULT true,
    createdid        bigint         NULL,
    updatedid        bigint         NULL,
    createdtime      timestamp      NULL,
    updatedtime      timestamp      NULL,
    att1             text           NULL,
    att2             text           NULL,
    att3             text           NULL,
    num1             numeric(18, 4) NULL,
    num2             numeric(18, 4) NULL,
    num3             numeric(18, 4) NULL,
    date1            timestamp      NULL,
    date2            timestamp      NULL,
    date3            timestamp      NULL,
    CONSTRAINT pk_sys_message_template_action PRIMARY KEY (id)
);

CREATE INDEX IF NOT EXISTS index_sys_message_template_action_mst ON sys_message_template_action (mstid);

CREATE TABLE IF NOT EXISTS sys_message_subscription_target (
    id               bigint         NOT NULL,
    mstid            bigint         NOT NULL,
    subscribertype   integer        NOT NULL DEFAULT 0,
    subscriberid     bigint         NOT NULL DEFAULT 0,
    tenantid         varchar(50)    NULL,
    orgid            bigint         NOT NULL DEFAULT 0,
    isdeleted        boolean        NOT NULL DEFAULT false,
    isenabled        boolean        NOT NULL DEFAULT true,
    createdid        bigint         NULL,
    updatedid        bigint         NULL,
    createdtime      timestamp      NULL,
    updatedtime      timestamp      NULL,
    att1             text           NULL,
    att2             text           NULL,
    att3             text           NULL,
    num1             numeric(18, 4) NULL,
    num2             numeric(18, 4) NULL,
    num3             numeric(18, 4) NULL,
    date1            timestamp      NULL,
    date2            timestamp      NULL,
    date3            timestamp      NULL,
    CONSTRAINT pk_sys_message_subscription_target PRIMARY KEY (id)
);

CREATE INDEX IF NOT EXISTS index_sys_message_subscription_target_mst ON sys_message_subscription_target (mstid);

-- 订阅主表按「模板」查（派发解析模板后取该模板的订阅配置）
CREATE INDEX IF NOT EXISTS index_sys_message_subscription_template ON sys_message_subscription (templateid);
