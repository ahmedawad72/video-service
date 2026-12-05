$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
dotnet build (Join-Path $serviceRoot 'VideoService.slnx') --no-restore -c Release -m:1 -nr:false
if ($LASTEXITCODE -ne 0) { throw 'M2 build failed' }
dotnet test (Join-Path $serviceRoot 'tests/VideoService.IntegrationTests') --no-build --no-restore -c Release --logger 'trx;LogFileName=m2.trx' --results-directory (Join-Path $serviceRoot 'artifacts/evaluation/m2') -- RunConfiguration.TestSessionTimeout=300000
if ($LASTEXITCODE -ne 0) { throw 'M2 tests failed' }
# Browser switching under controlled throttling is a separate acceptance check, not implied by xUnit.
