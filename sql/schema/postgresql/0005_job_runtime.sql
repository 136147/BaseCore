-- 0005_job_runtime.sql
-- 定时任务：运行状态 + 手动触发（幂等；老库升级由 DBInit 的自愈段补齐，本脚本用于 Migrate/手工部署兜底）
--
-- runtimestatus  0 正常 / 1 执行中，调度侧在真正发请求前置 1、返回后置 0（进程重启时会把残留 1 复位）
-- runningsince   本次执行开始时间（配合 runtimestatus 判断是否卡住）
-- runnowtime     后台点「立即执行」写这里，调度侧几秒内认领（认领 = 带条件的 UPDATE 置空）后执行一次
--
-- 注意：只追加脚本、不改历史脚本（SchemaMigrator 会比对已记录脚本的 SHA256）。

ALTER TABLE sys_job ADD COLUMN IF NOT EXISTS runtimestatus integer NOT NULL DEFAULT 0;
ALTER TABLE sys_job ADD COLUMN IF NOT EXISTS runningsince timestamp without time zone NULL;
ALTER TABLE sys_job ADD COLUMN IF NOT EXISTS runnowtime timestamp without time zone NULL;

COMMENT ON COLUMN sys_job.runtimestatus IS '运行状态：0 正常 / 1 执行中';
COMMENT ON COLUMN sys_job.runningsince IS '本次执行开始时间';
COMMENT ON COLUMN sys_job.runnowtime IS '手动触发时间（调度侧认领后置空）';

-- 手动触发轮询会按 runnowtime 过滤，给它一个部分索引，避免全表扫（任务表通常很小，索引成本可忽略）
CREATE INDEX IF NOT EXISTS index_sys_job_runnowtime ON sys_job (runnowtime) WHERE runnowtime IS NOT NULL;
