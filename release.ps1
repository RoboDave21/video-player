# Builds, tests and packs the version from Luma.Player.csproj. With -Publish it also becomes the public GitHub release that installed copies update to.
# Needs the GitHub CLI (gh auth login) for -Publish and test media, see docs/DEVELOPMENT.md.
param(
    [string]$SampleVideo = (Join-Path $PSScriptRoot 'test-output\media\sample.mp4'),
    [switch]$Publish
)
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$dotnet = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
$repo = 'https://github.com/RoboDave21/video-player'
[xml]$project = Get-Content -LiteralPath 'Luma.Player\Luma.Player.csproj' -Raw
$version = ($project.Project.PropertyGroup.Version | Where-Object { $_ }) -as [string]
$changes = Get-Content -LiteralPath 'CHANGELOG.md' -Raw -Encoding UTF8
if ($changes -notmatch "(?ms)^## $([regex]::Escape($version))\b[^\n]*\n(.+?)(?=^## |\z)") { throw "CHANGELOG.md has no section for $version." }
$notes = $Matches[1].Trim()

if ($Publish) {
    if (git status --porcelain) { throw 'Commit all changes first.' }
    git fetch --quiet --tags origin
    if ((git rev-parse HEAD) -ne (git rev-parse origin/main)) { throw 'Push to main first; the release must match the public source.' }
    if (git tag --list "v$version") { throw "Version $version is already released. Raise <Version> in Luma.Player.csproj." }
}

$work = Join-Path $PSScriptRoot "test-output\release-$version-$(Get-Date -Format yyyyMMdd-HHmmss)"
$files = Join-Path $work 'Luma'; $packages = Join-Path $work 'packages'
New-Item -ItemType Directory -Path $packages -Force | Out-Null
& $dotnet tool restore | Out-Null
& $dotnet publish Luma.Player\Luma.Player.csproj -c Release -r win-x64 --self-contained true -o $files -v q
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
& "$PSScriptRoot\test.ps1" -SampleVideo $SampleVideo -Exe (Join-Path $files 'Luma.exe')
& "$PSScriptRoot\test-install.ps1"

# The previous release is the base for the small update package.
& $dotnet vpk download github --repoUrl $repo --outputDir $packages
if (-not (Get-ChildItem -LiteralPath $packages -Filter '*-full.nupkg')) { Write-Warning 'No previous installer release found: this one has no small update package.' }
$notesFile = Join-Path $work 'notes.md'
[IO.File]::WriteAllText($notesFile, $notes)
# Not "LumaPlayer": that folder in %LOCALAPPDATA% holds the settings and must survive uninstalling.
& $dotnet vpk pack --packId Luma --runtime win-x64 --packTitle Luma --packAuthors RoboDave21 --packVersion $version --packDir $files --mainExe Luma.exe --icon Luma.Player\Assets\Luma.ico --splashImage Luma.Player\Assets\Luma.splash.png --splashProgressColor "#F0B357" --releaseNotes $notesFile --outputDir $packages
if ($LASTEXITCODE -ne 0) { throw 'Packing failed.' }
Get-ChildItem -LiteralPath $packages | ForEach-Object { '{0,8:0.0} MB  {1}' -f ($_.Length / 1MB), $_.Name }
if (-not $Publish) { Write-Host "Not published. Files: $packages"; return }

$env:VPK_TOKEN = gh auth token
try { & $dotnet vpk upload github --repoUrl $repo --outputDir $packages --publish --releaseName "Luma $version" --tag "v$version" --targetCommitish (git rev-parse HEAD) }
finally { Remove-Item Env:VPK_TOKEN }
if ($LASTEXITCODE -ne 0) { throw 'Upload failed. Look at the releases page before trying again.' }
Write-Host "Published: $repo/releases/tag/v$version"
