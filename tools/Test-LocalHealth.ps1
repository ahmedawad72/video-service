param([switch]$MissingDatabase)
. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$evidence = Join-Path $serviceRoot 'artifacts/evaluation/m0-20261124'
[IO.Directory]::CreateDirectory($evidence) | Out-Null
# Fail if the selected service port is occupied; never stop another service.
$reservation = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 5187)
try { $reservation.Start() } finally { $reservation.Stop() }
$start = [Diagnostics.ProcessStartInfo]::new('dotnet')
$start.ArgumentList.Add((Join-Path $serviceRoot 'src/VideoService.Api/bin/Debug/net10.0/VideoService.Api.dll'))
$start.WorkingDirectory = $serviceRoot
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$evidencePrefix = 'api'
if ($MissingDatabase) {
    $testRoot = Join-Path $evidence ('missing-db-' + [Guid]::NewGuid().ToString('N'))
    [IO.Directory]::CreateDirectory($testRoot) | Out-Null
    # Isolated marker fixture: never move/delete the service database to inject failure.
    Set-Content (Join-Path $testRoot 'VideoService.slnx') '<Solution />'
    $start.Environment['VIDEO_SERVICE_ROOT'] = $testRoot
    $evidencePrefix = 'api-missing-db'
}
$server = [Diagnostics.Process]::Start($start)
$stdout = $server.StandardOutput.ReadToEndAsync()
$stderr = $server.StandardError.ReadToEndAsync()
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(25)
    do {
        if ($server.HasExited) { throw 'Test API exited before health checks' }
        try {
            $live = Invoke-WebRequest 'http://127.0.0.1:5187/health/live' -TimeoutSec 2
            break
        } catch { Start-Sleep -Milliseconds 200 }
    } while ([DateTime]::UtcNow -lt $deadline)
    if (!$live -or $live.StatusCode -ne 200) { throw 'Liveness failed' }
    $ready = Invoke-WebRequest 'http://127.0.0.1:5187/health/ready' -SkipHttpErrorCheck -TimeoutSec 5
    $missingRoute = Invoke-WebRequest 'http://127.0.0.1:5187/api/v1/videos' -SkipHttpErrorCheck -TimeoutSec 5
    $expectedReady = if ($MissingDatabase) { 503 } else { 200 }
    if ($ready.StatusCode -ne $expectedReady -or $missingRoute.StatusCode -ne 404) { throw 'Unexpected M0 routes/health' }
    if ($MissingDatabase -and (Test-Path -LiteralPath (Join-Path $testRoot 'data/metadata/video-service.db'))) {
        throw 'Normal API startup created a missing database'
    }
    @{
        liveStatus = [int]$live.StatusCode; liveBody = [string]$live.Content
        readyStatus = [int]$ready.StatusCode; readyBody = [string]$ready.Content
        unimplementedVideosStatus = [int]$missingRoute.StatusCode
        binding = '127.0.0.1:5187'; role = 'API'; checkedAtUtc = [DateTime]::UtcNow.ToString('o')
    } | ConvertTo-Json | Set-Content (Join-Path $evidence "$evidencePrefix-health.json")
} finally {
    if (!$server.HasExited) { $server.Kill($true) }
    $server.WaitForExit()
    $stdout.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence "$evidencePrefix-stdout.jsonl")
    $stderr.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence "$evidencePrefix-stderr.log")
    $server.Dispose()
}
Get-Content (Join-Path $evidence "$evidencePrefix-health.json")
