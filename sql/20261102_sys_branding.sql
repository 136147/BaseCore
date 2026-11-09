-- =============================================================
-- 界面品牌配置独立表（平台一套 / 每个租户各一套）
-- 日期：2026-11-02
-- 说明：
--   1. 早期版本把品牌拆成 SYS_PLAT_CONFIG（平台）与 SYS_CONFIG（租户）里的
--      ui.title / ui.logo / ui.footer / ui.primaryColor 四行键值对，
--      改一个品牌要写四行、租户侧还占用系统配置的编码空间。
--   2. 现在统一落到 SYS_BRANDING：一行 = 一套完整品牌，
--      Scope 区分平台(0)/租户(1)，TenantId 平台行固定 PLATFORM、租户行写租户编码。
--   3. 程序启动时由 DBInit 自动建表并做一次性迁移（先把 SYS_BRANDING 里已有数据判空，
--      已迁移过就直接跳过），迁移完删掉旧键值行；
--      下游如果关掉了自动初始化（appsettings 的 DBConfig:InitDB = false），
--      可以手工执行本脚本完成建表，再按“迁移 SQL”一段自己搬数据。
-- =============================================================

-- ---------- 1. 建表 ----------
CREATE TABLE IF NOT EXISTS sys_branding (
    id           numeric(20, 0) NOT NULL PRIMARY KEY,
    tenantid     varchar(255)   NULL,
    orgid        numeric(20, 0) NOT NULL,
    isdeleted    boolean        NOT NULL DEFAULT false,
    isenabled    boolean        NOT NULL DEFAULT true,
    createdid    numeric(20, 0) NOT NULL DEFAULT 0,
    updatedid    numeric(20, 0) NULL,
    createdtime  timestamp      NOT NULL DEFAULT now(),
    updatedtime  timestamp      NULL,
    scope        integer        NOT NULL DEFAULT 0,
    title        varchar(100)   NOT NULL DEFAULT '',
    logo         varchar(500)   NULL,
    footer       varchar(200)   NULL,
    primarycolor varchar(50)    NULL,
    att1         varchar(10)    NULL,
    att2         varchar(10)    NULL,
    att3         varchar(10)    NULL,
    num1         numeric(20, 2) NULL,
    num2         numeric(20, 2) NULL,
    num3         numeric(20, 2) NULL,
    date1        timestamp      NULL,
    date2        timestamp      NULL,
    date3        timestamp      NULL
);

COMMENT ON TABLE sys_branding IS '界面品牌配置（Scope 0=平台 1=租户）';
COMMENT ON COLUMN sys_branding.scope IS '作用范围：0=平台，1=租户';
COMMENT ON COLUMN sys_branding.tenantid IS '租户编码：平台行固定 PLATFORM，租户行写租户编码';
COMMENT ON COLUMN sys_branding.title IS '界面名称（浏览器标题 / 侧栏品牌 / 登录页标题）';
COMMENT ON COLUMN sys_branding.logo IS 'Logo 图片地址（空则用名称前两个字的方块标记）';
COMMENT ON COLUMN sys_branding.footer IS '页脚文字';
COMMENT ON COLUMN sys_branding.primarycolor IS '主色，如 #0d6efd';

CREATE INDEX IF NOT EXISTS index_sys_branding_scope ON sys_branding (scope, tenantid);
CREATE INDEX IF NOT EXISTS index_sys_branding_createdtime ON sys_branding (createdtime DESC);
CREATE INDEX IF NOT EXISTS index_sys_branding_updatedtime ON sys_branding (updatedtime DESC);

-- ---------- 2. 迁移 SQL（手工搬数据时用；程序自动迁移会做同样的事） ----------
-- 平台品牌：把 SYS_PLAT_CONFIG 的四行合成一行
INSERT INTO sys_branding (id, tenantid, orgid, isdeleted, isenabled, createdid, createdtime,
                          scope, title, logo, footer, primarycolor)
SELECT floor(random() * 900000000000000 + 100000000000000)::numeric,
       'PLATFORM',
       1,
       false,
       true,
       1,
       now(),
       0,
       COALESCE(MAX(CASE WHEN lower(code) = 'ui.title' THEN value END), 'BaseCore 管理后台'),
       COALESCE(MAX(CASE WHEN lower(code) = 'ui.logo' THEN value END), ''),
       COALESCE(MAX(CASE WHEN lower(code) = 'ui.footer' THEN value END), ''),
       COALESCE(MAX(CASE WHEN lower(code) = 'ui.primarycolor' THEN value END), '#0d6efd')
FROM plat_config
WHERE isdeleted = false
  AND lower(code) IN ('ui.title', 'ui.logo', 'ui.footer', 'ui.primarycolor')
HAVING COUNT(*) > 0
  AND NOT EXISTS (SELECT 1 FROM sys_branding WHERE scope = 0 AND tenantid = 'PLATFORM');

-- 租户品牌：按租户分组，每租户一行（没有名称的租户不迁，等于沿用平台配置）
INSERT INTO sys_branding (id, tenantid, orgid, isdeleted, isenabled, createdid, createdtime,
                          scope, title, logo, footer, primarycolor)
SELECT floor(random() * 900000000000000 + 100000000000000)::numeric,
       c.tenantid,
       1,
       false,
       true,
       1,
       now(),
       1,
       COALESCE(MAX(CASE WHEN lower(c.code) = 'ui.title' THEN c.value END), 'BaseCore 管理后台'),
       COALESCE(MAX(CASE WHEN lower(c.code) = 'ui.logo' THEN c.value END), ''),
       COALESCE(MAX(CASE WHEN lower(c.code) = 'ui.footer' THEN c.value END), ''),
       COALESCE(MAX(CASE WHEN lower(c.code) = 'ui.primarycolor' THEN c.value END), '#0d6efd')
FROM sys_config c
WHERE c.isdeleted = false
  AND c.tenantid IS NOT NULL
  AND c.tenantid <> ''
  AND lower(c.code) IN ('ui.title', 'ui.logo', 'ui.footer', 'ui.primarycolor')
  AND NOT EXISTS (SELECT 1 FROM sys_branding b WHERE b.scope = 1 AND b.tenantid = c.tenantid)
GROUP BY c.tenantid
HAVING MAX(CASE WHEN lower(c.code) = 'ui.title' THEN c.value END) IS NOT NULL;

-- ---------- 3. 清理旧键值行（迁完就别留两处数据源） ----------
DELETE FROM plat_config WHERE lower(code) IN ('ui.title', 'ui.logo', 'ui.footer', 'ui.primarycolor');
DELETE FROM sys_config  WHERE lower(code) IN ('ui.title', 'ui.logo', 'ui.footer', 'ui.primarycolor');

-- ---------- 4. 校验 ----------
-- SELECT scope, tenantid, title, footer, primarycolor FROM sys_branding ORDER BY scope, tenantid;
