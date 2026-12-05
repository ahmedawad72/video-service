$ErrorActionPreference = 'Stop'
$serviceRoot = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
# Process-scoped settings only; never persist machine/user environment changes.
$env:DOTNET_CLI_HOME = Join-Path $serviceRoot '.local/dotnet-home'
$env:NUGET_PACKAGES = Join-Path $serviceRoot '.local/nuget/packages'
$env:NUGET_HTTP_CACHE_PATH = Join-Path $serviceRoot '.local/nuget/http-cache'
$env:NUGET_PLUGINS_CACHE_PATH = Join-Path $serviceRoot '.local/nuget/plugins-cache'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = 'true'
$env:MSBuildEnableWorkloadResolver = 'false'
$env:DOTNET_NOLOGO = '1'
$env:DOTNET_ADD_GLOBAL_TOOLS_TO_PATH = 'false'
$env:TEMP = Join-Path $serviceRoot '.local/tmp'
$env:TMP = $env:TEMP
$env:VIDEO_SERVICE_ROOT = $serviceRoot
foreach ($directory in @($env:DOTNET_CLI_HOME, $env:NUGET_PACKAGES, $env:NUGET_HTTP_CACHE_PATH, $env:NUGET_PLUGINS_CACHE_PATH, $env:TEMP)) {
    [IO.Directory]::CreateDirectory($directory) | Out-Null
}
