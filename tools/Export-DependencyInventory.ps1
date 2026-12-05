. (Join-Path $PSScriptRoot 'Use-ServiceEnvironment.ps1')
$records = foreach ($spec in Get-ChildItem -LiteralPath $env:NUGET_PACKAGES -Filter '*.nuspec' -Recurse -File) {
    [xml]$xml = Get-Content -LiteralPath $spec.FullName -Raw
    $metadata = $xml.SelectSingleNode("/*[local-name()='package']/*[local-name()='metadata']")
    $id = $metadata.SelectSingleNode("*[local-name()='id']").InnerText
    $version = $metadata.SelectSingleNode("*[local-name()='version']").InnerText
    $license = $metadata.SelectSingleNode("*[local-name()='license']")
    $licenseUrl = $metadata.SelectSingleNode("*[local-name()='licenseUrl']")
    $package = Get-ChildItem -LiteralPath $spec.DirectoryName -Filter '*.nupkg' -File | Select-Object -First 1
    if (!$package) { throw "Package archive missing: $id $version" }
    [pscustomobject]@{
        id = $id; version = $version
        source = "https://api.nuget.org/v3-flatcontainer/$($id.ToLowerInvariant())/$($version.ToLowerInvariant())/$($id.ToLowerInvariant()).$($version.ToLowerInvariant()).nupkg"
        sha256 = (Get-FileHash -LiteralPath $package.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
        licenseType = if ($license) { $license.GetAttribute('type') } else { 'legacy-url' }
        license = if ($license) { $license.InnerText } elseif ($licenseUrl) { $licenseUrl.InnerText } else { 'REVIEW REQUIRED' }
        localArchive = [IO.Path]::GetRelativePath($serviceRoot, $package.FullName).Replace('\','/')
    }
}
$records | Sort-Object id,version | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $PSScriptRoot 'DEPENDENCIES.json')
Write-Output "Recorded $(@($records).Count) NuGet package archives with source, version, SHA-256 and license metadata."
