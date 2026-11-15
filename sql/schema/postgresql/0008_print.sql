-- =============================================================================
-- BaseCore 打印服务：打印模板（.rtpf）与打印任务
-- 方言：PostgreSQL（其他库请按方言改写类型：text→nvarchar(max)、boolean→bit 等）
--
-- 说明：
--   1. 正常情况下两张表由 CodeFirst 自动创建（DBInit.cs 的 incrementalEntity 数组已包含
--      SysPrintTemplate / SysPrintTask），本脚本是「建库模式 = Migrate」或手工部署时的兜底，
--      全部语句幂等。
--   2. 模板正文（content）是 .rtpf 的 JSON 文本，同时会以 bizType = print-template 上传到
--      文件服务（SYS_FILE），filekey 指向那份文件；两处内容一致，服务端不解析结构。
--   3. 打印任务由外部接口（POST /api/PrintJob/Invoke）投递，打印服务页面轮询「待打印」后
--      用带 status = 0 条件的 UPDATE 认领，所以多标签页/多实例不会重复弹窗。
--   4. 只追加脚本、不改历史脚本：SchemaMigrator 会比对 SYS_SCHEMA_VERSION 里记录的 SHA256，
--      改历史文件会导致启动直接失败。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_print_template (
    id               bigint        NOT NULL,
    code             varchar(20)   NOT NULL,
    name             varchar(20)   NOT NULL,
    category         varchar(50)   NULL,
    title            varchar(100)  NULL,
    paramsdef        text          NULL,
    content          text          NULL,
    fileid           bigint        NOT NULL DEFAULT 0,
    filekey          varchar(300)  NULL,
    filesize         integer       NOT NULL DEFAULT 0,
    version          integer       NOT NULL DEFAULT 1,
    remark           varchar(200)  NULL,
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
    CONSTRAINT pk_sys_print_template PRIMARY KEY (id)
);

CREATE UNIQUE INDEX IF NOT EXISTS ux_sys_print_template_code ON sys_print_template (code, tenantid);

CREATE TABLE IF NOT EXISTS sys_print_task (
    id               bigint        NOT NULL,
    taskno           varchar(40)   NULL,
    templateid       bigint        NOT NULL DEFAULT 0,
    templatecode     varchar(20)   NULL,
    templatetitle    varchar(100)  NULL,
    params           text          NULL,
    copies           integer       NOT NULL DEFAULT 1,
    status           integer       NOT NULL DEFAULT 0,
    source           varchar(50)   NULL,
    requestip        varchar(64)   NULL,
    claimedby        varchar(50)   NULL,
    claimedtime      timestamp     NULL,
    printedtime      timestamp     NULL,
    message          varchar(500)  NULL,
    remark           varchar(200)  NULL,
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
    CONSTRAINT pk_sys_print_task PRIMARY KEY (id)
);

-- 打印页轮询「待打印」/ 按状态筛选都走这个索引
CREATE INDEX IF NOT EXISTS ix_sys_print_task_status ON sys_print_task (status, tenantid);

-- 外部调用方传了 taskno 时按「同租户 + 同编号」幂等，这里不建唯一索引（历史数据/并发重试允许重复记录，由服务层先查后插）
CREATE INDEX IF NOT EXISTS ix_sys_print_task_taskno ON sys_print_task (taskno, tenantid);

COMMENT ON TABLE sys_print_template IS '打印模板（.rtpf）';
COMMENT ON COLUMN sys_print_template.paramsdef IS '参数定义（JSON 数组：name/label/type/default/required）';
COMMENT ON COLUMN sys_print_template.content IS '模板正文（.rtpf JSON，与文件服务里的同名字节一致）';
COMMENT ON COLUMN sys_print_template.filekey IS '文件管理里的对象键（/api/File/Stream?fileKey= 用）';

COMMENT ON TABLE sys_print_task IS '打印任务（外部接口投递 → 打印服务页面认领打印）';
COMMENT ON COLUMN sys_print_task.status IS '0 待打印 / 1 已认领 / 2 已打印 / 3 已取消 / 4 失败';
