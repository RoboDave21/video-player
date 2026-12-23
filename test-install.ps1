# Installs a test copy into test-output, updates it from a local folder and removes it again. It has its own name and touches neither the real Luma nor its settings.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$dotnet = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
$run = Join-Path $PSScriptRoot ('test-output\install-' + [Guid]::NewGuid().ToString('N'))
$feed = Join-Path $run 'feed'; $target = Join-Path $run 'installed'; $report = Join-Path $run 'report.txt'
New-Item -ItemType Directory -Path $feed -Force | Out-Null
& $dotnet tool restore | Out-Null
$started = [Diagnostics.Stopwatch]::StartNew()
function New-Version([string]$version) {
    $files = Join-Path $run "files-$version"
    & $dotnet publish Luma.Player\Luma.Player.csproj -c Release -r win-x64 --self-contained true -o $files "-p:Version=$version" "-p:UpdateSource=$feed" "-p:IntermediateOutputPath=$run/obj/" "-p:OutputPath=$run/bin/" -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
    & $dotnet vpk pack --packId LumaUpdateTest --runtime win-x64 --packTitle 'Luma update test' --packAuthors Test --packVersion $version --packDir $files --mainExe Luma.exe --icon Luma.Player\Assets\Luma.ico --splashImage Luma.Player\Assets\Luma.splash.png --splashProgressColor '#F0B357' --shortcuts '""' --outputDir $feed | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'Packing failed.' }
}
New-Version '1.0.1'
$setup = Start-Process (Join-Path $feed 'LumaUpdateTest-win-Setup.exe') -ArgumentList '--silent', '--installto', "`"$target`"" -PassThru
if (-not $setup.WaitForExit(60000)) { $setup.Kill(); throw 'The installer did not finish.' }
$exe = Join-Path $target 'current\Luma.exe'
if (-not (Test-Path -LiteralPath $exe)) { throw 'The installer did not install Luma.' }
New-Version '1.0.2'
$delta = Get-Item (Join-Path $feed 'LumaUpdateTest-1.0.2-delta.nupkg')
Start-Process $exe -ArgumentList '--update-test', "`"$report`"" -WorkingDirectory $run
$end = (Get-Date).AddSeconds(60)
while ((Get-Date) -lt $end -and -not ((Test-Path $report) -and (Select-String -LiteralPath $report -SimpleMatch 'END' -Quiet))) { Start-Sleep -Milliseconds 300 }
$lines = if (Test-Path $report) { Get-Content -LiteralPath $report } else { @() }
$lines
if ($lines.Count -ne 4 -or $lines[0] -notlike '1.0.1 installed=True Available 1.0.2 *' -or $lines[2] -notlike '1.0.2 installed=True Latest*') { throw "The update failed. Inspect $run" }
Start-Sleep 1
$remove = Start-Process (Join-Path $target 'Update.exe') -ArgumentList '--silent', 'uninstall' -PassThru
$null = $remove.WaitForExit(30000)
for ($i = 0; $i -lt 40 -and (Test-Path -LiteralPath $exe); $i++) { Start-Sleep -Milliseconds 250 }
if (Test-Path -LiteralPath $exe) { throw 'Uninstalling left Luma behind.' }
Write-Host ("Installed, updated with {0:0.0} MB and removed in {1:0} s: PASSED" -f ($delta.Length / 1MB), $started.Elapsed.TotalSeconds)
Get-ChildItem -LiteralPath $feed | ForEach-Object { '{0,8:0.0} MB  {1}' -f ($_.Length / 1MB), $_.Name }
Remove-Item -LiteralPath $run -Recurse -Force -ErrorAction SilentlyContinue
