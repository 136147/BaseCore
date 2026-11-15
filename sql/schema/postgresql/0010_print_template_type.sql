-- =============================================================================
-- 0010_print_template_type.sql —— 打印模板的「模板类型」（SYS_PRINT_TEMPLATE.TEMPLATETYPE）
-- -----------------------------------------------------------------------------
-- 同一份 .rtpf 正文现在有两种输出方式：
--   templatetype = 0  网页打印（浏览器 window.print，纸张尺寸由模板的 page 决定）
--   templatetype = 1  蓝牙打印（转 CPCL 指令，通过 Web Bluetooth 发到标签打印机）
-- 类型只影响打印环节，正文结构完全共用，所以是加列而不是新表。
--
-- 说明：列由 DBInit 的自愈逻辑（EnsureIntColumn）在启动时补；
--       本脚本是 DDL 兜底（手工部署 / 只跑迁移脚本的环境）。
-- =============================================================================

ALTER TABLE sys_print_template
    ADD COLUMN IF NOT EXISTS templatetype integer NOT NULL DEFAULT 0;

COMMENT ON COLUMN sys_print_template.templatetype IS '模板类型：0 网页打印（PC）/ 1 蓝牙打印（CPCL）';
