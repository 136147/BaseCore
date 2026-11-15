-- =============================================================================
-- 0009_print_log.sql —— 打印日志（SYS_PRINT_LOG）
-- -----------------------------------------------------------------------------
-- 记录一次打印从「接口调用」到「打印完成」的完整轨迹：
--   action = invoke   外部系统调接口生成打印任务
--            claim    打印终端的标签页/轮询把任务抢走
--            print    打印完成（浏览器 window.print 走完，前端回报）
--            preview  预览过一次（没打印）
--            cancel   任务被取消
--            fail     打印失败（前端回执失败或渲染异常）
-- success 标记这次动作的结果，message 存补充说明（失败原因、模板缺失等）。
--
-- 说明：表由 DBInit 的 incrementalEntity 在「SchemaMode != None」时用 CodeFirst 自动创建；
--       本脚本是 DDL 兜底（手工部署 / 只跑迁移脚本的环境）。
-- =============================================================================

CREATE TABLE IF NOT EXISTS sys_print_log (
    id              bigint       NOT NULL,
    taskno          varchar(40),
    templateid      bigint,
    templatecode    varchar(20),
    templatetitle   varchar(100),
    action          varchar(20),
    copies          int          NOT NULL DEFAULT 1,
    params          text,
    source          varchar(50),
    clientip        varchar(64),
    userid          bigint,
    username        varchar(50),
    success         boolean      NOT NULL DEFAULT true,
    message         varchar(500),
    -- 以下为基础列：与其它 SYS_* 表保持一致（租户 / 审计 / 扩展位）
    tenantid        varchar(20),
    orgid           bigint,
    isdeleted       boolean      NOT NULL DEFAULT false,
    isenabled       boolean      NOT NULL DEFAULT true,
    createdid       bigint,
    updatedid       bigint,
    createdtime     timestamp,
    updatedtime     timestamp,
    att1            varchar(200),
    att2            varchar(200),
    att3            varchar(200),
    num1            numeric,
    num2            numeric,
    num3            numeric,
    date1           timestamp,
    date2           timestamp,
    date3           timestamp,
    CONSTRAINT pk_sys_print_log PRIMARY KEY (id)
);

COMMENT ON TABLE  sys_print_log                 IS '打印日志：接口调用 / 认领 / 打印 / 预览 / 取消';
COMMENT ON COLUMN sys_print_log.taskno          IS '打印任务号（调用方自定义或系统生成 PT...）';
COMMENT ON COLUMN sys_print_log.templateid      IS '模板主键（模板被删也保留，便于复盘）';
COMMENT ON COLUMN sys_print_log.templatecode    IS '模板编码';
COMMENT ON COLUMN sys_print_log.templatetitle   IS '模板名称快照';
COMMENT ON COLUMN sys_print_log.action          IS '动作：invoke/claim/print/preview/cancel/fail';
COMMENT ON COLUMN sys_print_log.copies          IS '打印份数';
COMMENT ON COLUMN sys_print_log.params          IS '打印参数（JSON）';
COMMENT ON COLUMN sys_print_log.source          IS '来源标识：api/web/smoke 等';
COMMENT ON COLUMN sys_print_log.clientip        IS '客户端 IP';
COMMENT ON COLUMN sys_print_log.username        IS '操作人（登录名）';
COMMENT ON COLUMN sys_print_log.success         IS '本次动作是否成功';
COMMENT ON COLUMN sys_print_log.message         IS '补充说明 / 失败原因';

-- 列表默认按时间倒序翻页，走 (tenantid, createdtime) 组合索引；
-- 按模板编码过滤的排查场景再加一条。
CREATE INDEX IF NOT EXISTS ix_sys_print_log_time      ON sys_print_log (tenantid, createdtime DESC);
CREATE INDEX IF NOT EXISTS ix_sys_print_log_template  ON sys_print_log (tenantid, templatecode);
CREATE INDEX IF NOT EXISTS ix_sys_print_log_taskno    ON sys_print_log (tenantid, taskno);
