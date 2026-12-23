param(
    [Parameter(Mandatory = $true)][string]$SampleVideo,
    # Optional MKV with chapters, two audio tracks and a subtitle; a "features.mkv" next to the sample is used automatically.
    [string]$FeatureVideo,
    [string]$Exe,
    [string[]]$Only
)
$ErrorActionPreference = 'Stop'
if (-not $Exe) { $Exe = Join-Path $PSScriptRoot 'dist\Luma\Luma.exe' }
$Only = @($Only | ForEach-Object { $_ -split ',' } | Where-Object { $_ })
$sample = (Resolve-Path -LiteralPath $SampleVideo).Path
if ([IO.Path]::GetExtension($sample) -ine '.mp4') { throw 'Use an MP4 with audio, over 30 seconds long, with moving frames near 20 seconds.' }
if (-not (Test-Path -LiteralPath $Exe)) { throw 'Run build.ps1 first.' }
if (-not $FeatureVideo) { $FeatureVideo = Join-Path (Split-Path -Parent $sample) 'features.mkv' }
$run = Join-Path $PSScriptRoot ('test-output\run-' + [Guid]::NewGuid().ToString('N'))

function New-Fixtures([string]$name) {
    $folder = Join-Path $run $name
    New-Item -ItemType Directory -Path (Join-Path $folder 'subfolder') -Force | Out-Null
    foreach ($file in 'Episode 1.mp4', 'Episode 2.mp4', 'Episode 10.mp4') { Copy-Item -LiteralPath $sample -Destination (Join-Path $folder $file) }
    Set-Content -LiteralPath (Join-Path $folder 'ignored.txt') -Value 'Not a video'
    if (Test-Path -LiteralPath $FeatureVideo) {
        New-Item -ItemType Directory -Path (Join-Path $folder 'features') | Out-Null
        Copy-Item -LiteralPath $FeatureVideo -Destination (Join-Path $folder 'features\features.mkv')
    }
    $folder
}
$shared = New-Fixtures 'fixtures'
$own = New-Fixtures 'fixtures-library'   # this group adds and removes files

function Start-Group([string]$group) {
    $fixtures = if ($group -eq 'library') { $own } else { $shared }
    $report = Join-Path $run "$group.txt"
    $process = Start-Process -FilePath $Exe -ArgumentList '--smoke-test', ('"' + $fixtures + '"'), ('"' + $report + '"'), $group -PassThru -RedirectStandardError (Join-Path $run "$group.err.txt")
    $null = $process.Handle   # otherwise the exit code is lost
    [pscustomobject]@{ Group = $group; Process = $process; Report = $report }
}
$failed = @()
function Complete-Group($items) {
    $end = (Get-Date).AddSeconds(150)
    foreach ($item in $items) {
        $left = [int][Math]::Max(1, ($end - (Get-Date)).TotalMilliseconds)
        if (-not $item.Process.WaitForExit($left)) { $item.Process.Kill(); $script:failed += "$($item.Group) (timed out)"; continue }
        if (Test-Path -LiteralPath $item.Report) { Get-Content -LiteralPath $item.Report -Encoding UTF8 }
        if ($item.Process.ExitCode -ne 0 -or -not (Test-Path -LiteralPath $item.Report) -or -not (Select-String -LiteralPath $item.Report -SimpleMatch 'ALL CHECKS PASSED' -Quiet)) {
            Get-Content -LiteralPath (Join-Path $run "$($item.Group).err.txt") -TotalCount 10
            $script:failed += $item.Group
        }
    }
}
# Independent groups at the same time. "window" shows its window on the screen and needs the focus, so it runs alone afterwards.
$parallel = @('playback', 'library', 'repeat', 'features', 'panels', 'keyboard', 'formats', 'playlist') | Where-Object { -not $Only -or $Only -contains $_ }
$single = @('window') | Where-Object { -not $Only -or $Only -contains $_ }
if ($parallel) { Complete-Group @($parallel | ForEach-Object { Start-Group $_ }) }
foreach ($group in $single) { Complete-Group @(Start-Group $group) }
if ($failed) { throw "Failed: $($failed -join ', '). Inspect $run" }
$count = (Get-ChildItem -LiteralPath $run -Filter '*.txt' | Select-String -Pattern '^PASS ').Count
Write-Host "All $count checks passed. Reports and screenshots: $run"
