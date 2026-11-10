<#
.SYNOPSIS
  把迁出仓库新打包的 Furion / SqlSugar .nupkg 同步进本仓库的 nuget-framework/，并升版本号。

.DESCRIPTION
  Furion / SqlSugar 的源码在独立仓库 F:\136147\Furion.SqlSugar，版本固定为 10.1.1.x。
  本仓库为了「CI 不依赖本机路径」把 8 个 .nupkg 直接放在 nuget-framework/（见 nuget.config）。
  升级步骤（本脚本覆盖 1–3 步）：
    1) 迁出仓库改源码 → 递增版本 → dotnet pack（产物在迁出仓库 nupkgs/）；
    2) 本脚本：校验版本 → 替换 nuget-framework/ 里的包 → 改 Directory.Packages.props；
    3) 清掉本机旧版本包缓存 → dotnet restore（-NoRestore 可跳过）；
    4) 提交时记得一起提交 nuget-framework/ 与 Directory.Packages.props。

.PARAMETER SourceDir
  迁出仓库的包目录，默认 F:\136147\Furion.SqlSugar\nupkgs。

.PARAMETER Version
  目标版本（四段），默认 10.1.1.1。

.PARAMETER NoRestore
  跳过最后的 dotnet restore。

.EXAMPLE
  .\scripts\update-framework-packages.ps1 -Version 10.1.1.2
#>
[CmdletBinding()]
param(
    [string]$SourceDir = 'F:\136147\Furion.SqlSugar\nupkgs',
    [string]$Version = '10.1.1.1',
    [switch]$NoRestore
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
$target = Join-Path $repo 'nuget-framework'
$props = Join-Path $repo 'Directory.Packages.props'

if (-not (Test-Path -LiteralPath $SourceDir)) { throw "找不到迁出仓库的包目录：$SourceDir" }
if (-not (Test-Path -LiteralPath $props)) { throw "找不到 $props" }

# 1) 校验：迁出仓库里必须刚好有一套目标版本的包，且包 ID 与本仓库现有副本一致
$sourcePackages = @(Get-ChildItem -LiteralPath $SourceDir -Filter '*.nupkg' -File)
if ($sourcePackages.Count -eq 0) { throw "$SourceDir 下没有 .nupkg" }

$wrongVersion = @($sourcePackages | Where-Object { $_.Name -notlike "*.$Version.nupkg" })
if ($wrongVersion.Count -gt 0) {
    throw ("以下包的版本不是 $Version，请先在迁出仓库 dotnet pack：" + (($wrongVersion | ForEach-Object { $_.Name }) -join ', '))
}

New-Item -ItemType Directory -Force -Path $target | Out-Null
$currentIds = @(Get-ChildItem -LiteralPath $target -Filter '*.nupkg' -File | ForEach-Object {
    $_.Name -replace '\.\d+\.\d+\.\d+\.\d+\.nupkg$', ''
})
$sourceIds = @($sourcePackages | ForEach-Object { $_.Name -replace '\.\d+\.\d+\.\d+\.\d+\.nupkg$', '' })

$missing = @($currentIds | Where-Object { $sourceIds -notcontains $_ })
$extra = @($sourceIds | Where-Object { $currentIds -notcontains $_ })
if ($missing.Count -gt 0) { throw ("迁出仓库缺少本仓库已有的包：" + ($missing -join ', ')) }
if ($extra.Count -gt 0) { throw ("迁出仓库多出了本仓库没有的包：" + ($extra -join ', ') + "（先确认 nuget.config 的 packageSourceMapping 是否要加）") }

# 2) 替换包
Get-ChildItem -LiteralPath $target -Filter '*.nupkg' -File | Remove-Item -Force
$sourcePackages | Copy-Item -Destination $target -Force

# 3) 升 Directory.Packages.props 里 Furion*/SqlSugar 的版本（只动这两个前缀，避免误改第三方包）
$lines = [System.IO.File]::ReadAllLines($props)
$changed = 0
for ($i = 0; $i -lt $lines.Count; $i++) {
    if ($lines[$i] -match '<PackageVersion\s+Include="([^"]+)"\s+Version="([^"]+)"') {
        $id = $Matches[1]
        $old = $Matches[2]

        # 只改「由本地源供货」的那几个包（$sourceIds 精确匹配）。
        # 不能用前缀通配：SqlSugar 的运行时依赖 SqlSugarCore / SqlSugarCore.Dm / SqlSugarCore.Kdbndp
        # 来自 nuget.org，版本号是 5.x/8.x/9.x，被误改会直接 restore 失败（NU1101/NU1102）。
        if ($sourceIds -notcontains $id) { continue }

        if ($old -ne $Version) {
            $lines[$i] = [regex]::Replace($lines[$i], 'Version="[^"]+"', ('Version="' + $Version + '"'))
            $changed++
            Write-Host ("  {0}: {1} -> {2}" -f $id, $old, $Version)
        }
    }
}
if ($changed -eq 0) {
    Write-Host ("Directory.Packages.props 已经是 " + $Version + "（或没有匹配到 Furion/SqlSugar 行）")
} else {
    [System.IO.File]::WriteAllLines($props, $lines, (New-Object System.Text.UTF8Encoding($false)))
}

# 4) 清旧版本缓存并还原
$globalPackages = Join-Path $env:USERPROFILE '.nuget\packages'
foreach ($id in $sourceIds) {
    $dir = Join-Path $globalPackages $id.ToLowerInvariant()
    if (Test-Path -LiteralPath $dir) {
        foreach ($versionDir in Get-ChildItem -LiteralPath $dir -Directory) {
            if ($versionDir.Name -ne $Version -and $versionDir.Name -match '^10\.1\.1\.\d+$') {
                Remove-Item -LiteralPath $versionDir.FullName -Recurse -Force -ErrorAction SilentlyContinue
                Write-Host ("  清理缓存 {0} {1}" -f $id, $versionDir.Name)
            }
        }
    }
}

if (-not $NoRestore) {
    & dotnet restore (Join-Path $repo 'BaseCore.slnx')
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore 失败（退出码 $LASTEXITCODE）" }
}

Write-Host ''
Write-Host ("完成：nuget-framework 已更新到 " + $Version + "，共 " + $sourcePackages.Count + " 个包。")
Write-Host '别忘了：① 一起提交 nuget-framework/ 与 Directory.Packages.props；② 更新 jwt.json / README 中的版本说明。'
