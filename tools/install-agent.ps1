# Installs or updates CB1 Agent for the current user (no admin rights needed).
#  - Publishes to %LOCALAPPDATA%\CB1Agent\app (keeps your config.json if it already exists)
#  - Registers auto-start at sign-in (HKCU\...\Run)
#  - Starts the agent
# Usage:  powershell -ExecutionPolicy Bypass -File install-agent.ps1 [-Uninstall]
param([switch]$Uninstall)
$ErrorActionPreference = 'Stop'
$app     = Join-Path $env:LOCALAPPDATA 'CB1Agent\app'
$exe     = Join-Path $app 'CB1Agent.exe'
$runKey  = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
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

& $dotnet publish $project -c Release -o $app --nologo -v q
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed" }

if ($backup) { Set-Content -Path $cfg -Value $backup -NoNewline -Encoding UTF8; "Kept the existing config.json." }

Set-ItemProperty -Path $runKey -Name 'CB1Agent' -Value "`"$exe`""
Start-Process $exe
"CB1 Agent installed to $app and set to start with Windows."
