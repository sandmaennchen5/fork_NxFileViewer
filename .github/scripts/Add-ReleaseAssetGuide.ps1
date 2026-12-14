<# Assemble the changelog, optional notices, and download guide. #>
param(
    [Parameter(Mandatory = $true)][string]$Version,
    [Parameter(Mandatory = $true)][string]$NotesPath,
    [Parameter(Mandatory = $true)][string]$PackageDirectory,
    [string]$RepositoryRoot = (Join-Path $PSScriptRoot '../..')
)
$ErrorActionPreference = 'Stop'
if ($Version -cnotmatch '^(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)\.(?:0|[1-9][0-9]*)(?:-beta[0-9]*)?$') {
    throw 'Expected a validated release version.'
}
$RepositoryRoot = [IO.Path]::GetFullPath($RepositoryRoot)
$PackageDirectory = [IO.Path]::GetFullPath($PackageDirectory)
$descriptorPath = Join-Path $PackageDirectory 'nxfileviewer-update.json'
$descriptor = [IO.File]::ReadAllText($descriptorPath) | ConvertFrom-Json
if ($descriptor.SchemaVersion -ne 1 -or $descriptor.ApplicationId -cne 'NxFileViewerFork' -or $descriptor.Version -cne $Version) {
    throw 'Release descriptor does not match this application/version.'
}
$template = [IO.File]::ReadAllText((Join-Path $RepositoryRoot '.github/release-download-guide.md')).Trim()
if (!$template) { throw 'The release download guide is empty.' }
$noticePath = Join-Path $RepositoryRoot '.github/release-notices.md'
$notices = if (Test-Path -LiteralPath $noticePath -PathType Leaf) { [IO.File]::ReadAllText($noticePath).Trim() } else { '' }
if (!($notices -replace '(?s)<!--.*?-->', '').Trim()) { $notices = '' }
$order = @([IO.File]::ReadAllLines((Join-Path $RepositoryRoot '.github/release-notes.conf')) |
    ForEach-Object { ($_ -replace '#.*$', '').Trim() } | Where-Object { $_ })
if ($order.Count -ne 3 -or 'changelog' -cnotin $order -or 'notices' -cnotin $order -or 'downloads' -cnotin $order) {
    throw 'release-notes.conf must list changelog, notices and downloads exactly once.'
}
if ($template.Contains('{{ExplorerVersion}}') -or $notices.Contains('{{ExplorerVersion}}')) {
    [xml]$project = [IO.File]::ReadAllText((Join-Path $RepositoryRoot 'src/NXForge/NXForge.csproj'))
    $explorerVersion = $project.SelectSingleNode('/Project/PropertyGroup/ExplorerPackageVersion').InnerText
    if ($explorerVersion -cnotmatch '^\d+\.\d+\.\d+\.\d+$') { throw 'Invalid Explorer package version.' }
    $template = $template.Replace('{{ExplorerVersion}}', $explorerVersion)
    $notices = $notices.Replace('{{ExplorerVersion}}', $explorerVersion)
}
$hasBrandedPackages = Get-ChildItem -LiteralPath $PackageDirectory -File -Filter "NXForge_v$Version*"
$viewerPrefix = if (!$hasBrandedPackages -and (Get-ChildItem -LiteralPath $PackageDirectory -File -Filter "NxFileViewerFork_v$Version*.zip" | Where-Object Name -Match '_(win|linux|osx)-')) { 'NxFileViewerFork' } else { 'NXForge' }
$template = $template.Replace('{{ViewerPrefix}}', $viewerPrefix).Replace('{{ViewerVersion}}', $Version)
$notices = $notices.Replace('{{ViewerVersion}}', $Version)
$notes = [IO.File]::ReadAllText($NotesPath)
$markers = @{ notices='nxfileviewer-release-notices'; downloads='nxfileviewer-release-asset-guide' }
foreach ($marker in $markers.Values) {
    $notes = $notes -creplace "(?s)<!-- $marker -->.*?<!-- /$marker -->", ''
}
# The previous generator always appended an unclosed download-guide block.
$legacyIndex = $notes.IndexOf('<!-- nxfileviewer-release-asset-guide -->', [StringComparison]::Ordinal)
if ($legacyIndex -ge 0) { $notes = $notes.Substring(0, $legacyIndex) }
$sections = @{ changelog=$notes.Trim(); notices=$notices; downloads=$template }
$newLine = [string][char]10
$blocks = foreach ($section in $order) {
    if (!$sections[$section]) { continue }
    if ($section -eq 'changelog') { $sections[$section] }
    else {
        $marker = $markers[$section]
        "<!-- $marker -->`n$($sections[$section])`n<!-- /$marker -->"
    }
}
$body = ($blocks -join ($newLine + $newLine)) + $newLine
[IO.File]::WriteAllText($NotesPath, $body, [Text.UTF8Encoding]::new($false))
Write-Host "Assembled release notes for $Version."
