# Installs or updates CB1 Agent for the current user (no admin rights needed).
#  - Release zip: copies CB1Agent.exe from the folder this script is in.
#  - Source tree: builds the agent with the .NET 8 SDK.
#  - Keeps your config.json if one is already installed.
#  - Registers auto-start at sign-in (HKCU\...\Run) and starts the agent.
# Usage:  powershell -ExecutionPolicy Bypass -File install.ps1 [-Uninstall]
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$app     = Join-Path $env:LOCALAPPDATA 'CB1Agent\app'
$exe     = Join-Path $app 'CB1Agent.exe'
$runKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
$bundled = Join-Path $PSScriptRoot 'CB1Agent.exe'
$project = Join-Path $PSScriptRoot '..\src\CB1Agent\CB1Agent.csproj'
$dotnet  = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe'

Get-Process CB1Agent -ErrorAction SilentlyContinue | Stop-Process -Force
Start-Sleep -Milliseconds 500

if ($Uninstall) {
    Remove-ItemProperty -Path $runKey -Name 'CB1Agent' -ErrorAction SilentlyContinue
    Remove-Item $app -Recurse -Force -ErrorAction SilentlyContinue
    "CB1 Agent uninstalled (your slots and log remain in $env:APPDATA\CB1Agent)."
    return
}

$cfg = Join-Path $app 'config.json'
$backup = $null
if (Test-Path $cfg) { $backup = Get-Content $cfg -Raw }

if (Test-Path $bundled) {
    # Release zip: the agent is already built.
    New-Item -ItemType Directory -Path $app -Force | Out-Null
    Copy-Item $bundled, (Join-Path $PSScriptRoot 'config.json') -Destination $app -Force
} elseif (Test-Path $project) {
    & $dotnet publish $project -c Release -o $app --nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }
} else {
    throw "CB1Agent.exe not found next to this script, and no source tree to build from."
}

if ($backup) {
    Set-Content -Path $cfg -Value $backup -NoNewline -Encoding UTF8
    "Kept the existing config.json."
}

Set-ItemProperty -Path $runKey -Name 'CB1Agent' -Value "`"$exe`""
Start-Process $exe
"CB1 Agent installed to $app and set to start with Windows."
