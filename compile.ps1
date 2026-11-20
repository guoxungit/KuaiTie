# Compile KuaiTie (pure ASCII file to avoid PowerShell encoding issues)
$ErrorActionPreference = "Stop"
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if (-not (Test-Path $csc)) { $csc = Join-Path $env:WINDIR "Microsoft.NET\Framework\v4.0.30319\csc.exe" }

& $csc /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 `
  /win32icon:"$dir\app.ico" `
  /r:System.Windows.Forms.dll `
  /r:System.Drawing.dll `
  /r:System.Web.Extensions.dll `
  /out:"$dir\KuaiTie.exe" "$dir\KuaiTie.cs"
if ($LASTEXITCODE -ne 0) { Write-Host "FAILED ($LASTEXITCODE)"; exit $LASTEXITCODE }
Write-Host "OK -> $dir\KuaiTie.exe"
