# Nexus Studio setup - bootstrap: installs a local .NET SDK if needed, then runs tools/Setup.
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Rest)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8

$repo = $PSScriptRoot
$manifest = Get-Content (Join-Path $repo 'toolchain.json') -Raw | ConvertFrom-Json
$channel = $manifest.dotnet.channel
$quality = $manifest.dotnet.quality
$root = if ($env:NEXUS_TOOLCHAINS) { $env:NEXUS_TOOLCHAINS } else { Join-Path $env:LOCALAPPDATA 'NexusStudio\toolchains' }
$dotnetDir = Join-Path $root "dotnet\$channel"
$dotnet = Join-Path $dotnetDir 'dotnet.exe'

function Test-Sdk {
    if (-not (Test-Path $dotnet)) { return $false }
    $list = & $dotnet --list-sdks 2>$null
    return [bool]($list | Where-Object { $_ -like "$channel.*" })
}

if (-not (Test-Sdk)) {
    Write-Host ".NET SDK $channel not found - installing locally to $dotnetDir" -ForegroundColor Cyan
    $cache = Join-Path (Split-Path $root -Parent) 'cache'
    New-Item -ItemType Directory -Force $cache | Out-Null
    $script = Join-Path $cache 'dotnet-install.ps1'
    try {
        [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
        Invoke-WebRequest 'https://dot.net/v1/dotnet-install.ps1' -OutFile $script -UseBasicParsing
    } catch {
        Write-Host "Cannot download dotnet-install.ps1: $($_.Exception.Message)" -ForegroundColor Red
        Write-Host 'Check the internet connection and run setup again.' -ForegroundColor Yellow
        exit 1
    }
    # dotnet-install unpacks with 'tar'; GNU tar from Git or MSYS on PATH reads 'C:' as a remote host,
    # so the Windows tar (System32) goes first for this call only.
    $savedPath = $env:PATH
    $env:PATH = (Join-Path $env:SystemRoot 'System32') + ';' + $env:PATH
    try { & $script -Channel $channel -Quality $quality -InstallDir $dotnetDir -NoPath }
    finally { $env:PATH = $savedPath }
    if (-not (Test-Sdk)) { Write-Host ".NET SDK $channel was not installed." -ForegroundColor Red; exit 1 }
}

$env:DOTNET_ROOT = $dotnetDir
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:NEXUS_DOTNET_ROOT = $dotnetDir
$env:NEXUS_TOOLCHAINS = $root
$env:NEXUS_REPO = $repo

$proj = Join-Path $repo 'tools\Setup\Setup.csproj'
# native stderr must not turn into a terminating error here
$ErrorActionPreference = 'Continue'
$log = & $dotnet build $proj -c Release --nologo -v q 2>&1
if ($LASTEXITCODE -ne 0) { $log | Out-Host; Write-Host 'Setup tool failed to build.' -ForegroundColor Red; exit 1 }
$exe = Join-Path $repo 'tools\Setup\bin\Release\net11.0\nexus-setup.exe'
& $exe @Rest
exit $LASTEXITCODE
