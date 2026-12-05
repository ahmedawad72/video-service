param(
    [switch]$KeepRunning,
    [ValidateSet(2,12)][int]$FixtureSeconds = 12,
    [ValidateSet('Debug','Release')][string]$Configuration = 'Debug'
)
. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$evidence = Join-Path $serviceRoot ('artifacts/evaluation/m1-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
[IO.Directory]::CreateDirectory($evidence) | Out-Null
$reservation = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 5187)
try { $reservation.Start() } finally { $reservation.Stop() }
$start = [Diagnostics.ProcessStartInfo]::new('dotnet')
$start.ArgumentList.Add((Join-Path $serviceRoot "src/VideoService.Api/bin/$Configuration/net10.0/VideoService.Api.dll"))
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.WorkingDirectory = $serviceRoot
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$server = [Diagnostics.Process]::Start($start)
$stdout = $server.StandardOutput.ReadToEndAsync()
$stderr = $server.StandardError.ReadToEndAsync()
$base = 'http://127.0.0.1:5187'
function Read-TextBody($response) {
    if ($response.Content -is [byte[]]) { return [Text.Encoding]::UTF8.GetString($response.Content) }
    return [string]$response.Content
}
function Wait-Healthy {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        if ($server.HasExited) { throw 'API exited' }
        try { $response = Invoke-WebRequest "$base/health/ready" -TimeoutSec 2; if ($response.StatusCode -eq 200) { return } } catch { }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    throw 'API not ready'
}
try {
    Wait-Healthy
    $page = Invoke-WebRequest $base -TimeoutSec 5
    if ($page.StatusCode -ne 200 -or $page.Content -notmatch 'Core Test Client') { throw 'Test Page unavailable' }
    $created = Invoke-RestMethod "$base/api/v1/videos" -Method Post -ContentType application/json -Body '{"title":"M1 synthetic end-to-end"}'
    $created | ConvertTo-Json | Set-Content (Join-Path $evidence 'created.json')
    $before = Invoke-RestMethod ($base + $created.statusUrl)
    if ($before.state -ne 'Created') { throw 'Unexpected initial state' }
    $notReady = Invoke-WebRequest "$base/media/$($created.videoId)/master.m3u8" -SkipHttpErrorCheck
    if ($notReady.StatusCode -ne 409) { throw 'Partial playback was accessible' }
    if ($FixtureSeconds -eq 12) { & (Join-Path $PSScriptRoot 'New-M1Fixture.ps1') }
    $source = Join-Path $serviceRoot "tests/fixtures/generated/landscape-1080p-aac-${FixtureSeconds}s.mp4"
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $upload = Invoke-WebRequest ($base + $created.uploadUrl) -Method Put -ContentType application/octet-stream -InFile $source
    $uploadMs = $watch.ElapsedMilliseconds
    if ($upload.StatusCode -ne 202) { throw 'Upload did not return 202' }
    $upload.Content | Set-Content (Join-Path $evidence 'upload-response.json')
    $afterUpload = Invoke-RestMethod ($base + $created.statusUrl)
    $afterUpload | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $evidence 'immediately-after-upload.json')
    $states = @()
    $deadline = [DateTime]::UtcNow.AddMinutes(3)
    do {
        $status = Invoke-RestMethod ($base + $created.statusUrl)
        $states += [pscustomobject]@{state=$status.state;stage=$status.stage;elapsedMs=$watch.ElapsedMilliseconds}
        if ($status.state -in @('Ready','Failed')) { break }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    $states | ConvertTo-Json | Set-Content (Join-Path $evidence 'states.json')
    $status | ConvertTo-Json -Depth 8 | Set-Content (Join-Path $evidence 'final-status.json')
    if ($status.state -ne 'Ready') { throw "Processing did not reach Ready: $($status.error.code)" }
    $masterResponse = Invoke-WebRequest ($base + $status.playbackUrl)
    $master = Read-TextBody $masterResponse
    $master | Set-Content (Join-Path $evidence 'master.m3u8')
    $variants = @($master -split "`n" | ForEach-Object Trim | Where-Object { $_ -and !$_.StartsWith('#') })
    if ($variants.Count -ne 3) { throw 'Expected three variants' }
    $assets = @()
    foreach ($variant in $variants) {
        $url = "$base/media/$($created.videoId)/$variant"
        $playlist = Invoke-WebRequest $url
        foreach ($segment in ((Read-TextBody $playlist) -split "`n" | ForEach-Object Trim | Where-Object { $_ -and !$_.StartsWith('#') })) {
            $segmentUrl = $url.Substring(0,$url.LastIndexOf('/') + 1) + $segment
            $head = Invoke-WebRequest $segmentUrl -Method Head
            $range = Invoke-WebRequest $segmentUrl -Headers @{Range='bytes=0-187'}
            if ($head.StatusCode -ne 200 -or $range.StatusCode -ne 206 -or $range.RawContentLength -ne 188) { throw 'HEAD/range failed' }
            $assets += [pscustomobject]@{asset="$variant/$segment";headStatus=[int]$head.StatusCode;rangeStatus=[int]$range.StatusCode;contentType=[string]$head.Headers.'Content-Type'}
        }
    }
    $assets | ConvertTo-Json | Set-Content (Join-Path $evidence 'asset-checks.json')
    $duplicate = Invoke-WebRequest ($base + $created.uploadUrl) -Method Put -ContentType application/octet-stream -InFile $source -SkipHttpErrorCheck
    if ($duplicate.StatusCode -ne 409) { throw 'Duplicate Upload accepted' }
    $invalid = Invoke-RestMethod "$base/api/v1/videos" -Method Post -ContentType application/json -Body '{"title":"Synthetic invalid media"}'
    $invalidUpload = Invoke-WebRequest ($base + $invalid.uploadUrl) -Method Put -ContentType application/octet-stream -Body ([Text.Encoding]::UTF8.GetBytes('not a media file'))
    if ($invalidUpload.StatusCode -ne 202) { throw 'Unexpected invalid-input upload response' }
    $invalidDeadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        $invalidStatus = Invoke-RestMethod ($base + $invalid.statusUrl)
        if ($invalidStatus.state -eq 'Failed') { break }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $invalidDeadline)
    $invalidStatus | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $evidence 'invalid-media-status.json')
    if ($invalidStatus.state -ne 'Failed' -or $invalidStatus.error.code -ne 'invalid_media' -or $invalidStatus.error.retryable) { throw 'Invalid media failure policy failed' }
    foreach ($asset in @('source.bin','r720/source.bin','native/../../source.bin','r720/segment_99999.ts')) {
        $blocked = Invoke-WebRequest "$base/media/$($created.videoId)/$asset" -SkipHttpErrorCheck
        if ($blocked.StatusCode -eq 200) { throw 'Unexpected media access' }
    }
    # Restart only the API process owned by this script, then verify published outputs survive.
    $server.Kill($true); $server.WaitForExit()
    $stdout.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'api-before-restart.jsonl')
    $stderr.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'api-before-restart.stderr')
    $server.Dispose()
    $server = [Diagnostics.Process]::Start($start)
    $stdout = $server.StandardOutput.ReadToEndAsync(); $stderr = $server.StandardError.ReadToEndAsync()
    Wait-Healthy
    $restarted = Invoke-RestMethod ($base + $created.statusUrl)
    $playback = Invoke-WebRequest ($base + $status.playbackUrl)
    if ($restarted.state -ne 'Ready' -or (Read-TextBody $playback) -ne $master) { throw 'Restart persistence failed' }
    $summary = @{videoId=$created.videoId;fixtureSeconds=$FixtureSeconds;uploadMs=$uploadMs;stateImmediatelyAfterUpload=$afterUpload.state;finalState=$status.state;variantCount=$variants.Count;segmentChecks=$assets.Count;restartReady=$true;browserUrl="$base/?videoId=$($created.videoId)";evidence=[IO.Path]::GetRelativePath($serviceRoot,$evidence)}
    $summary | ConvertTo-Json | Set-Content (Join-Path $evidence 'summary.json')
    $summary | ConvertTo-Json
    if ($KeepRunning) {
        # Browser verification happens while this bounded session owns the host.
        Write-Output 'Browser verification window: up to 20 minutes. Stop with Ctrl+C after verification.'
        $server.WaitForExit(1200000) | Out-Null
    }
} finally {
    if (!$server.HasExited) { $server.Kill($true) }
    $server.WaitForExit()
    $stdout.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'api-final.jsonl')
    $stderr.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'api-final.stderr')
    $server.Dispose()
}
