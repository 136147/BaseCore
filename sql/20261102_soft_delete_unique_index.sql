-- 软删行仍占用唯一索引 → 把 code 唯一索引改成“只约束未删除行”的部分唯一索引
-- 症状：删掉一条系统配置/流水号规则/租户后再新增同编码，接口直接报
--       23505: duplicate key value violates unique constraint "index_xxx_code"
--       而界面上的编码查重（SQlSugar NotDel）又查不到冲突，用户无从下手。
-- 适用：PostgreSQL（CodeFirst 建出的普通唯一索引；其他库需按方言改写）。

DROP INDEX IF EXISTS index_sys_config_code;
CREATE UNIQUE INDEX index_sys_config_code
    ON public.sys_config USING btree (code DESC, tenantid DESC)
    WHERE isdeleted = false;

DROP INDEX IF EXISTS index_sys_number_rule_code;
CREATE UNIQUE INDEX index_sys_number_rule_code
    ON public.sys_number_rule USING btree (code DESC, tenantid DESC)
    WHERE isdeleted = false;

DROP INDEX IF EXISTS index_sys_tenant_code;
CREATE UNIQUE INDEX index_sys_tenant_code
    ON public.sys_tenant USING btree (code DESC, tenantid DESC)
    WHERE isdeleted = false;