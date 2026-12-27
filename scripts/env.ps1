# Dot-source for local builds. Does not modify the machine or download files.
$root = Split-Path $PSScriptRoot
$env:DOTNET_CLI_HOME = Join-Path $root '.work/home'
$env:NUGET_PACKAGES = Join-Path $root '.work/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
$env:DOTNET_NOLOGO='1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE='1'
$localSdk = Join-Path $root '.work/dotnet'
if (Test-Path (Join-Path $localSdk 'dotnet.exe')) {
    $env:DOTNET_ROOT = $localSdk
    $env:PATH = "$localSdk;$env:PATH"
}
