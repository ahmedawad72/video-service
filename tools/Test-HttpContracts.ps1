. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$evidence = Join-Path $serviceRoot 'artifacts/evaluation/refactor-20261125'
[IO.Directory]::CreateDirectory($evidence) | Out-Null
$reservation = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 5187)
try { $reservation.Start() } finally { $reservation.Stop() }

# Exercise actual MVC model binding through HTTP rather than calling controller methods directly.
$start = [Diagnostics.ProcessStartInfo]::new('dotnet')
$start.ArgumentList.Add((Join-Path $serviceRoot 'src/VideoService.Api/bin/Debug/net10.0/VideoService.Api.dll'))
$start.WorkingDirectory = $serviceRoot
$start.UseShellExecute = $false
$start.CreateNoWindow = $true
$start.RedirectStandardOutput = $true
$start.RedirectStandardError = $true
$hostProcess = [Diagnostics.Process]::Start($start)
$stdout = $hostProcess.StandardOutput.ReadToEndAsync()
$stderr = $hostProcess.StandardError.ReadToEndAsync()
$baseUrl = 'http://127.0.0.1:5187'
$results = [Collections.Generic.List[object]]::new()

function Read-ResponseText($response) {
    if ($response.Content -is [byte[]]) { return [Text.Encoding]::UTF8.GetString($response.Content) }
    return [string]$response.Content
}

function Assert-Problem([string]$name, [string]$method, [string]$path, [string]$body, [int]$status, [string]$code) {
    $parameters = @{ Uri = "$baseUrl$path"; Method = $method; SkipHttpErrorCheck = $true; TimeoutSec = 10 }
    if ($method -eq 'Post') { $parameters.ContentType = 'application/json'; $parameters.Body = $body }
    if ($method -eq 'Put') { $parameters.ContentType = 'application/octet-stream'; $parameters.Body = [byte[]]@() }
    $response = Invoke-WebRequest @parameters
    $responseText = Read-ResponseText $response
    $responseText | Set-Content (Join-Path $evidence 'last-contract-response.json')
    $problem = $responseText | ConvertFrom-Json
    if ($response.StatusCode -ne $status -or $problem.code -ne $code -or !$problem.traceId -or
        [string]$response.Headers.'Content-Type' -notlike 'application/problem+json*') {
        throw "Contract failed: $name; status=$($response.StatusCode); code=$($problem.code); traceId=$($problem.traceId); contentType=$($response.Headers.'Content-Type')"
    }
    $results.Add([pscustomobject]@{name=$name;status=[int]$response.StatusCode;code=$problem.code;passed=$true})
}

try {
    $deadline = [DateTime]::UtcNow.AddSeconds(20)
    do {
        if ($hostProcess.HasExited) { throw 'Contract-test host exited' }
        try { $ready = Invoke-WebRequest "$baseUrl/health/ready" -TimeoutSec 2; break } catch { Start-Sleep -Milliseconds 200 }
    } while ([DateTime]::UtcNow -lt $deadline)
    if (!$ready -or $ready.StatusCode -ne 200) { throw 'Contract-test host not ready' }

    Assert-Problem 'Empty title' Post '/api/v1/videos' '{"title":"   "}' 400 'invalid_title'
    Assert-Problem 'Missing title' Post '/api/v1/videos' '{}' 400 'invalid_title'
    Assert-Problem 'Unknown JSON field' Post '/api/v1/videos' '{"title":"Synthetic test","extra":true}' 400 'invalid_request'
    Assert-Problem 'Malformed JSON' Post '/api/v1/videos' '{' 400 'invalid_request'
    Assert-Problem 'Wrong title type' Post '/api/v1/videos' '{"title":123}' 400 'invalid_request'
    Assert-Problem 'Missing request body' Post '/api/v1/videos' '' 400 'invalid_request'

    $created = Invoke-WebRequest "$baseUrl/api/v1/videos" -Method Post -ContentType application/json -Body '{"title":"  Synthetic controller contract test  "}'
    $video = (Read-ResponseText $created) | ConvertFrom-Json
    if ($created.StatusCode -ne 201 -or $video.state -ne 'Created' -or [string]$created.Headers.Location -ne $video.statusUrl) {
        throw 'Create response changed'
    }
    $status = Invoke-RestMethod ($baseUrl + $video.statusUrl)
    if ($status.state -ne 'Created' -or $status.title -ne 'Synthetic controller contract test' -or $status.playbackUrl) {
        throw 'Status response changed'
    }
    $results.Add([pscustomobject]@{name='Create Location and Status contract';status=201;passed=$true})
    Assert-Problem 'Empty raw Upload' Put $video.uploadUrl '' 400 'empty_upload'
    Assert-Problem 'Non-Ready media' Get "/media/$($video.videoId)/master.m3u8" '' 409 'video_not_ready'
    Assert-Problem 'Unknown Video' Get "/api/v1/videos/$([Guid]::NewGuid())" '' 404 'video_not_found'

    $results | ConvertTo-Json | Set-Content (Join-Path $evidence 'http-contracts.json')
    "Passed $($results.Count) HTTP contract checks."
} finally {
    if (!$hostProcess.HasExited) { $hostProcess.Kill($true) }
    $hostProcess.WaitForExit()
    $stdout.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'http-contracts.stdout.jsonl')
    $stderr.GetAwaiter().GetResult() | Set-Content (Join-Path $evidence 'http-contracts.stderr.log')
    $hostProcess.Dispose()
}
