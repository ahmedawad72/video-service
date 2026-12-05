. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
Push-Location $serviceRoot
try {
    dotnet restore VideoService.slnx --locked-mode --configfile NuGet.Config --disable-parallel -m:1 -nr:false
    if ($LASTEXITCODE -ne 0) { throw 'Locked restore failed' }
    dotnet tool restore --configfile NuGet.Config
    if ($LASTEXITCODE -ne 0) { throw 'Local tool restore failed' }
    & (Join-Path $PSScriptRoot 'Install-FFmpeg.ps1')
    dotnet build VideoService.slnx --no-restore -m:1 -nr:false
    if ($LASTEXITCODE -ne 0) { throw 'Build failed' }
    dotnet (Join-Path $serviceRoot 'src/VideoService.Api/bin/Debug/net10.0/VideoService.Api.dll') --migrate
    if ($LASTEXITCODE -ne 0) { throw 'Database setup failed' }
    & (Join-Path $PSScriptRoot 'New-SyntheticFixture.ps1')
    & (Join-Path $PSScriptRoot 'Export-DependencyInventory.ps1')
} finally { Pop-Location }
