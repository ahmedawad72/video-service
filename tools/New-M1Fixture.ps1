. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$directory = Join-Path $serviceRoot 'tests/fixtures/generated'
$output = Join-Path $directory 'landscape-1080p-aac-12s.mp4'
$ffmpeg = Join-Path $serviceRoot 'tools/ffmpeg/ffmpeg-9.1-essentials_build/bin/ffmpeg.exe'
$ffprobe = Join-Path $serviceRoot 'tools/ffmpeg/ffmpeg-9.1-essentials_build/bin/ffprobe.exe'
$arguments = @('-hide_banner','-v','error','-nostdin','-n','-f','lavfi','-i','testsrc2=size=1920x1080:rate=30',
    '-f','lavfi','-i','sine=frequency=440:sample_rate=48000','-t','12','-c:v','libx264','-preset','ultrafast',
    '-crf','28','-pix_fmt','yuv420p','-c:a','aac','-b:a','96k','-movflags','+faststart',$output)
if (!(Test-Path -LiteralPath $output)) {
    & $ffmpeg @arguments
    if ($LASTEXITCODE -ne 0) { throw 'M1 fixture generation failed' }
}
$probe = & $ffprobe -v error -show_format -show_streams -of json $output
if ($LASTEXITCODE -ne 0) { throw 'M1 probe failed' }
$probe | Set-Content (Join-Path $directory 'landscape-1080p-aac-12s.probe.json')
@{fixtureId='landscape-1080p-aac-12s';file='landscape-1080p-aac-12s.mp4';generator='FFmpeg 9.1 gyan.dev essentials';
    generatorArguments=$arguments[0..($arguments.Count-2)];sha256=(Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant();
    provenance='Generated locally from testsrc2 and sine; no third-party media';license='Project-generated synthetic fixture';durationSeconds=12
} | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $directory 'landscape-1080p-aac-12s.manifest.json')
