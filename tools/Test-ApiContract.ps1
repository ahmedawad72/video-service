param([ValidateSet('Debug','Release')][string]$Configuration = 'Debug')
. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$evidence = Join-Path $serviceRoot ('artifacts/evaluation/api-contract-' + [DateTime]::UtcNow.ToString('yyyyMMdd-HHmmss'))
[IO.Directory]::CreateDirectory($evidence) | Out-Null

# Fail if another host owns the port; never stop an existing application.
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
$checks = [Collections.Generic.List[object]]::new()

function Convert-ResponseBodyToJson($response) {
    $body = if ($response.Content -is [byte[]]) { [Text.Encoding]::UTF8.GetString($response.Content) } else { [string]$response.Content }
    return $body | ConvertFrom-Json
}
function Assert-ProblemResponse($name, $response, $status, $code) {
    $body = Convert-ResponseBodyToJson $response
    if ($response.StatusCode -ne $status -or $body.status -ne $status -or $body.code -ne $code -or !$body.traceId) {
        throw "$name did not preserve the ProblemDetails contract"
    }
    if ([string]$response.Headers.'Content-Type' -notmatch 'application/problem\+json') { throw "$name has wrong content type" }
    $checks.Add([pscustomobject]@{name=$name;status=[int]$response.StatusCode;code=$body.code})
}
try {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    $ready = $false
    do {
        if ($server.HasExited) { throw 'API exited before readiness' }
        try {
            $health = Invoke-WebRequest "$base/health/ready" -TimeoutSec 2
            if ($health.StatusCode -eq 200) { $ready = $true; break }
        } catch { }
        Start-Sleep -Milliseconds 200
    } while ([DateTime]::UtcNow -lt $deadline)
    if (!$ready) { throw 'API not ready' }

    # Regression for the previously empty Create handler: verify status, headers, body and persistence.
    $createdResponse = Invoke-WebRequest "$base/api/v1/videos" -Method Post -ContentType application/json -Body '{"title":"  Controller contract test  "}'
    $created = Convert-ResponseBodyToJson $createdResponse
    if ($createdResponse.StatusCode -ne 201 -or $created.state -ne 'Created' -or !$created.videoId -or
        [string]$createdResponse.Headers.Location -ne $created.statusUrl -or $created.uploadUrl -ne "$($created.statusUrl)/content") {
        throw 'Create response contract failed'
    }
    $status = Invoke-RestMethod ($base + $created.statusUrl)
    if ($status.title -ne 'Controller contract test' -or $status.state -ne 'Created' -or $null -ne $status.playbackUrl -or
        $null -ne $status.stage -or $null -ne $status.attemptNumber -or $status.renditions.Count -ne 0) {
        throw 'Created status contract failed'
    }
    if (($status.PSObject.Properties.Name -join ',') -match 'SourceStorageKey|PublishedAttemptId') { throw 'Storage metadata leaked' }
    $checks.Add([pscustomobject]@{name='create-and-persisted-status';status=201;videoId=$created.videoId})

    foreach ($case in @(
        @{name='missing-title';body='{}';code='invalid_title'},
        @{name='empty-title';body='{"title":"   "}';code='invalid_title'},
        @{name='null-title';body='{"title":null}';code='invalid_title'},
        @{name='long-title';body=(@{title=('a' * 201)} | ConvertTo-Json -Compress);code='invalid_title'},
        @{name='malformed-json';body='{"title":';code='invalid_request'},
        @{name='unknown-json-member';body='{"title":"Test","extra":true}';code='invalid_request'},
        @{name='wrong-title-type';body='{"title":123}';code='invalid_request'},
        @{name='null-json-body';body='null';code='invalid_request'}
    )) {
        $response = Invoke-WebRequest "$base/api/v1/videos" -Method Post -ContentType application/json -Body $case.body -SkipHttpErrorCheck
        Assert-ProblemResponse $case.name $response 400 $case.code
    }
    $empty = Invoke-WebRequest ($base + $created.uploadUrl) -Method Put -ContentType application/octet-stream -Body ([byte[]]@()) -SkipHttpErrorCheck
    Assert-ProblemResponse 'empty-raw-upload' $empty 400 'empty_upload'
    $earlyMedia = Invoke-WebRequest "$base/media/$($created.videoId)/master.m3u8" -SkipHttpErrorCheck
    Assert-ProblemResponse 'unpublished-media' $earlyMedia 409 'video_not_ready'

    $missingId = [guid]::NewGuid()
    $missingStatus = Invoke-WebRequest "$base/api/v1/videos/$missingId" -SkipHttpErrorCheck
    Assert-ProblemResponse 'missing-video-status' $missingStatus 404 'video_not_found'
    $missingUpload = Invoke-WebRequest "$base/api/v1/videos/$missingId/content" -Method Put -ContentType application/octet-stream -Body ([byte[]]@(1)) -SkipHttpErrorCheck
    Assert-ProblemResponse 'missing-video-upload' $missingUpload 404 'video_not_found'
    $missingMedia = Invoke-WebRequest "$base/media/$missingId/master.m3u8" -SkipHttpErrorCheck
    Assert-ProblemResponse 'missing-video-media' $missingMedia 404 'video_not_found'

    $checks | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $evidence 'checks.json')
    [pscustomobject]@{passed=$checks.Count;evidence=[IO.Path]::GetRelativePath($serviceRoot,$evidence)} | ConvertTo-Json
} finally {
    if (!$server.HasExited) { $server.Kill($true) }
    $server.WaitForExit()
    $stdout.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'api.jsonl')
    $stderr.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'api.stderr')
    $server.Dispose()
}
