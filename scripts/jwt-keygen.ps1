<#
.SYNOPSIS
  生成 BaseCore 用的 RS256 密钥对：私钥落到 secrets/（不进仓库），公钥打印出来贴进 jwt.json。

.DESCRIPTION
  本仓库默认算法是 RS256（见 BaseCore.Core/jwt.json 的 JWTSettings.Algorithm）：
  私钥只留在部署机，公钥内联在 jwt.json 的 IssuerSigningKey 里，并通过
  /.well-known/jwks.json 下发给下游服务。换密钥 / 首次部署都用这个脚本。

  注意：换密钥后所有已签发令牌立即失效（含界面 Cookie 会话），需要重新登录；
  要平滑过渡，把旧公钥追加进 jwt.json 的 RsaPublicKeys，等旧令牌过期后再删。

.PARAMETER OutDir
  输出目录，默认仓库根目录下的 secrets/。

.PARAMETER Bits
  RSA 位数，默认 3072（RS256 推荐 ≥2048）。

.PARAMETER Force
  私钥已存在时覆盖（默认拒绝，避免误换密钥导致全员掉线）。

.EXAMPLE
  .\scripts\jwt-keygen.ps1

.EXAMPLE
  .\scripts\jwt-keygen.ps1 -OutDir D:\deploy\secrets -Bits 4096 -Force
#>
[CmdletBinding()]
param(
    [string]$OutDir = '',
    [int]$Bits = 3072,
    [switch]$Force
)

$ErrorActionPreference = 'Stop'

$repo = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutDir)) { $OutDir = Join-Path $repo 'secrets' }
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$priv = Join-Path $OutDir 'jwt-private.pem'
$pub = Join-Path $OutDir 'jwt-public.pem'

if ((Test-Path -LiteralPath $priv) -and -not $Force) {
    throw "私钥已存在：$priv（确实要换密钥请加 -Force；换完所有已签发令牌都会失效）"
}

$tmp = Join-Path $env:TEMP ('bc-jwtgen-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Force -Path $tmp | Out-Null

try {
    $proj = @'
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <OutputType>Exe</OutputType>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
  </PropertyGroup>
</Project>
'@
    $code = @'
using System.Security.Cryptography;

var bits = args.Length > 0 ? int.Parse(args[0]) : 3072;
using var rsa = RSA.Create(bits);
File.WriteAllText(args[1], rsa.ExportPkcs8PrivateKeyPem());
File.WriteAllText(args[2], rsa.ExportSubjectPublicKeyInfoPem());
'@
    [System.IO.File]::WriteAllText((Join-Path $tmp 'jwtgen.csproj'), $proj)
    [System.IO.File]::WriteAllText((Join-Path $tmp 'Program.cs'), $code)

    & dotnet run --project (Join-Path $tmp 'jwtgen.csproj') -- $Bits $priv $pub | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "密钥生成失败（dotnet run 退出码 $LASTEXITCODE）" }
}
finally {
    Remove-Item -LiteralPath $tmp -Recurse -Force -ErrorAction SilentlyContinue
}

$pem = ([System.IO.File]::ReadAllText($pub)).Trim() -replace "`r`n", "`n"
$json = ConvertTo-Json $pem -Compress

Write-Host ''
Write-Host '已生成：'
Write-Host ("  私钥 " + $priv + "（已加入 .gitignore，不进仓库；部署时拷到程序目录 secrets/）")
Write-Host ("  公钥 " + $pub)
Write-Host ''
Write-Host '下一步：把下面这一行替换进 jwt.json 的 IssuerSigningKey（单行、\\n 转义的 JSON 字符串）：'
Write-Host ('"IssuerSigningKey": ' + $json + ',')
Write-Host ''
Write-Host '并把 Kid 换成新值（例如 bc-2027a）；平滑轮换时把旧公钥放进 RsaPublicKeys，等旧令牌过期后再删。'
Write-Host '改完 jwt.json 后重启宿主（jwt.json 不热加载）。'
