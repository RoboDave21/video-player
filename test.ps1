param([Parameter(Mandatory = $true)][string]$SampleVideo)
$ErrorActionPreference = 'Stop'
$sample = (Resolve-Path -LiteralPath $SampleVideo).Path
if ([IO.Path]::GetExtension($sample) -ine '.mp4') { throw 'Use an MP4 with audio, over 30 seconds long, with moving frames near 20 seconds.' }
$exe = Join-Path $PSScriptRoot 'dist\Luma\Luma.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'Run build.ps1 first.' }
$run = Join-Path $PSScriptRoot ('test-output\run-' + [Guid]::NewGuid().ToString('N'))
$fixtures = Join-Path $run 'fixtures'
New-Item -ItemType Directory -Path $fixtures -Force | Out-Null
foreach ($name in @('Episode 1.mp4', 'Episode 2.mp4', 'Episode 10.mp4')) {
    Copy-Item -LiteralPath $sample -Destination (Join-Path $fixtures $name)
}
Set-Content -LiteralPath (Join-Path $fixtures 'ignored.txt') -Value 'Not a video'
New-Item -ItemType Directory -Path (Join-Path $fixtures 'subfolder') | Out-Null
$report = Join-Path $run 'results.txt'
$process = Start-Process -FilePath $exe -ArgumentList @('--smoke-test', ('"' + $fixtures + '"'), ('"' + $report + '"')) -PassThru
if (-not $process.WaitForExit(180000)) {
    $process.CloseMainWindow() | Out-Null
    throw "Smoke test timed out. Inspect $run"
}
if (-not (Test-Path -LiteralPath $report)) { throw "No test report produced. Inspect $run" }
Get-Content -LiteralPath $report
if ($process.ExitCode -ne 0 -or -not (Select-String -LiteralPath $report -SimpleMatch 'ALL CHECKS PASSED' -Quiet)) {
    throw "Smoke test failed. Inspect $report"
}
Write-Host "Report and screenshots: $run"
