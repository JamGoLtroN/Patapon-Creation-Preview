param([string]$GameDir)
$ErrorActionPreference = 'Stop'
if (!$GameDir) { $GameDir = Read-Host 'Enter full game folder path' }
$GameDir = (Resolve-Path -LiteralPath ($GameDir.Trim('"'))).Path
if (!(Test-Path "$GameDir/BepInEx/core/0Harmony.dll")) { throw 'BepInEx core not found' }
if (!(Get-Command dotnet -ErrorAction SilentlyContinue)) { throw 'Install .NET 8 SDK or .NET 6 SDK first' }
dotnet build "$PSScriptRoot/PataponCreationPreview.csproj" -c Release "-p:GameDir=$GameDir" --nologo
if ($LASTEXITCODE -ne 0) { throw 'Build failed; send the error output' }
Write-Host "DLL: $PSScriptRoot/bin/Release/net6.0/PataponCreationPreview.dll"
