#requires -Version 7.0
param(
    [ValidateSet('Dry', 'Short', 'Default')][string]$Job = 'Short',
    [string]$Filter = '*'
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path $PSScriptRoot -Parent)
try {
    $out = "artifacts/benchmarks/$Job-$(Get-Date -Format yyyyMMdd-HHmmss-fff)"
    $runArgs = @('--filter', $Filter, '--artifacts', $out, '--join')
    if ($Job -ne 'Default') { $runArgs += @('--job', $Job) }
    dotnet run -c Release --project benchmarks/CloudL.Benchmarks -- @runArgs
    if ($LASTEXITCODE -ne 0) { throw "基准执行失败，退出码 $LASTEXITCODE，详见 $out" }
    $reports = Get-ChildItem "$out/results" -Filter '*.md'
    if (!$reports) { throw '未生成 Markdown 报告' }
    $reports.FullName
} finally {
    Pop-Location
}
