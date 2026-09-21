$ErrorActionPreference = 'Stop'
$dotnet = Join-Path $PSScriptRoot '.tools\dotnet\dotnet.exe'
if (-not (Test-Path -LiteralPath $dotnet)) { $dotnet = 'dotnet' }
& $dotnet publish "$PSScriptRoot\Luma.Player\Luma.Player.csproj" -c Release -r win-x64 --self-contained true -o "$PSScriptRoot\dist\Luma"
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
