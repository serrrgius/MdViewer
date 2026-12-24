# Auto-tests for MdViewer: build + /test. Run: .\test.ps1
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

powershell -ExecutionPolicy Bypass -File .\build.ps1
& .\MdViewer.exe /test /quiet
$report = Get-Content "$env:TEMP\MdViewer\test.txt"
$report
$summary = $report | Select-String '^Итого:' | Select-Object -First 1
if ($summary -and $summary.Line -match '0 не прошло') {
    Write-Host 'All tests passed' -ForegroundColor Green
    exit 0
}
throw "Tests failed"
