$ErrorActionPreference = 'Stop'
Set-Location (Join-Path $PSScriptRoot '..')
$manifest = git show HEAD:package.json | ConvertFrom-Json
if ($manifest.name -cne 'com.natuki.natupresence' -or
    $manifest.version -notmatch '^\d+\.\d+\.\d+(-[a-zA-Z0-9.-]+)?$' -or
    $manifest.license -ne 'MIT') { throw 'Invalid package metadata' }

$roots = @('package.json', 'README.md', 'CHANGELOG.md', 'CONTRIBUTING.md', 'LICENSE.md', 'PRIVACY.md',
           'THIRD_PARTY_NOTICES.md', 'Editor', 'Tests', 'docs')
# The editor reads the offline guide and all three sets of Discord images.
# Keep the Pages layout, scripts and screenshots out of Unity projects.
$guide = 'docs/guide/index.md'
$images = foreach ($style in 'simple', 'cute', 'cool') {
    foreach ($key in 'main', 'edit', 'test', 'build', 'upload', 'idle') { "docs/discord-assets~/${style}_$key.png" }
}
$logos = @('docs/assets/brand/natuPresence-logo-black.svg', 'docs/assets/brand/natuPresence-logo-white.svg')
$paths = @($roots | Where-Object { $_ -ne 'docs' }) + @($roots + $logos | ForEach-Object { "$_.meta" }) +
         @('docs/guide.meta', $guide, "$guide.meta", 'docs/assets.meta', 'docs/assets/brand.meta') + $images + $logos
$files = git ls-tree -r --name-only HEAD -- $paths
foreach ($path in $paths) {
    if ($path -notin 'Editor', 'Tests', 'docs' -and $path -cnotin $files) { throw "Missing package file $path" }
}
$changelog = git show HEAD:CHANGELOG.md
if ("## $($manifest.version)" -cnotin $changelog) { throw 'Missing changelog entry for package version' }
if (!(git show HEAD:Editor/Core/Product.cs | Select-String -SimpleMatch "Version = `"$($manifest.version)`";")) {
    throw 'Product.Version does not match package version'
}
$guids = @{}
foreach ($file in $files) {
    # Unity ignores folders ending with "~", so these images have no metadata.
    if ($file -cmatch '^docs/discord-assets~/[a-z]+_[a-z]+\.png$') { continue }
    if ($file.EndsWith('.meta')) {
        $asset = $file.Substring(0, $file.Length - 5)
        if ($asset -cnotin $files -and !($files -clike "$asset/*")) { throw "Orphan $file" }
        $line = git show "HEAD:$file" | Select-String '^guid: ([0-9a-f]{32})$'
        if (!$line -or $guids.ContainsKey($line.Line)) { throw "Missing or duplicate GUID in $file" }
        $guids[$line.Line] = $file
    } else {
        if ($file -cnotin $roots -and $file -cne $guide -and $file -cnotin $logos -and
            $file -cnotmatch '^(Editor|Tests)/[a-zA-Z0-9_./-]+\.(cs|asmdef)$' -and
            $file -cnotmatch '^Editor/UI/([a-zA-Z]+\.uss|Icons/[a-zA-Z]+\.png)$' -and
            $file -cnotmatch '^Editor/Localization/(ja|en)\.json$') {
            throw "Unexpected package file $file"
        }
        if ("$file.meta" -cnotin $files) { throw "Missing metadata for $file" }
        if ($file.EndsWith('.asmdef')) {
            # Everything must stay out of player builds.
            $asmdef = git show "HEAD:$file" | ConvertFrom-Json
            if (($asmdef.includePlatforms -join ',') -cne 'Editor' -or $asmdef.autoReferenced) { throw "Not editor-only: $file" }
        }
    }
}
$keys = foreach ($language in 'ja', 'en') {
    $texts = git show "HEAD:Editor/Localization/$language.json" | ConvertFrom-Json
    ($texts.psobject.Properties.Name | Sort-Object -CaseSensitive) -join "`n"
}
if ($keys[0] -cne $keys[1]) { throw 'ja.json and en.json have different keys' }
$zip = "$($manifest.name)-$($manifest.version).zip"
git archive --format=zip --output=$zip HEAD -- $paths
if ($LASTEXITCODE) { throw 'git archive failed' }
Get-FileHash $zip -Algorithm SHA256
