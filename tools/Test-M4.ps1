param(
    [ValidateSet('benchmark','recovery','tests','demo','integration','release')]
    [string]$Mode = 'benchmark'
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$solution = Join-Path $serviceRoot 'VideoService.slnx'
$harness = Join-Path $PSScriptRoot 'M4Harness/M4Harness.csproj'
$packages = Join-Path $serviceRoot '.local/nuget/packages'

dotnet restore $solution --locked-mode --source $packages -p:NuGetAudit=false -m:1 -nr:false
if ($LASTEXITCODE -ne 0) { throw 'M4 solution restore failed.' }
dotnet restore $harness --locked-mode --source $packages -p:NuGetAudit=false -m:1 -nr:false
if ($LASTEXITCODE -ne 0) { throw 'M4 harness restore failed.' }
dotnet build $solution --no-restore -c Release -m:1 -nr:false
if ($LASTEXITCODE -ne 0) { throw 'M4 solution build failed.' }
dotnet build $harness --no-restore -c Release -m:1 -nr:false
if ($LASTEXITCODE -ne 0) { throw 'M4 harness build failed.' }

if ($Mode -in @('tests', 'release')) {
    & (Join-Path $PSScriptRoot 'New-M1Fixture.ps1')
    $folder = Join-Path $serviceRoot ('artifacts/evaluation/m4-tests-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss-fff'))
    New-Item -ItemType Directory -Path $folder | Out-Null
    $report = Join-Path $folder 'tests.json'
    dotnet (Join-Path $PSScriptRoot 'M4Harness/bin/Release/net10.0/M4Harness.dll') tests $report
    $code = $LASTEXITCODE
    Write-Output "M4 test evidence: $report"
    if ($code -ne 0) { throw 'M4 tests failed.' }
}
if ($Mode -ne 'tests') {
    $profiles = if ($Mode -eq 'release') { @('integration', 'recovery') } else { @($Mode) }
    foreach ($profile in $profiles) {
        node (Join-Path $PSScriptRoot 'Test-M4.mjs') $profile
        if ($LASTEXITCODE -ne 0) { throw "M4 $profile failed." }
    }
}
