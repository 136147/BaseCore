-- 0017：界面品牌补「默认打开菜单页签」列
--
-- 背景：平台配置 / 租户配置的「默认打开菜单页签」要记住一个菜单路径（如 /sys/user），
-- 登录成功后按它落地；平台身份读平台行（scope=0），租户身份读自己那一行（scope=1）。
-- 留空 = 各自身份的首页（/admin/plat/home 或 /admin/home）；路径不在导航树里时同样退回首页。
--
-- 正常升级由 DBInit.cs 的自愈段（MigrateBranding 之后 EnsureNullableVarcharColumn("sys_branding","homepath",300)）
-- 补齐，本脚本只用于 Migrate 模式或手工部署兜底；列可空，存量行不受影响。
-- 注意：不要改历史脚本（SchemaMigrator 比对 SYS_SCHEMA_VERSION 里记录的 SHA256），新增改动一律追加新文件。

ALTER TABLE sys_branding ADD COLUMN IF NOT EXISTS homepath varchar(300) NULL;

COMMENT ON COLUMN sys_branding.homepath IS '默认打开菜单页签（登录后落地的菜单路径，如 /sys/user；空=首页）';
