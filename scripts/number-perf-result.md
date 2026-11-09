# BaseCore 流水号规则生成 —— 容量与性能压测结果

- 环境：`http://127.0.0.1:5199`（宿主已在运行，全程未重启、未编译）
- 时间：2026-11-06 17:39:49 ~ 17:41:07（约 78 秒，含 65 秒限流窗口等待）
- 租户：`DEFAULT`，账号 `tenantadmin`，接口 `POST /api/SysNumberRule/Generate`
- 压测规则：`PERF_SEQ_PROBE`（API 传 `perf_seq_probe`，服务层 `Normalize()` 强制转大写）
  - SequenceDigit=8，ResetType=None(0)，StartSequence=1，无前缀/后缀/日期占位符，isEnabled=true
  - 号段空间上限 99999999，本次共消耗 209000，未触发「流水号超出范围！」
- 原始数据：同目录 `number-perf-result.json`（脚本自动落盘）

## 一、场景 A：单次大批量 count=100000

| 指标 | 数值 |
|---|---|
| HTTP 状态 | 200 |
| 往返耗时 | **39 ms** |
| 返回条数 | 100000（`numbers` 数组长度一致） |
| 吞吐 | **2 564 102.6 条/秒** |
| 响应体大小 | 1 100 205 字节 ≈ **1.049 MB** |
| 首号 / 尾号 | `00000001`（startSeq=1） / `00100000`（endSeq=100000） |

## 二、场景 B：100 次 × count=1000（小批量高频）

| 指标 | 数值 |
|---|---|
| 成功 / 失败 | **100 / 0** |
| 429（IP 限流） | 0（跑前等了 65 秒窗口） |
| 409（等锁超时） | **0** |
| 总耗时 | **1312 ms** |
| 平均耗时 | **10.2 ms** |
| P50 / P95 | **10 ms / 12 ms**（min 8 ms，max 38 ms） |
| 吞吐 | **76 219.5 条/秒** |
| 号段 | 首段 `109001~110000`，末段 `208001~209000`，共 100 段 |
| 连续性 | `start_{n+1} = start_n + 1000` 全部成立：**无重号（duplicateSeq=0）、无跳号（missingSeq=0）** |

## 三、场景 C：8 个并发 × count=1000

拆成两轮，因为第一轮暴露了一个并非「锁」的拦截器（见下文发现 1）。

### C-1 请求体完全相同（触发重复提交过滤）

| 指标 | 数值 |
|---|---|
| 墙钟 | **512 ms** |
| 成功 | **1 / 8** |
| 429-重复提交（`操作正在处理中，请勿重复提交。`） | **7** |
| 429-IP 限流 | 0 |
| 409-DlsTranLock 等锁超时 | **0** |
| 失败 | 0 |
| 生成条数 / 吞吐 | 1000 条 / 1953.1 条/秒 |
| 号段 | 1 段，`100001~101000`，互不重叠 |

### C-2 请求体互不相同（`params.probe = 0..7`，绕过去重测真实并发）

| 指标 | 数值 |
|---|---|
| 墙钟 | **771 ms** |
| 成功 | **8 / 8** |
| 429 / 409 / 失败 | 0 / 0 / 0 |
| 生成条数 / 吞吐 | 8000 条 / **10 376.1 条/秒** |
| 号段 | 8 段，`101001~109000`，startSeq 去重后 8 个，**互不重叠** |

对比：C-2 的 8 并发吞吐 10376 条/秒 < B 串行的 76219 条/秒，说明并发在锁上被**串行化**（8 个请求排队过
`DlsTranLock` + 单行 `SYS_NUMBER_RULE` 回写），并发不加吞吐，只加延迟。

## 四、数据库 / Redis 汇总校验（DB 侧最终数字）

| 校验项 | 实测 | 期望 | 结论 |
|---|---|---|---|
| `SYS_NUMBER_RULE.NowSeq` | **209000** | 209000 | ✅ |
| `SYS_NUMBER_RULE.LastNumber` | **`00209000`** | 208000+1000 的末号 | ✅ |
| `SYS_NUMBER_LOG` 行数 | **110** | 110（A 1 + B 100 + C1 1 + C2 8） | ✅ |
| `SUM(SYS_NUMBER_LOG.Nums)` | **209000** | 209000 | ✅ |
| Redis `number:seq:DEFAULT:PERF_SEQ_PROBE:` | **209000** | 209000 | ✅ |
| 全局号段覆盖 | 110 段覆盖 **1..209000**，gaps=[] overlaps=[] | 连续无重叠 | ✅ |

请求总量 = 100000 + 100×1000 + 1×1000 + 8×1000 = **209000**，与上表逐项一致。

## 五、清理复核（硬删，非软删）

脚本 `finally` 中执行：

```sql
DELETE FROM sys_number_log  WHERE rulecode = 'PERF_SEQ_PROBE';   -- 删除 110 行
DELETE FROM sys_number_rule WHERE code     = 'PERF_SEQ_PROBE';   -- 删除 1 行
```

- Redis db4 `DEL number:seq:DEFAULT:PERF_SEQ_PROBE:` → 1 个键删除，无残留锁
- 独立复核（脚本外再次查询）：
  - `select count(*) from sys_number_rule where code='perf_seq_probe'` → **0**
  - `select count(*) from sys_number_log where rulecode='perf_seq_probe'` → **0**
  - Redis db4 `KEYS number:seq:*` → 12 个历史键（T2/TEST/CDPNR_*/sys_api_token 等，属他人数据，未触碰），**0 个 PERF 键**
  - 全库回归：`SYS_NUMBER_RULE` 8 → **8** 行，`SYS_NUMBER_LOG` 202 → **202** 行（跑前跑后一致）

## 六、复跑命令

```powershell
# 完整压测（默认 A=100000、B=100×1000、C=8×1000，约 80 秒，跑完自动硬删清理）
powershell -NoProfile -ExecutionPolicy Bypass -File F:\136147\BaseCore\scripts\number-perf.ps1

# 冒烟（几秒钟）
powershell -NoProfile -ExecutionPolicy Bypass -File F:\136147\BaseCore\scripts\number-perf.ps1 `
    -CountABatch 2000 -IterB 10 -CountB 100 -Concurrency 4 -CountC 100 -NoPace

# 换环境 / 自定义规模
powershell -NoProfile -ExecutionPolicy Bypass -File F:\136147\BaseCore\scripts\number-perf.ps1 `
    -BaseUrl http://127.0.0.1:5199 -Account tenantadmin -Password 'Tenant@2026' -TenantId DEFAULT `
    -CountABatch 100000 -IterB 100 -CountB 1000 -Concurrency 8 -CountC 1000 `
    -RateWindowPauseSeconds 65 -PgUser ywz -PgPassword 1234 -PgDatabase BaseCoreDb
```

可用参数：`-BaseUrl -Account -Password -TenantId -DeviceType -RuleCode -SequenceDigit -CountABatch
-IterB -CountB -Concurrency -CountC -RateWindowPauseSeconds -NoPace -SkipCleanup -PsqlPath -PgHost
-PgPort -PgUser -PgPassword -PgDatabase -RedisHost -RedisPort -RedisSequenceDb -ReportPath`。
`-SkipCleanup` 只用于排障，会把测试数据留在库里，用完必须自己硬删。

## 七、过程中发现的问题（按重要性）

1. **「并发 429」不是限流也不是锁，而是重复提交过滤器**：`DuplicateSubmitFilter`
   （`BaseCore.Core\Filter\DuplicateSubmit\DuplicateSubmitFilter.cs`，注册在
   `BaseCore.Core\Ex\WebApplicationBuilderExtensions.cs:239`）对 `generate` 这类写操作按
   `dup:submit:{tenantId}:{userId}:{method}:{path}:{bodyHash}` 抢 Redis 锁（15 秒），同一用户 + 同一接口 +
   **同一请求体**在执行期内只放行一个，其余直接返回
   `{"succeeded":false,"code":429,"message":"操作正在处理中，请勿重复提交。"}`。
   这一点对客户端影响很大：**前端「点两次」或并发重试同一笔请求会被静默拦掉**，且返回码是 429 而不是 200/409，
   容易被误判成限流。C-1 的 7/8 就是它。
2. **DlsTranLock 在本次压测中完全没有产生 409**：API 层 `[DlsTranLock(key:"NumberDlsApi层:{Code}:TTTT{TenantId}",
   Wait=true, WaitMilliseconds=100)]`，`DlsTranLockAttribute.MaxWaitTimes=50` → 最多等 50×100ms=5s 才回
   「流水号正在生成中，请稍后再试」（409）。因为单次生成只要 10ms 量级，8 个并发排队远小于 5 秒，
   所以 409=0。只有当单次生成 > 数百毫秒（例如 count 很大、日志表写放大）时才可能撞 409。
3. **IP 限流是真的，会污染压测**：所有接口 100 次/分钟/IP（`appsettings.json` GeneralRules），
   `IpWhitelist` 未启用，窗口按「最后一次请求 + ~60s」滑动。100×1000 的场景 B 正好吃满配额，
   所以脚本必须在 B 之前等一个窗口（本次 65 秒），否则 429 会混进来；429 已在脚本里与业务失败分开统计。
4. **单次 10 万条的响应体 1.05 MB，其中绝大部分是 `numbers` 字符串数组**：`NumberSequenceOutDto`
   返回完整号段列表（每条 8 位 + JSON 引号逗号 ≈ 11 字节）。10 万条 = 1.1 MB 单响应，
   若前端只需要「起止号 + 条数」，这个字段是纯粹的带宽/序列化浪费（39ms 里相当一部分是 JSON 序列化与传输）。
5. **写日志不是瓶颈（每批 1 行）**：`GenerateAsync` 对每次请求只插 **1 行** `SYS_NUMBER_LOG`
   （`StartNumber/EndNumber/Nums=count`），不是每条号一行，所以 100 次调用只产生 100 行日志，
   日志表增长量与请求次数同阶、与生成条数无关。DB 侧真正的成本是每次请求 1 次 `SYS_NUMBER_RULE` 单行回写
   （`LastNumber/NowSeq`）+ 1 次日志插入。
6. **规则 Code 大小写陷阱**：`Normalize()` 把 Code 转大写存储，而 `GenerateAsync` 用
   `.Where(x => x.Code == data.Code)` 精确匹配，PostgreSQL 区分大小写 → 用小写 `perf_seq_probe` 请求会得到
   500「流水号规则 perf_seq_probe 不存在！」。这是**接口契约上的坑**，建议 Generate 侧统一 `ToUpper`。
7. **单请求吞吐极高但并发不扩容**：串行 76k 条/秒、单次 10 万条 2.56M 条/秒；8 并发反而只有 10.4k 条/秒，
   说明「取号」是严格串行的临界区（Redis Lua + 行回写 + 锁），并发只增加排队延迟。
   容量结论：**该接口适合少量大 count 调用**（一次拿一大批），不适合高频小批量或前端并发循环取号。
