-- ============================================================================
-- API_ACCESS_LOG 补齐业务列（PostgreSQL）
--
-- 背景：ApiAccessLog 实体后加了 method/path/statusCode/durationMs/clientIp/userCode 六个字段，
--       但老库的表只在“首次初始化”时建过一次（AInitDB.txt 存在就跳过），所以这些列一直缺失，
--       日志管理页查询时报 `42703: column "method" does not exist`。
--
-- 用法：在目标库上手工执行一次即可（可以重复执行，全部 IF NOT EXISTS）。
--       新库 / 重启后的宿主也会由 DBInit.InitDBTable() 的增量块自动补列，
--       这份脚本是给“不方便重启”或“列已存在但类型不一致”的环境兜底用。
--
-- 注意：这里给字符串列都带 DEFAULT ''，数字列带 DEFAULT 0，
--       这样即便表里已经有历史数据，ADD COLUMN ... NOT NULL 也不会因空值失败
--       （SqlSugar 的 CodeFirst 补列时不带 DEFAULT，有数据的表会报 23502）。
-- ============================================================================

ALTER TABLE api_access_log ADD COLUMN IF NOT EXISTS method      varchar(10)  NOT NULL DEFAULT '';
ALTER TABLE api_access_log ADD COLUMN IF NOT EXISTS path        varchar(300) NOT NULL DEFAULT '';
ALTER TABLE api_access_log ADD COLUMN IF NOT EXISTS statuscode  int4         NOT NULL DEFAULT 0;
ALTER TABLE api_access_log ADD COLUMN IF NOT EXISTS durationms  int8         NOT NULL DEFAULT 0;
ALTER TABLE api_access_log ADD COLUMN IF NOT EXISTS clientip    varchar(64)  NOT NULL DEFAULT '';
ALTER TABLE api_access_log ADD COLUMN IF NOT EXISTS usercode    varchar(64)  NOT NULL DEFAULT '';

-- 校验：应当能看到 method/path/statuscode/durationms/clientip/usercode 六列
-- SELECT column_name, data_type, character_maximum_length
--   FROM information_schema.columns
--  WHERE table_name = 'api_access_log'
--  ORDER BY ordinal_position;
