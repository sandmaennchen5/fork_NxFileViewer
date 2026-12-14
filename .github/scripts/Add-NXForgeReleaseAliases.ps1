<# Add the alternate download names without changing the packages. #>
param(
    [Parameter(Mandatory)][string]$PackageDirectory,
    [Parameter(Mandatory)][string]$Version,
    [ValidateSet('NxFileViewerFork', 'NXForge')][string]$SourcePrefix = 'NxFileViewerFork'
)
$ErrorActionPreference = 'Stop'
$descriptorPath = Join-Path $PackageDirectory 'nxfileviewer-update.json'
$indexPath = Join-Path $PackageDirectory 'nxfileviewer-packages.json'
$descriptor = Get-Content -LiteralPath $descriptorPath -Raw | ConvertFrom-Json
$index = Get-Content -LiteralPath $indexPath -Raw | ConvertFrom-Json
$versionPattern = [regex]::Escape($Version)
$aliasPrefix = if ($SourcePrefix -ceq 'NXForge') { 'NxFileViewerFork' } else { 'NXForge' }
$pattern = "^$SourcePrefix(?:_v$($versionPattern)_(?:win|linux|osx)-.+\.(?:zip|dmg)|\.(?:Explorer_.+|FirmwareHashes_v$versionPattern)\.zip)$"
$aliases = @{}
foreach ($file in Get-ChildItem -LiteralPath $PackageDirectory -File | Where-Object Name -Match $pattern) {
    $name = $file.Name -creplace "^$SourcePrefix", $aliasPrefix
    $path = Join-Path $PackageDirectory $name
    $existing = @($index.Packages | Where-Object AssetName -CEQ $file.Name)
    if ($existing.Count -ne 1) { throw "Missing or duplicate package index entry for $($file.Name)." }
    if (Test-Path -LiteralPath $path) {
        if ((Get-FileHash -LiteralPath $path -Algorithm SHA256).Hash -ine $existing[0].Sha256) {
            throw "Existing package alias has different contents: $name"
        }
    } else {
        Copy-Item -LiteralPath $file.FullName -Destination $path
    }
    $aliases[$file.Name] = $name
}
function Add-AliasEntries($entries) {
    foreach ($entry in $entries) {
        $entry
        if (!$aliases.ContainsKey($entry.AssetName)) { continue }
        $name = $aliases[$entry.AssetName]
        if ($name -cin $entries.AssetName) { continue }
        $alias = $entry | Select-Object *
        $alias.AssetName = $name
        $alias
    }
}
$index.Packages = @(Add-AliasEntries $index.Packages)
$descriptor.AvaloniaPackages = @(Add-AliasEntries $descriptor.AvaloniaPackages)
$descriptor.ExplorerPackages = @(Add-AliasEntries $descriptor.ExplorerPackages)
[IO.File]::WriteAllText($indexPath, ($index | ConvertTo-Json -Depth 8))
[IO.File]::WriteAllText($descriptorPath, ($descriptor | ConvertTo-Json -Depth 8))
