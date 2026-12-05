$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
dotnet restore (Join-Path $serviceRoot 'VideoService.slnx') --locked-mode --source (Join-Path $serviceRoot '.local/nuget/packages') -p:NuGetAudit=false -m:1 -nr:false
if ($LASTEXITCODE -ne 0) { throw 'Locked restore failed' }
dotnet build (Join-Path $serviceRoot 'VideoService.slnx') --no-restore -c Release -m:1 -nr:false
if ($LASTEXITCODE -ne 0) { throw 'M3 build failed' }
# Fixtures الأصلية Synthetic تخص الخدمة وحدها؛ لا نقرأ بيانات تطبيقات أخرى.
& (Join-Path $PSScriptRoot 'New-M1Fixture.ps1')
dotnet test (Join-Path $serviceRoot 'tests/VideoService.IntegrationTests') --no-build --no-restore -c Release --logger 'trx;LogFileName=m3.trx' --results-directory (Join-Path $serviceRoot 'artifacts/evaluation/m3') -- RunConfiguration.TestSessionTimeout=300000
if ($LASTEXITCODE -ne 0) { throw 'M3 acceptance failed; inspect retained evidence' }
