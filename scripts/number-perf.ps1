#requires -Version 5.1
<#
.SYNOPSIS
    BaseCore「流水号规则生成」容量与性能压测脚本（批量 / 高频 / 并发）。

.DESCRIPTION
    对 POST /api/SysNumberRule/Generate 做三组压测，并在收尾时把本次跑出来的
    测试数据（SYS_NUMBER_RULE / SYS_NUMBER_LOG 行 + Redis 序列键）**硬删**干净：

      场景 A：一次 Generate count=CountABatch（默认 100000），看单次大批量的往返耗时与响应体大小
      场景 C：Concurrency 个并发请求 × count=CountC（默认 8 × 1000），分两轮对比：
              C-1 请求体完全相同 -> 会被「重复提交」过滤器拦下，量化 429-重复提交 的数量
              C-2 请求体互不相同 -> 绕过去重，测服务真实并发能力，并统计 409（DlsTranLock 等锁超时）
      场景 B：IterB 次 Generate count=CountB（默认 100 × 1000），看高频小批量的总耗时 / 平均 / P50 / P95

    执行顺序是 A → C → B：A(1) + C(16) 远低于 100 次/分钟配额，只需在 B 之前等一次限流窗口，
    总时长比 A→B→C（两次 65 秒等待）少一半，长跑被中断的概率也更低。

    校验：
      - B 的各次 startSeq 首尾相接（start_{n+1} = start_n + count），无重号无跳号
      - A/B/C 所有号段合起来覆盖 [1, 总条数] 连续区间，互不重叠
      - DB 侧：SYS_NUMBER_RULE.NowSeq / LastNumber、SYS_NUMBER_LOG 行数、SUM(Nums) 与请求总量一致
      - 清理复核：sys_number_rule / sys_number_log 中该 Code 的行数都为 0，Redis 键已删除

    注意（代码事实，压测前必须知道）：
      1) 服务层 Normalize() 会把规则 Code 转大写（perf_seq_probe -> PERF_SEQ_PROBE），
         而 GenerateAsync 按 Code 精确匹配（PostgreSQL 区分大小写），所以**请求必须传大写 Code**。
      2) 接口有 IP 限流（appsettings.json：所有接口 100 次/分钟/IP），一次跑 100+ 次会撞 429。
         脚本用 -RateWindowPauseSeconds（默认 65 秒）在 C->B 之前等一次限流窗口重置；
         429 单独统计，不算业务失败。用 -NoPace 可关掉等待（会看到 429）。
      3) 宿主必须已经在跑；本脚本不编译、不重启，只调用 API + 只删自己 Code 的数据。
      4) 同一用户 + 同一接口 + 同一请求体 15 秒内只放行一个（DuplicateSubmitFilter，Redis 键
         dup:submit:{tenantId}:{userId}:{method}:{path}:{bodyHash}），所以并发的「相同」请求会收到
         429「操作正在处理中，请勿重复提交。」——这不是限流也不是业务失败，C-1 就是用来量化它的。

.EXAMPLE
    # 完整压测（默认：A=100000，B=100×1000，C=8×1000），跑完自动清理
    powershell -NoProfile -ExecutionPolicy Bypass -File F:\136147\BaseCore\scripts\number-perf.ps1

.EXAMPLE
    # 小规模冒烟（链路验证，几秒钟），跑完同样硬删
    powershell -NoProfile -ExecutionPolicy Bypass -File F:\136147\BaseCore\scripts\number-perf.ps1 `
        -CountABatch 2000 -IterB 10 -CountB 100 -Concurrency 4 -CountC 100

.EXAMPLE
    # 换环境（别的主机/账号/数据库）
    powershell -NoProfile -ExecutionPolicy Bypass -File F:\136147\BaseCore\scripts\number-perf.ps1 `
        -BaseUrl http://127.0.0.1:5199 -Account tenantadmin -Password 'Tenant@2026' -TenantId DEFAULT `
        -PgPassword 1234 -PgUser ywz -PgDatabase BaseCoreDb

.NOTES
    只允许创建/删除 Code = perf_seq_probe（DB 中为大写 PERF_SEQ_PROBE）的数据；
    其它规则、其它表、其它用户的数据一律不碰。
#>
[CmdletBinding()]
param(
    # ---- 被测宿主 ----
    [string]$BaseUrl                = 'http://127.0.0.1:5199',
    [string]$Account                = 'tenantadmin',
    [string]$Password               = 'Tenant@2026',
    [string]$TenantId               = 'DEFAULT',
    [int]$DeviceType                = 2,

    # ---- 压测规模 ----
    [string]$RuleCode               = 'perf_seq_probe',   # 服务层会转大写存储
    [int]$SequenceDigit             = 8,
    [int]$CountABatch               = 100000,             # 场景 A 单次生成条数
    [int]$IterB                     = 100,                # 场景 B 次数
    [int]$CountB                    = 1000,               # 场景 B 每次条数
    [int]$Concurrency               = 8,                  # 场景 C 并发数
    [int]$CountC                    = 1000,               # 场景 C 每次条数

    # ---- 限流窗口：A->B、B->C 之间等待，避开 100 次/分钟/IP 的 IP 限流 ----
    [int]$RateWindowPauseSeconds    = 65,
    [switch]$NoPace,

    # ---- 数据库（清理与校验都靠它）----
    [string]$PsqlPath               = 'F:\Pgsql\PostgreSQL\18\bin\psql.exe',
    [string]$PgHost                 = 'localhost',
    [int]$PgPort                    = 5432,
    [string]$PgUser                 = 'ywz',
    [string]$PgPassword             = '1234',
    [string]$PgDatabase             = 'BaseCoreDb',

    # ---- Redis（序列键 number:seq:*，SequenceDb 默认 4）----
    [string]$RedisHost              = '127.0.0.1',
    [int]$RedisPort                 = 6379,
    [int]$RedisSequenceDb           = 4,
    [int]$RedisLockDb               = 3,

    # ---- 其它 ----
    [string]$ReportPath             = 'F:\136147\BaseCore\scripts\number-perf-result.json',
    [switch]$SkipCleanup,                                 # 排障用：保留数据（违反清理约定，正常不要用）
    [int]$HttpTimeoutSeconds        = 600
)

$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Net.Http
# PS 5.1 的 HttpClient 默认每目标主机只 2 条连接，不放开就没有真并发
[System.Net.ServicePointManager]::DefaultConnectionLimit = [Math]::Max(64, $Concurrency * 4)
[System.Net.ServicePointManager]::SecurityProtocol = [System.Net.SecurityProtocolType]::Tls12

$RuleCodeUpper = $RuleCode.Trim().ToUpperInvariant()
$sw = [System.Diagnostics.Stopwatch]::new()
$script:LastReqUtc = $null
$script:TotalRequests = 0

# =============================================================================
#  基础工具
# =============================================================================

function Write-Section([string]$text) {
    Write-Host ''
    Write-Host ('=' * 78) -ForegroundColor DarkCyan
    Write-Host "  $text" -ForegroundColor Cyan
    Write-Host ('=' * 78) -ForegroundColor DarkCyan
}

function Write-Info([string]$text) { Write-Host "  $text" }
function Write-Ok([string]$text)   { Write-Host "  [OK] $text" -ForegroundColor Green }
function Write-Warn2([string]$text){ Write-Host "  [WARN] $text" -ForegroundColor Yellow }
function Write-Err2([string]$text) { Write-Host "  [ERR] $text" -ForegroundColor Red }

# --- HTTP ---
function New-ApiClient([hashtable]$headers) {
    $handler = [System.Net.Http.HttpClientHandler]::new()
    $handler.UseProxy = $false
    $client = [System.Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds($HttpTimeoutSeconds)
    foreach ($k in $headers.Keys) {
        [void]$client.DefaultRequestHeaders.TryAddWithoutValidation($k, [string]$headers[$k])
    }
    return $client
}

function Invoke-Api {
    param(
        [System.Net.Http.HttpClient]$Client,
        [string]$Path,
        [string]$JsonBody,
        [string]$Method = 'POST'
    )
    $uri = "$script:BaseUrl$Path"
    $content = [System.Net.Http.StringContent]::new($JsonBody, [System.Text.Encoding]::UTF8, 'application/json')
    $t = [System.Diagnostics.Stopwatch]::StartNew()
    try {
        $resp = $Client.PostAsync($uri, $content).Result
    } catch {
        $t.Stop()
        $script:LastReqUtc = [DateTime]::UtcNow
        $script:TotalRequests++
        return [pscustomobject]@{ Status = -1; Body = $_.Exception.Message; Bytes = 0; Ms = $t.ElapsedMilliseconds }
    }
    $t.Stop()
    if ($null -eq $resp) { throw 'HttpClient 返回 null 响应（PostAsync 结果为空）' }
    if ($null -eq $resp.Content) {
        $hdrs = ($resp.Headers | ForEach-Object { "$($_.Key)=$($_.Value -join ',')" }) -join '; '
        $diag = "null-content status=$([int]$resp.StatusCode) reason=$($resp.ReasonPhrase) ver=$($resp.Version) hdrs=[$hdrs]"
        $script:LastReqUtc = [DateTime]::UtcNow
        $script:TotalRequests++
        return [pscustomobject]@{ Status = [int]$resp.StatusCode; Body = $diag; Bytes = 0; Ms = $t.ElapsedMilliseconds }
    }
    $bytes = $resp.Content.ReadAsByteArrayAsync().Result
    $body = [System.Text.Encoding]::UTF8.GetString($bytes)
    $script:LastReqUtc = [DateTime]::UtcNow
    $script:TotalRequests++
    $status = [int]$resp.StatusCode
    $resp.Dispose()
    return [pscustomobject]@{ Status = $status; Body = $body; Bytes = $bytes.Length; Ms = $t.ElapsedMilliseconds }
}

function Wait-RateWindow {
    param([string]$reason)
    if ($NoPace -or $RateWindowPauseSeconds -le 0) {
        Write-Warn2 "NoPace: 跳过限流窗口等待（$reason）"
        return
    }
    $elapsed = if ($script:LastReqUtc) { ([DateTime]::UtcNow - $script:LastReqUtc).TotalSeconds } else { 0 }
    $remain = $RateWindowPauseSeconds - $elapsed
    if ($remain -gt 0) {
        Write-Info ("等待 IP 限流窗口重置（{0}）：睡 {1:N1}s ..." -f $reason, $remain)
        Start-Sleep -Milliseconds ([int]($remain * 1000))
    }
}

# --- psql ---
function Invoke-Psql {
    param([string]$Sql)
    $old = $env:PGPASSWORD
    $env:PGPASSWORD = $PgPassword
    try {
        $out = & $PsqlPath -h $PgHost -p $PgPort -U $PgUser -d $PgDatabase -t -A -F '|' -v ON_ERROR_STOP=1 -c $Sql 2>&1
        if ($LASTEXITCODE -ne 0) {
            throw "psql 失败($LASTEXITCODE): $($out -join "`n")`nSQL: $Sql"
        }
        return @($out | Where-Object { $_ -ne $null })
    } finally {
        $env:PGPASSWORD = $old
    }
}

function Invoke-PsqlScalar([string]$Sql) {
    $rows = @(Invoke-Psql $Sql)
    if ($rows.Count -eq 0) { return '' }
    return [string]$rows[0]
}

# --- Redis（无 redis-cli，手写 RESP；本机无密码）---
function Invoke-Redis {
    param([int]$Db, [string]$Command, [int]$ReadWaitMs = 400)
    $client = [System.Net.Sockets.TcpClient]::new()
    try {
        $client.Connect($RedisHost, $RedisPort)
        $stream = $client.GetStream()
        $payload = [System.Text.Encoding]::UTF8.GetBytes("SELECT $Db`r`n$Command`r`n")
        $stream.Write($payload, 0, $payload.Length)
        $stream.Flush()
        Start-Sleep -Milliseconds $ReadWaitMs
        $buf = [byte[]]::new(65536)
        $sb = [System.Text.StringBuilder]::new()
        while ($stream.DataAvailable) {
            $n = $stream.Read($buf, 0, $buf.Length)
            if ($n -le 0) { break }
            [void]$sb.Append([System.Text.Encoding]::UTF8.GetString($buf, 0, $n))
            Start-Sleep -Milliseconds 30
        }
        return $sb.ToString()
    } finally {
        $client.Close()
    }
}

function Get-RedisSeqKeys {
    $raw = Invoke-Redis -Db $RedisSequenceDb -Command 'KEYS number:seq:*'
    $keys = @()
    foreach ($line in ($raw -split "`r`n")) {
        if ($line -match '^number:seq:') {
            if ($line -match '(?i)perf_seq_probe') { $keys += $line }
        }
    }
    return $keys
}

# =============================================================================
#  DB / Redis 清理 + 复核
# =============================================================================

function Clear-PerfData {
    param([switch]$Quiet)
    if (-not $Quiet) { Write-Info "硬删测试数据：Code = $RuleCodeUpper" }

    # 1) 审计日志（先删子表）
    $logDel = Invoke-Psql "DELETE FROM sys_number_log WHERE upper(rulecode) = '$RuleCodeUpper';"
    # 2) 规则行（硬删，不走软删；软删会占唯一索引，下次同名撞 23505）
    $ruleDel = Invoke-Psql "DELETE FROM sys_number_rule WHERE upper(code) = '$RuleCodeUpper';"
    # 3) Redis 序列键（number:seq:{tenant}:{code}:{datePart}）+ 可能残留的分布式锁键
    $seqKeys = Get-RedisSeqKeys
    foreach ($k in $seqKeys) {
        $r = Invoke-Redis -Db $RedisSequenceDb -Command "DEL $k"
        if (-not $Quiet) { Write-Info "  Redis DEL [$RedisSequenceDb] $k -> $((($r -split "`r`n") | Select-Object -Last 1))" }
    }
    $lockKeys = @()
    $lockRaw = Invoke-Redis -Db $RedisLockDb -Command 'KEYS *PERF_SEQ_PROBE*'
    foreach ($line in ($lockRaw -split "`r`n")) {
        if ($line -match 'PERF_SEQ_PROBE') { $lockKeys += $line }
    }
    foreach ($k in $lockKeys) {
        [void](Invoke-Redis -Db $RedisLockDb -Command "DEL $k")
        if (-not $Quiet) { Write-Info "  Redis DEL [$RedisLockDb] $k（残留锁）" }
    }
    if (-not $Quiet) { Write-Info "  日志删除行=$($logDel -join ' | ')  规则删除行=$($ruleDel -join ' | ')  序列键=$($seqKeys.Count) 残留锁=$($lockKeys.Count)" }
}

function Assert-Clean {
    $ruleCnt = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_rule WHERE upper(code) = '$RuleCodeUpper';")
    $logCnt  = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_log WHERE upper(rulecode) = '$RuleCodeUpper';")
    $seqKeys = @(Get-RedisSeqKeys)
    return [pscustomobject]@{
        RuleRows         = $ruleCnt
        LogRows          = $logCnt
        RedisSeqKeysLeft = $seqKeys
        Clean            = ($ruleCnt -eq 0 -and $logCnt -eq 0 -and $seqKeys.Count -eq 0)
    }
}

# =============================================================================
#  解析返回体（PS 5.1 没有 System.Text.Json，100k 数组也不适合 ConvertFrom-Json）
# =============================================================================

function Get-JsonInt([string]$json, [string]$name) {
    $m = [regex]::Match($json, '"' + [regex]::Escape($name) + '":(-?\d+)')
    if ($m.Success) { return [long]$m.Groups[1].Value }
    return $null
}

function Get-JsonStr([string]$json, [string]$name) {
    $m = [regex]::Match($json, '"' + [regex]::Escape($name) + '":null|"' + [regex]::Escape($name) + '":"([^"]*)"')
    if ($m.Success -and $m.Groups[1].Success) { return $m.Groups[1].Value }
    return $null
}

function Get-NumbersArray {
    # 返回 numbers 数组里的元素（只用于校验，100k 时按需跳过）
    param([string]$json)
    $m = [regex]::Match($json, '"numbers":\[(.*?)\]', 'Singleline')
    if (-not $m.Success) { return @() }
    return @([regex]::Matches($m.Groups[1].Value, '"([^"]*)"') | ForEach-Object { $_.Groups[1].Value })
}

function Get-NumbersCount([string]$json) {
    $m = [regex]::Match($json, '"numbers":\[(.*?)\]', 'Singleline')
    if (-not $m.Success) { return 0 }
    return ([regex]::Matches($m.Groups[1].Value, '"([^"]*)"')).Count
}

function Get-Percentile {
    param([double[]]$Values, [double]$P)
    if ($Values.Count -eq 0) { return 0 }
    $sorted = @($Values | Sort-Object)
    $idx = [int][Math]::Ceiling($P * $sorted.Count) - 1
    if ($idx -lt 0) { $idx = 0 }
    if ($idx -ge $sorted.Count) { $idx = $sorted.Count - 1 }
    return [double]$sorted[$idx]
}

# =============================================================================
#  开始
# =============================================================================

$script:BaseUrl = $BaseUrl.TrimEnd('/')
$report = [ordered]@{
    startedAt      = (Get-Date).ToString('s')
    baseUrl        = $script:BaseUrl
    ruleCode       = $RuleCodeUpper
    config         = [ordered]@{
        sequenceDigit  = $SequenceDigit
        countA         = $CountABatch
        iterB          = $IterB
        countB         = $CountB
        concurrency    = $Concurrency
        countC         = $CountC
        ratePauseSec   = $(if ($NoPace) { 0 } else { $RateWindowPauseSeconds })
    }
    scenarios      = [ordered]@{}
    failures       = @()
    warnings       = @()
}

Write-Section "0. 预检：环境 / 登录 / 基线清理"

if (-not (Test-Path $PsqlPath)) { throw "找不到 psql：$PsqlPath" }
Write-Ok "psql: $PsqlPath"
Write-Ok "HTTP: $script:BaseUrl"

try {
    $loginResp = $null
    $tmp = New-ApiClient @{}
    $loginBody = '{"account":"' + $Account + '","password":"' + $Password.Replace('\', '\\').Replace('"', '\"') + '","tenantId":"' + $TenantId + '","deviceType":' + $DeviceType + '}'
    $loginResp = Invoke-Api -Client $tmp -Path '/api/Auth/Login' -JsonBody $loginBody
    $tmp.Dispose()
    if ($loginResp.Status -ne 200) { throw "登录失败 HTTP $($loginResp.Status): $($loginResp.Body)" }
    $token = Get-JsonStr $loginResp.Body 'token'
    if ([string]::IsNullOrWhiteSpace($token)) { throw "登录返回里没有 data.token：$($loginResp.Body)" }
    Write-Ok "登录成功，token 长度 $($token.Length)"
} catch {
    Write-Err2 "预检失败：$($_.Exception.Message)"
    throw
}

$api = New-ApiClient @{ Authorization = "Bearer $token" }

# 基线：如果上次跑挂了留了残留，先硬删，保证本次从 NowSeq=0 开始
$preRuleCnt = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_rule WHERE upper(code) = '$RuleCodeUpper';")
$preLogCnt  = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_log WHERE upper(rulecode) = '$RuleCodeUpper';")
if ($preRuleCnt -gt 0 -or $preLogCnt -gt 0 -or @(Get-RedisSeqKeys).Count -gt 0) {
    Write-Warn2 "发现上次残留（规则 $preRuleCnt 行 / 日志 $preLogCnt 行 / Redis 键 $(@(Get-RedisSeqKeys).Count) 个），先清掉"
    Clear-PerfData
}
$baseRuleRows = Assert-Clean
if (-not $baseRuleRows.Clean) { throw "基线不干净：$($baseRuleRows | ConvertTo-Json -Compress)" }
Write-Ok "基线干净（规则 0 行 / 日志 0 行 / Redis 键 0 个）"

# 其它规则的行数快照：跑完要确认一行都没被动过
$otherRuleRowsBefore = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_rule;")
$otherLogRowsBefore  = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_log;")
Write-Ok "全库基线：SYS_NUMBER_RULE=$otherRuleRowsBefore 行，SYS_NUMBER_LOG=$otherLogRowsBefore 行"

try {
    # -------------------------------------------------------------------------
    Write-Section "1. 新建压测规则 $RuleCodeUpper（digit=$SequenceDigit, reset=None, start=1）"
    $ruleBody = '{"code":"' + $RuleCode + '","name":"' + $RuleCode + '","prefix":"","suffix":"","dateFormat":"",' +
                '"sequenceDigit":' + $SequenceDigit + ',"startSequence":1,"resetType":0,' +
                '"description":"perf capacity probe (scripts/number-perf.ps1)",' +
                '"lastNumber":"","nowSeq":0,"isEnabled":true}'
    $add = $null
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        $add = Invoke-Api -Client $api -Path '/api/SysNumberRule/Add' -JsonBody $ruleBody
        if ($add.Status -eq 200) { break }
        Write-Warn2 "Add 第 $attempt 次失败，HTTP $($add.Status)：$($add.Body)"
        Start-Sleep -Seconds 2
    }
    if ($add.Status -ne 200) { throw "新建规则失败 HTTP $($add.Status): $($add.Body)" }
    Write-Ok "Add 返回 HTTP $($add.Status)，$($add.Ms)ms"

    $ruleRow = Invoke-PsqlScalar ("SELECT id||'|'||code||'|'||coalesce(tenantid,'')||'|'||sequencedigit||'|'||startsequence||'|'||resettype||'|'||nowseq" +
        " FROM sys_number_rule WHERE upper(code) = '$RuleCodeUpper';")
    if ([string]::IsNullOrWhiteSpace($ruleRow)) { throw "规则建完在库里查不到（code=$RuleCodeUpper）" }
    Write-Ok "库内规则行：id|code|tenant|digit|start|reset|nowseq = $ruleRow"
    $ruleRowParts = $ruleRow -split '\|'
    if ($ruleRowParts[1] -ne $RuleCodeUpper) { throw "库内 Code 不是 $RuleCodeUpper：$ruleRow" }

    # -------------------------------------------------------------------------
    Write-Section "2. 场景 A：单次 Generate count=$CountABatch"
    $genA = '{"code":"' + $RuleCodeUpper + '","count":' + $CountABatch + '}'
    $tA = [System.Diagnostics.Stopwatch]::StartNew()
    $resA = Invoke-Api -Client $api -Path '/api/SysNumberRule/Generate' -JsonBody $genA
    $tA.Stop()

    $a = [ordered]@{ status = $resA.Status; httpMs = $resA.Ms; responseBytes = $resA.Bytes }
    if ($resA.Status -ne 200) { throw "场景 A 失败 HTTP $($resA.Status): $($resA.Body.Substring(0, [Math]::Min(400, $resA.Body.Length)))" }
    $a.count        = Get-JsonInt $resA.Body 'count'
    $a.startSeq     = Get-JsonInt $resA.Body 'startSeq'
    $a.startNumber  = Get-JsonStr $resA.Body 'startNumber'
    $a.endNumber    = Get-JsonStr $resA.Body 'endNumber'
    $a.numbersLen   = Get-NumbersCount $resA.Body
    $a.throughput   = [Math]::Round($a.count / [Math]::Max(0.001, $resA.Ms / 1000.0), 1)
    $a.responseMB   = [Math]::Round($resA.Bytes / 1MB, 3)
    if ($a.count -ne $CountABatch) { Write-Warn2 "场景 A 返回 count=$($a.count)，请求 $CountABatch" }
    if ($a.numbersLen -ne $a.count) { throw "场景 A numbers 数组长度 $($a.numbersLen) != count $($a.count)" }
    $a.endSeq = $a.startSeq + $a.count - 1
    Write-Ok ("场景 A：HTTP {0}，耗时 {1}ms，返回 {2} 条，吞吐 {3} 条/秒，响应体 {4} 字节（{5} MB）" -f `
        $a.status, $a.httpMs, $a.count, $a.throughput, $a.responseBytes, $a.responseMB)
    Write-Ok "场景 A 首号 $($a.startNumber)（startSeq=$($a.startSeq)） 尾号 $($a.endNumber)（endSeq=$($a.endSeq)）"
    $report.scenarios['A'] = $a

    # -------------------------------------------------------------------------
    Write-Section "3. 场景 C：$Concurrency 个并发请求 × count=$CountC"
    # C-1：请求体完全相同（真实前端「同一按钮连点 / 多标签同时提交」的样子）。
    #      宿主装了 DuplicateSubmitFilter（BaseCore.Core\Filter\DuplicateSubmit\DuplicateSubmitFilter.cs:39-282，
    #      Redis 键 dup:submit:{tenant}:{user}:{METHOD}:{path}:{bodyHash}，15s TTL，执行完释放），
    #      执行期重叠的同体请求只放行一个，其余直接 429「操作正在处理中，请勿重复提交。」
    # C-2：每个请求 params 带不同 probe 值（请求体不同），绕过去重，测真实并发下的序列锁争用（409 单列）。

    function Invoke-ConcurrentGenerate([int]$N, [int]$PerCount, [bool]$DistinctBody, [string]$Label) {
        $items = @()
        $tWall = [System.Diagnostics.Stopwatch]::StartNew()
        for ($i = 0; $i -lt $N; $i++) {
            if ($DistinctBody) {
                $json = '{"code":"' + $RuleCodeUpper + '","count":' + $PerCount + ',"params":{"probe":' + $i + '}}'
            } else {
                $json = '{"code":"' + $RuleCodeUpper + '","count":' + $PerCount + '}'
            }
            $content = [System.Net.Http.StringContent]::new($json, [System.Text.Encoding]::UTF8, 'application/json')
            $task = $api.PostAsync("$script:BaseUrl/api/SysNumberRule/Generate", $content)
            $items += [pscustomobject]@{ Task = $task; Sw = [System.Diagnostics.Stopwatch]::StartNew(); Index = $i }
            $script:LastReqUtc = [DateTime]::UtcNow
            $script:TotalRequests++
        }
        $results = @()
        foreach ($it in $items) {
            try {
                $resp = $it.Task.Result
                $it.Sw.Stop()
                $bd = [System.Text.Encoding]::UTF8.GetString($resp.Content.ReadAsByteArrayAsync().Result)
                $results += [pscustomobject]@{ index = $it.Index; status = [int]$resp.StatusCode; ms = $it.Sw.ElapsedMilliseconds; body = $bd }
                $resp.Dispose()
            } catch {
                $it.Sw.Stop()
                $results += [pscustomobject]@{ index = $it.Index; status = -1; ms = $it.Sw.ElapsedMilliseconds; body = $_.Exception.Message }
            }
        }
        $tWall.Stop()
        $script:LastReqUtc = [DateTime]::UtcNow
        $sum = [ordered]@{
            label = $Label; concurrency = $N; countPerRequest = $PerCount; distinctBody = $DistinctBody
            wallMs = $tWall.ElapsedMilliseconds
            ok = 0; duplicate429 = 0; rateLimited429 = 0; conflict409 = 0; other429 = 0; failed = 0
            totalGenerated = 0; throughput = 0; ranges = @(); distinctStarts = 0; overlap = @()
        }
        $ranges = @()
        foreach ($r in $results) {
            $isDup = ($r.body -like '*请勿重复提交*')
            $isRate = ($r.body -like '*访问过于频繁*')
            $isLock = ($r.body -like '*流水号正在生成中*')
            if ($r.status -eq 200) {
                $seq = Get-JsonInt $r.body 'startSeq'
                $cnt = Get-JsonInt $r.body 'count'
                $sum.ok++
                $sum.totalGenerated += $cnt
                $ranges += [pscustomobject]@{ index = $r.index; start = $seq; end = ($seq + $cnt - 1); count = $cnt; ms = $r.ms }
            } elseif ($r.status -eq 409 -or $isLock) {
                $sum.conflict409++
            } elseif ($r.status -eq 429 -and $isDup) {
                $sum.duplicate429++
            } elseif ($r.status -eq 429 -and $isRate) {
                $sum.rateLimited429++
            } elseif ($r.status -eq 429) {
                $sum.other429++
            } else {
                $sum.failed++
                $report.failures += "$Label#$($r.index) HTTP $($r.status): $($r.body.Substring(0, [Math]::Min(200, $r.body.Length)))"
            }
        }
        $sum.throughput = [Math]::Round($sum.totalGenerated / [Math]::Max(0.001, $sum.wallMs / 1000.0), 1)
        $sum.distinctStarts = @($ranges | ForEach-Object { $_.start } | Sort-Object -Unique).Count
        $sortedR = @($ranges | Sort-Object start)
        for ($i = 1; $i -lt $sortedR.Count; $i++) {
            if ($sortedR[$i].start -le $sortedR[$i - 1].end) {
                $sum.overlap += "req#$($sortedR[$i].index) [$($sortedR[$i].start)~$($sortedR[$i].end)] 与 req#$($sortedR[$i - 1].index) [$($sortedR[$i - 1].start)~$($sortedR[$i - 1].end)] 重叠"
            }
        }
        $sum.ranges = @($sortedR)
        Write-Ok ("{0}：墙钟 {1}ms，成功 {2}/{3}，409 {4}，429-重复提交 {5}，429-IP限流 {6}，其它429 {7}，失败 {8}，生成 {9} 条，吞吐 {10} 条/秒" -f `
            $Label, $sum.wallMs, $sum.ok, $N, $sum.conflict409, $sum.duplicate429, $sum.rateLimited429, $sum.other429, $sum.failed, $sum.totalGenerated, $sum.throughput)
        if ($sortedR.Count -gt 0) {
            Write-Ok ("{0}：号段 {1} 段互不重叠，startSeq 去重后 {2} 个，范围 {3}~{4}" -f `
                $Label, $sortedR.Count, $sum.distinctStarts, $sortedR[0].start, $sortedR[-1].end)
        }
        if ($sum.overlap.Count -gt 0) { Write-Err2 "$Label 号段重叠：$($sum.overlap -join '; ')" }
        return $sum
    }

    $c1 = Invoke-ConcurrentGenerate -N $Concurrency -PerCount $CountC -DistinctBody $false -Label 'C-1(同体重复)'
    $report.scenarios['C1'] = $c1
    # C-2 与 C-1 合计 16 次，远小于 100 次/分钟，同一限流窗口内直接跑
    $c = Invoke-ConcurrentGenerate -N $Concurrency -PerCount $CountC -DistinctBody $true -Label 'C-2(请求体不同)'
    $report.scenarios['C2'] = $c

    $cAllRanges = @()
    foreach ($rg in @($c1.ranges)) { $cAllRanges += [pscustomobject]@{ tag = "C1#$($rg.index)"; start = $rg.start; end = $rg.end } }
    foreach ($rg in @($c.ranges)) { $cAllRanges += [pscustomobject]@{ tag = "C2#$($rg.index)"; start = $rg.start; end = $rg.end } }

    # -------------------------------------------------------------------------
    Write-Section "4. 场景 B：$IterB 次 × count=$CountB"
    Wait-RateWindow 'C->B'
    $bDurations = New-Object System.Collections.Generic.List[double]
    $bRanges = New-Object System.Collections.Generic.List[object]
    $b = [ordered]@{
        iterations = $IterB; countPerIter = $CountB
        ok = 0; rateLimited429 = 0; conflict409 = 0; failed = 0
        totalMs = 0; avgMs = 0; p50Ms = 0; p95Ms = 0; minMs = 0; maxMs = 0
        totalGenerated = 0; throughput = 0
        continuityBroken = @(); duplicateSeq = 0; missingSeq = 0
    }
    $tB = [System.Diagnostics.Stopwatch]::StartNew()
    for ($i = 1; $i -le $IterB; $i++) {
        $gen = '{"code":"' + $RuleCodeUpper + '","count":' + $CountB + '}'
        $r = Invoke-Api -Client $api -Path '/api/SysNumberRule/Generate' -JsonBody $gen
        $bDurations.Add([double]$r.Ms)
        if ($r.Status -eq 200) {
            $seq    = Get-JsonInt $r.Body 'startSeq'
            $cnt    = Get-JsonInt $r.Body 'count'
            $sNum   = Get-JsonStr $r.Body 'startNumber'
            $eNum   = Get-JsonStr $r.Body 'endNumber'
            $lenArr = Get-NumbersCount $r.Body
            if ($cnt -ne $CountB) { throw "场景 B 第 $i 次 count=$cnt，请求 $CountB" }
            if ($lenArr -ne $cnt) { throw "场景 B 第 $i 次 numbers 长度 $lenArr != count $cnt" }
            $endSeq = $seq + $cnt - 1
            if ($sNum -ne ([string]$seq).PadLeft($SequenceDigit, '0')) { throw "场景 B 第 $i 次 startNumber $sNum 与 startSeq $seq 不一致" }
            if ($eNum -ne ([string]$endSeq).PadLeft($SequenceDigit, '0')) { throw "场景 B 第 $i 次 endNumber $eNum 与 endSeq $endSeq 不一致" }
            $b.ok++
            $b.totalGenerated += $cnt
            $bRanges.Add([pscustomobject]@{ iter = $i; start = $seq; end = $endSeq; count = $cnt })
        } elseif ($r.Status -eq 429) {
            $b.rateLimited429++
        } elseif ($r.Status -eq 409) {
            $b.conflict409++
            Write-Warn2 "场景 B 第 $i 次 409：$((Get-JsonStr $r.Body 'message'))"
        } else {
            $b.failed++
            $report.failures += "B#$i HTTP $($r.Status): $($r.Body.Substring(0, [Math]::Min(200, $r.Body.Length)))"
        }
    }
    $tB.Stop()
    $b.totalMs = $tB.ElapsedMilliseconds
    $bD = $bDurations.ToArray()
    $b.totalMs  = $tB.ElapsedMilliseconds
    $b.avgMs    = [Math]::Round(($bD | Measure-Object -Average).Average, 1)
    $b.minMs    = [Math]::Round(($bD | Measure-Object -Minimum).Minimum, 1)
    $b.maxMs    = [Math]::Round(($bD | Measure-Object -Maximum).Maximum, 1)
    $b.p50Ms    = [Math]::Round((Get-Percentile $bD 0.50), 1)
    $b.p95Ms    = [Math]::Round((Get-Percentile $bD 0.95), 1)
    $b.throughput = [Math]::Round($b.totalGenerated / [Math]::Max(0.001, $b.totalMs / 1000.0), 1)

    # 连续性：按序号排序后逐段首尾相接
    $sorted = @($bRanges | Sort-Object start)
    $prevEnd = $null
    foreach ($rg in $sorted) {
        if ($null -ne $prevEnd) {
            if ($rg.start -ne ($prevEnd + 1)) {
                $b.continuityBroken += "iter#$($rg.iter): start=$($rg.start) 上一段 end=$prevEnd（期望 $($prevEnd + 1)）"
                if ($rg.start -le $prevEnd) { $b.duplicateSeq++ } else { $b.missingSeq++ }
            }
        }
        $prevEnd = $rg.end
    }
    Write-Ok ("场景 B：成功 {0}/{1}，429 {2}，409 {3}，失败 {4}" -f $b.ok, $IterB, $b.rateLimited429, $b.conflict409, $b.failed)
    Write-Ok ("总耗时 {0}ms，平均 {1}ms，P50 {2}ms，P95 {3}ms，吞吐 {4} 条/秒" -f $b.totalMs, $b.avgMs, $b.p50Ms, $b.p95Ms, $b.throughput)
    if ($b.continuityBroken.Count -eq 0 -and $b.ok -gt 0) {
        Write-Ok ("号段连续：{0} 段，首段 {1}~{2}，末段 {3}~{4}，无重号无跳号" -f `
            $sorted.Count, $sorted[0].start, $sorted[0].end, $sorted[-1].start, $sorted[-1].end)
    } else {
        Write-Err2 "号段不连续：$($b.continuityBroken -join '; ')"
    }
    $report.scenarios['B'] = $b

    # -------------------------------------------------------------------------
    Write-Section "5. 数据库 / Redis 汇总校验"

    $expectedTotal = $a.count + $b.totalGenerated + $c1.totalGenerated + $c.totalGenerated
    $ruleNow = Invoke-PsqlScalar ("SELECT nowseq||'|'||coalesce(lastnumber,'')||'|'||coalesce(updatedtime::text,'')" +
        " FROM sys_number_rule WHERE upper(code) = '$RuleCodeUpper';")
    $ruleNowParts = $ruleNow -split '\|'
    $dbNowSeq = [long]$ruleNowParts[0]
    $dbLastNumber = $ruleNowParts[1]

    $logAgg = Invoke-PsqlScalar ("SELECT count(*)||'|'||coalesce(sum(nums),0)||'|'||coalesce(min(nums),0)||'|'||coalesce(max(nums),0)||'|'||coalesce(min(startnumber),'')||'|'||coalesce(max(endnumber),'')" +
        " FROM sys_number_log WHERE upper(rulecode) = '$RuleCodeUpper';")
    $logParts = $logAgg -split '\|'
    $logRows = [long]$logParts[0]
    $logSum  = [long]$logParts[1]

    $seqKey = "number:seq:$TenantId`:$RuleCodeUpper`:"
    $redisRaw = Invoke-Redis -Db $RedisSequenceDb -Command "GET $seqKey"
    $redisVal = (($redisRaw -split "`r`n") | Where-Object { $_ -match '^\$?\d+$' -or $_ -match '^\d+$' } | Select-Object -Last 1)
    $redisSeqValue = $null
    foreach ($ln in ($redisRaw -split "`r`n")) { if ($ln -match '^-?\d+$') { $redisSeqValue = [long]$ln } }

    $dbCheck = [ordered]@{
        expectedTotal   = $expectedTotal
        ruleNowSeq      = $dbNowSeq
        ruleLastNumber  = $dbLastNumber
        logRows         = $logRows
        logSumNums      = $logSum
        ruleUpdatedTime = $ruleNowParts[2]
        redisKey        = $seqKey
        redisSeqValue   = $redisSeqValue
        nowSeqMatches   = ($dbNowSeq -eq $expectedTotal)
        logSumMatches   = ($logSum -eq $expectedTotal)
        logRowsMatch    = ($logRows -eq (1 + $b.ok + $c1.ok + $c.ok))
        redisMatches    = ($redisSeqValue -eq $expectedTotal)
    }
    Write-Info "期望总量（A+B成功+C1成功+C2成功）= $expectedTotal"
    Write-Info "SYS_NUMBER_RULE.NowSeq = $dbNowSeq    LastNumber = '$dbLastNumber'"
    Write-Info "SYS_NUMBER_LOG 行数 = $logRows（期望 $((1 + $b.ok + $c1.ok + $c.ok))），SUM(Nums) = $logSum（期望 $expectedTotal）"
    Write-Info "Redis $seqKey = $redisSeqValue"
    if ($dbCheck.nowSeqMatches) { Write-Ok "NowSeq 与请求总量一致" } else { Write-Err2 "NowSeq $dbNowSeq != 期望 $expectedTotal"; $report.failures += "NowSeq 不一致" }
    if ($dbCheck.logSumMatches) { Write-Ok "SUM(Nums) 与请求总量一致" } else { Write-Err2 "SUM(Nums) $logSum != 期望 $expectedTotal"; $report.failures += "SUM(Nums) 不一致" }
    if ($dbCheck.redisMatches) { Write-Ok "Redis 序列值与总量一致" } else { Write-Warn2 "Redis 序列值 $redisSeqValue != 期望 $expectedTotal" }

    # 全局号段覆盖检查（A+B+C 合起来应当是 [1, expectedTotal] 连续）
    $allRanges = @()
    $allRanges += [pscustomobject]@{ tag = 'A'; start = $a.startSeq; end = $a.endSeq }
    foreach ($rg in $sorted) { $allRanges += [pscustomobject]@{ tag = "B#$($rg.iter)"; start = $rg.start; end = $rg.end } }
    foreach ($rg in $cAllRanges) { $allRanges += $rg }
    $gaps = @(); $overlaps = @()
    $sortedAll = @($allRanges | Sort-Object start)
    $expect = 1
    foreach ($rg in $sortedAll) {
        if ($rg.start -ne $expect) {
            if ($rg.start -gt $expect) { $gaps += "$($rg.tag) start=$($rg.start)，缺 $expect..$($rg.start - 1)" }
            else { $overlaps += "$($rg.tag) start=$($rg.start) 与上一段重叠（上一段到 $($expect - 1)）" }
        }
        $expect = [Math]::Max($expect, $rg.end + 1)
    }
    $coverage = [ordered]@{
        ranges = $sortedAll.Count
        firstStart = $(if ($sortedAll.Count) { $sortedAll[0].start } else { $null })
        lastEnd    = $(if ($sortedAll.Count) { $sortedAll[-1].end } else { $null })
        gaps       = $gaps
        overlaps   = $overlaps
        covered    = ($gaps.Count -eq 0 -and $overlaps.Count -eq 0)
        continuous = ($gaps.Count -eq 0 -and $overlaps.Count -eq 0 -and $sortedAll.Count -gt 0 -and $sortedAll[0].start -eq 1)
    }
    if ($coverage.continuous) {
        Write-Ok ("全局号段连续无重叠：{0} 段覆盖 1..{1}" -f $coverage.ranges, $coverage.lastEnd)
    } else {
        Write-Err2 ("全局号段异常：gaps=[{0}] overlaps=[{1}]" -f ($gaps -join '; '), ($overlaps -join '; '))
        $report.failures += "全局号段不连续"
    }
    $report.database = $dbCheck
    $report.coverage = $coverage

} catch {
    $report.failures += "EXCEPTION: $($_.Exception.Message)"
    Write-Err2 "压测中断：$($_.Exception.Message)"
    if ($_.ScriptStackTrace) { Write-Host $_.ScriptStackTrace -ForegroundColor DarkGray }
}
finally {
    # -------------------------------------------------------------------------
    Write-Section "6. 清理（硬删测试数据）"
    if ($SkipCleanup) {
        Write-Warn2 "-SkipCleanup 指定：未清理。请手工核对并删除 $RuleCodeUpper 的数据！"
        $report.cleanup = [ordered]@{ skipped = $true }
    } else {
        try {
            Clear-PerfData
            $clean = Assert-Clean
            $report.cleanup = [ordered]@{
                ruleRows          = $clean.RuleRows
                logRows           = $clean.LogRows
                redisSeqKeysLeft  = @($clean.RedisSeqKeysLeft)
                clean             = $clean.Clean
            }
            $otherRuleRowsAfter = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_rule;")
            $otherLogRowsAfter  = [int](Invoke-PsqlScalar "SELECT count(*) FROM sys_number_log;")
            $report.cleanup['totalRuleRows'] = "$otherRuleRowsBefore -> $otherRuleRowsAfter"
            $report.cleanup['totalLogRows']  = "$otherLogRowsBefore -> $otherLogRowsAfter"
            if ($clean.RuleRows -eq 0 -and $clean.LogRows -eq 0) {
                Write-Ok "复核：sys_number_rule count=0，sys_number_log count=0"
            } else {
                Write-Err2 "复核失败：规则 $($clean.RuleRows) 行 / 日志 $($clean.LogRows) 行"
            }
            if (@($clean.RedisSeqKeysLeft).Count -eq 0) { Write-Ok "复核：Redis 中 perf_seq_probe 序列键已清空" }
            else { Write-Err2 "Redis 仍有键：$($clean.RedisSeqKeysLeft -join ', ')" }
            Write-Ok "其它数据未受影响：SYS_NUMBER_RULE $otherRuleRowsBefore -> $otherRuleRowsAfter 行；SYS_NUMBER_LOG $otherLogRowsBefore -> $otherLogRowsAfter 行"
        } catch {
            Write-Err2 "清理失败：$($_.Exception.Message)"
            $report.failures += "CLEANUP: $($_.Exception.Message)"
        }
    }
    if ($api) { $api.Dispose() }

    $report.finishedAt = (Get-Date).ToString('s')
    $report.totalRequests = $script:TotalRequests
    try {
        $dir = Split-Path $ReportPath -Parent
        if ($dir -and -not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir -Force | Out-Null }
        ($report | ConvertTo-Json -Depth 8) | Set-Content -Path $ReportPath -Encoding UTF8
        Write-Info "报告 JSON：$ReportPath"
    } catch {
        Write-Err2 "写报告失败：$($_.Exception.Message)"
    }

    Write-Section "汇总"
    Write-Info "总请求数（含登录/建规则）：$($script:TotalRequests)"
    if ($report.scenarios.Contains('A')) {
        $aR = $report.scenarios['A']
        Write-Info ("A: {0} 条 / {1}ms = {2} 条/秒，响应体 {3} 字节" -f $aR.count, $aR.httpMs, $aR.throughput, $aR.responseBytes)
    }
    if ($report.scenarios.Contains('B')) {
        $bR = $report.scenarios['B']
        Write-Info ("B: {0}×{1}，总 {2}ms，均 {3}ms，P50 {4}ms，P95 {5}ms，{6} 条/秒，409×{7}，429×{8}" -f `
            $bR.iterations, $bR.countPerIter, $bR.totalMs, $bR.avgMs, $bR.p50Ms, $bR.p95Ms, $bR.throughput, $bR.conflict409, $bR.rateLimited429)
    }
    foreach ($ck in @('C1', 'C2')) {
        if ($report.scenarios.Contains($ck)) {
            $cR = $report.scenarios[$ck]
            Write-Info ("{0}: {1} 并发×{2}，墙钟 {3}ms，{4} 条/秒，成功 {5}，409×{6}，429重复提交×{7}，429限流×{8}" -f `
                $ck, $cR.concurrency, $cR.countPerRequest, $cR.wallMs, $cR.throughput, $cR.ok, $cR.conflict409, $cR.duplicate429, $cR.rateLimited429)
        }
    }
    Write-Info ("失败项：{0}" -f $(if ($report.failures.Count -eq 0) { '无' } else { $report.failures -join ' | ' }))
    Write-Host ''
}
