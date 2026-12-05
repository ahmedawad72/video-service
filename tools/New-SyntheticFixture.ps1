. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$ffmpeg = Join-Path $serviceRoot 'tools/ffmpeg/ffmpeg-9.1-essentials_build/bin/ffmpeg.exe'
$ffprobe = Join-Path $serviceRoot 'tools/ffmpeg/ffmpeg-9.1-essentials_build/bin/ffprobe.exe'
$fixtureRoot = Join-Path $serviceRoot 'tests/fixtures/generated'
[IO.Directory]::CreateDirectory($fixtureRoot) | Out-Null
$output = Join-Path $fixtureRoot 'landscape-1080p-aac-2s.mp4'
# Fixed synthetic sources only; -n refuses to overwrite an existing fixture.
$generatorArguments = @('-hide_banner','-v','error','-nostdin','-n','-f','lavfi','-i',
    'testsrc2=size=1920x1080:rate=30','-f','lavfi','-i','sine=frequency=440:sample_rate=48000',
    '-t','2','-c:v','libx264','-preset','ultrafast','-crf','28','-pix_fmt','yuv420p',
    '-c:a','aac','-b:a','96k','-movflags','+faststart',$output)
if (!(Test-Path -LiteralPath $output)) {
    & $ffmpeg @generatorArguments
    if ($LASTEXITCODE -ne 0) { throw 'Fixture generation failed; inspect partial file before retry.' }
}
$probeOutput = & $ffprobe -v error -show_format -show_streams -of json $output
if ($LASTEXITCODE -ne 0) { throw 'Probe failed' }
$probeOutput | Set-Content (Join-Path $fixtureRoot 'probe.json')
$probe = $probeOutput -join "`n" | ConvertFrom-Json
$video = $probe.streams | Where-Object codec_type -EQ video | Select-Object -First 1
$audio = $probe.streams | Where-Object codec_type -EQ audio | Select-Object -First 1
if ($video.codec_name -ne 'h264' -or $video.width -ne 1920 -or $video.height -ne 1080 -or $audio.codec_name -ne 'aac') {
    throw 'Unexpected fixture streams'
}
@{
    fixtureId = 'landscape-1080p-aac-2s'; file = 'landscape-1080p-aac-2s.mp4'
    sha256 = (Get-FileHash -LiteralPath $output -Algorithm SHA256).Hash.ToLowerInvariant()
    bytes = (Get-Item -LiteralPath $output).Length
    durationSeconds = [double]::Parse($probe.format.duration, [Globalization.CultureInfo]::InvariantCulture)
    width = $video.width; height = $video.height; videoCodec = $video.codec_name; audioCodec = $audio.codec_name
    generator = 'FFmpeg 9.1 gyan.dev essentials'; generatorArguments = $generatorArguments[0..($generatorArguments.Count - 2)]
    outputArgument = 'tests/fixtures/generated/landscape-1080p-aac-2s.mp4'
    provenance = 'Generated locally from lavfi testsrc2 and sine; no external or consumer media.'
    license = 'Project-generated synthetic fixture; no third-party media input.'
} | ConvertTo-Json -Depth 5 | Set-Content (Join-Path $fixtureRoot 'manifest.json')
Get-Content (Join-Path $fixtureRoot 'manifest.json')

