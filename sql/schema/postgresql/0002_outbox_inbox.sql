-- =============================================================================
-- BaseCore 消息模块（S2-5）：事务性发件箱 + 消费幂等屏障
-- 方言：PostgreSQL（其他库请按方言改写类型：text→nvarchar(max)、boolean→bit 等）
--
-- 说明：
--   1. 正常情况下这两张表由 CodeFirst（DBInit.InitDBTable 的增量建表数组）自动创建，
--      本脚本是「建库模式 = Migrate」或手工部署时的兜底，全部语句幂等。
--   2. SYS_OUTBOX 的唯一索引建在 messageid 上：同一条消息不会因重试被写出两行。
--   3. SYS_MQ_INBOX 的唯一索引是 (tenantid, consumer, messageid)：
--      tenantid 用空串而不是 NULL 存「无租户」——PostgreSQL 的唯一索引把 NULL 视为互不相等，
--      留 NULL 会让重复消息插进第二行，幂等就失效了。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 里记录的 SHA256，
--      改历史文件会导致启动直接失败。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_outbox (
    id              bigint        NOT NULL,
    messageid       varchar(64)   NOT NULL,
    queue           varchar(200)  NOT NULL,
    exchange        varchar(200)  NULL,
    routingkey      varchar(200)  NULL,
    messagetype     varchar(300)  NULL,
    payload         text          NOT NULL,
    status          integer       NOT NULL DEFAULT 0,
    retrycount      integer       NOT NULL DEFAULT 0,
    nextretrytime   timestamp     NOT NULL,
    publishedtime   timestamp     NULL,
    lasterror       varchar(500)  NULL,
    traceid         varchar(100)  NULL,
    tenantid        varchar(50)   NULL,
    orgid           bigint        NOT NULL DEFAULT 0,
    isdeleted       boolean       NOT NULL DEFAULT false,
    isenabled       boolean       NOT NULL DEFAULT true,
    createdid       bigint        NULL,
    updatedid       bigint        NULL,
    createdtime     timestamp     NULL,
    updatedtime     timestamp     NULL,
    att1            text          NULL,
    att2            text          NULL,
    att3            text          NULL,
    CONSTRAINT pk_sys_outbox PRIMARY KEY (id)
);

CREATE UNIQUE INDEX IF NOT EXISTS index_sys_outbox_messageid ON sys_outbox (messageid);
CREATE INDEX IF NOT EXISTS index_sys_outbox_status_nextretry ON sys_outbox (status, nextretrytime);

CREATE TABLE IF NOT EXISTS sys_mq_inbox (
    id              bigint        NOT NULL,
    messageid       varchar(64)   NOT NULL,
    consumer        varchar(200)  NOT NULL,
    status          integer       NOT NULL DEFAULT 0,
    retrycount      integer       NOT NULL DEFAULT 0,
    receivedtime    timestamp     NULL,
    completedtime   timestamp     NULL,
    lasterror       varchar(500)  NULL,
    tenantid        varchar(50)   NULL,
    orgid           bigint        NOT NULL DEFAULT 0,
    isdeleted       boolean       NOT NULL DEFAULT false,
    isenabled       boolean       NOT NULL DEFAULT true,
    createdid       bigint        NULL,
    updatedid       bigint        NULL,
    createdtime     timestamp     NULL,
    updatedtime     timestamp     NULL,
    att1            text          NULL,
    att2            text          NULL,
    att3            text          NULL,
    CONSTRAINT pk_sys_mq_inbox PRIMARY KEY (id)
);

-- 幂等屏障：同一租户 + 同一消费者 + 同一消息 ID 只允许一行
CREATE UNIQUE INDEX IF NOT EXISTS index_sys_mq_inbox_consumer_messageid
    ON sys_mq_inbox (tenantid, consumer, messageid);
