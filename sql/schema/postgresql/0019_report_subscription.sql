-- =============================================================================
-- BaseCore 报表服务：报表订阅（Cron 定时快照）与执行日志
-- 方言：PostgreSQL（其他库请按方言改写类型：text→nvarchar(max)、boolean→bit 等）
--
-- 说明：
--   1. 正常情况下两张表由 CodeFirst 自动创建（DBInit.cs 的 incrementalEntity 数组已包含
--      SysReportSubscription / SysReportSubscriptionLog），本脚本是「建库模式 = Migrate」
--      或手工部署时的兜底，全部语句幂等。
--   2. 调度在宿主内由 ReportSubscriptionWorker 轮询驱动（Report:Subscription:PollSeconds，
--      默认 60 秒），不依赖 JobHost；每轮执行到期订阅并把 CSV 快照存进文件服务。
--   3. 执行日志保留 filekey/filename，界面可下载最近一次成功快照；接收人字段为后续
--      邮件/企业微信推送预留，推送通道接入前只生成快照不发送。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 里记录的 SHA256，
--      改历史文件会导致启动直接失败。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_report_subscription (
    id               bigint        NOT NULL,
    code             varchar(20)   NOT NULL,
    name             varchar(20)   NOT NULL,
    reportid         bigint        NOT NULL DEFAULT 0,
    cron             varchar(50)   NOT NULL,
    params           text          NULL,
    tenantids        text          NULL,
    recipients       varchar(500)  NULL,
    subject          varchar(100)  NULL,
    lastruntime      timestamp     NULL,
    nextruntime      timestamp     NULL,
    laststatus       integer       NOT NULL DEFAULT 0,
    lastmessage      varchar(500)  NULL,
    runcount         integer       NOT NULL DEFAULT 0,
    remark           varchar(500)  NULL,
    tenantid         varchar(50)   NULL,
    orgid            bigint        NOT NULL DEFAULT 0,
    isdeleted        boolean       NOT NULL DEFAULT false,
    isenabled        boolean       NOT NULL DEFAULT true,
    createdid        bigint        NULL,
    updatedid        bigint        NULL,
    createdtime      timestamp     NULL,
    updatedtime      timestamp     NULL,
    att1             text          NULL,
    att2             text          NULL,
    att3             text          NULL,
    num1             numeric(18, 4) NULL,
    num2             numeric(18, 4) NULL,
    num3             numeric(18, 4) NULL,
    date1            timestamp     NULL,
    date2            timestamp     NULL,
    date3            timestamp     NULL,
    CONSTRAINT pk_sys_report_subscription PRIMARY KEY (id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_sys_report_subscription_code
    ON sys_report_subscription (code, tenantid);

CREATE INDEX IF NOT EXISTS ix_sys_report_subscription_due
    ON sys_report_subscription (nextruntime);

CREATE TABLE IF NOT EXISTS sys_report_subscription_log (
    id               bigint        NOT NULL,
    subscriptionid   bigint        NOT NULL DEFAULT 0,
    subscriptioncode varchar(50)   NULL,
    reportid         bigint        NOT NULL DEFAULT 0,
    reportname       varchar(100)  NULL,
    runtime          timestamp     NOT NULL,
    triggertype      integer       NOT NULL DEFAULT 0,
    ok               boolean       NOT NULL DEFAULT false,
    message          varchar(500)  NULL,
    rowcount         integer       NOT NULL DEFAULT 0,
    durationms       bigint        NOT NULL DEFAULT 0,
    filekey          varchar(512)  NULL,
    filename         varchar(256)  NULL,
    tenantid         varchar(50)   NULL,
    orgid            bigint        NOT NULL DEFAULT 0,
    isdeleted        boolean       NOT NULL DEFAULT false,
    isenabled        boolean       NOT NULL DEFAULT true,
    createdid        bigint        NULL,
    updatedid        bigint        NULL,
    createdtime      timestamp     NULL,
    updatedtime      timestamp     NULL,
    att1             text          NULL,
    att2             text          NULL,
    att3             text          NULL,
    num1             numeric(18, 4) NULL,
    num2             numeric(18, 4) NULL,
    num3             numeric(18, 4) NULL,
    date1            timestamp     NULL,
    date2            timestamp     NULL,
    date3            timestamp     NULL,
    CONSTRAINT pk_sys_report_subscription_log PRIMARY KEY (id)
);

CREATE INDEX IF NOT EXISTS ix_sys_report_subscription_log_sid
    ON sys_report_subscription_log (subscriptionid, runtime DESC);

COMMENT ON TABLE sys_report_subscription IS '报表订阅：Cron 定时生成报表快照';
COMMENT ON TABLE sys_report_subscription_log IS '报表订阅执行日志（快照文件在文件服务）';
