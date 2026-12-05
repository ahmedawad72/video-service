. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$destination = Join-Path $serviceRoot 'tools/ffmpeg'
$expected = 'b9bbbb3acece000cbeec994f856649354e52c773807841e78908374b24d658fd'
$source = 'https://www.gyan.dev/ffmpeg/builds/ffmpeg-release-essentials.zip'
$archive = Join-Path $destination 'ffmpeg-release-essentials.zip'
$expanded = Join-Path $destination 'ffmpeg-9.1-essentials_build'
[IO.Directory]::CreateDirectory($destination) | Out-Null
if (!(Test-Path -LiteralPath $archive)) { Invoke-WebRequest $source -OutFile $archive }
$actual = (Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash.ToLowerInvariant()
if ($actual -ne $expected) { throw 'Archive differs from pinned FFmpeg 9.1 build. Review provenance; do not auto-upgrade.' }
if (!(Test-Path -LiteralPath $expanded)) { Expand-Archive -LiteralPath $archive -DestinationPath $destination }
if (!(Test-Path -LiteralPath (Join-Path $expanded 'LICENSE'))) { throw 'FFmpeg license missing' }
$pinnedBinaries = @{
    'ffmpeg.exe' = 'ed8f66cb877087a96f5bbb40a2944f0e764f2ad8870d5cb647360d912e62bc07'
    'ffprobe.exe' = 'df0199f606faa88e9ad192732a7c3987acfb647663534c297772e17730611a08'
}
foreach ($binaryName in $pinnedBinaries.Keys) {
    $binaryPath = Join-Path $expanded "bin/$binaryName"
    if ((Get-FileHash -LiteralPath $binaryPath -Algorithm SHA256).Hash.ToLowerInvariant() -ne $pinnedBinaries[$binaryName]) {
        throw "Installed binary differs from pinned build: $binaryName"
    }
}
@{
    source = $source; version = '9.1-essentials_build'; sha256 = $actual
    checksumSource = "$source.sha256"; distributor = 'gyan.dev'
    officialDistributorReference = 'https://ffmpeg.org/download.html'
    license = 'GPL v3; see included LICENSE and ffmpeg -L'
    licenseFile = 'ffmpeg-9.1-essentials_build/LICENSE'
    note = 'Release alias can change. Pinned SHA-256 must match; retained archive supports offline reinstall.'
} | ConvertTo-Json | Set-Content (Join-Path $destination 'provenance.json')

