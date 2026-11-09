-- =============================================================================
-- BaseCore 定时任务（租户层级的「接口级调度配置」+ 执行日志）
-- 方言：PostgreSQL（其他库请按方言改写类型：text→nvarchar(max)、boolean→bit 等）
--
-- 说明：
--   1. 正常情况下两张表由 CodeFirst 自动创建（DBInit.cs 的 incrementalEntity 数组已包含
--      SysJob / SysJobLog），本脚本是「建库模式 = Migrate」或手工部署时的兜底，全部语句幂等。
--   2. 任务只描述「调哪个接口」：调度由 BaseCore.JobHost（Quartz）执行，
--      也可以把 JobHost:AutoStart 打开让 BaseCore 宿主进程内一并调度。
--   3. sys_job 的唯一索引是 (code, tenantid)：同一租户内任务编码唯一，不同租户可同名。
--      软删行仍占用唯一索引，所以「删掉的编码」不能直接复用（服务层会给出明确提示）。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 里记录的 SHA256，
--      改历史文件会导致启动直接失败。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_job (
    id               bigint        NOT NULL,
    code             varchar(20)   NOT NULL,
    name             varchar(20)   NOT NULL,
    core             varchar(50)   NULL,
    jobgroup         varchar(50)   NULL,
    cron             varchar(100)  NOT NULL,
    url              varchar(300)  NOT NULL,
    httpmethod       varchar(10)   NOT NULL DEFAULT 'POST',
    params           text          NULL,
    headers          text          NULL,
    timeoutseconds   integer       NOT NULL DEFAULT 30,
    retrycount       integer       NOT NULL DEFAULT 0,
    remark           varchar(200)  NULL,
    lastruntime      timestamp     NULL,
    nextruntime      timestamp     NULL,
    laststatus       integer       NOT NULL DEFAULT 0,
    lastmessage      varchar(500)  NULL,
    runcount         integer       NOT NULL DEFAULT 0,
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
    CONSTRAINT pk_sys_job PRIMARY KEY (id)
);

CREATE UNIQUE INDEX IF NOT EXISTS index_sys_job_code_tenantid ON sys_job (code, tenantid);
CREATE INDEX IF NOT EXISTS index_sys_job_enabled ON sys_job (isenabled, tenantid);

CREATE TABLE IF NOT EXISTS sys_job_log (
    id               bigint        NOT NULL,
    jobid            bigint        NOT NULL,
    jobcode          varchar(50)   NULL,
    jobname          varchar(50)   NULL,
    core             varchar(50)   NULL,
    url              varchar(300)  NULL,
    httpmethod       varchar(10)   NULL,
    triggertype      varchar(20)   NULL,
    starttime        timestamp     NULL,
    endtime          timestamp     NULL,
    durationms       bigint        NOT NULL DEFAULT 0,
    statuscode       integer       NOT NULL DEFAULT 0,
    issuccess        boolean       NOT NULL DEFAULT false,
    message          varchar(1000) NULL,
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
    CONSTRAINT pk_sys_job_log PRIMARY KEY (id)
);

CREATE INDEX IF NOT EXISTS index_sys_job_log_jobid ON sys_job_log (jobid, starttime);
CREATE INDEX IF NOT EXISTS index_sys_job_log_tenant ON sys_job_log (tenantid, starttime);
