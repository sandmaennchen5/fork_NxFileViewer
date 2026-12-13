<# Dependency-free tests for the editable release guide. #>
$ErrorActionPreference = 'Stop'
$helper = Join-Path $PSScriptRoot 'Add-ReleaseAssetGuide.ps1'
$tempBase = [IO.Path]::GetFullPath([IO.Path]::GetTempPath())
$root = Join-Path $tempBase ('nxfv-release-guide-' + [Guid]::NewGuid().ToString('N'))
function Assert([bool]$condition, [string]$message) {
    if (!$condition) { throw $message }
}
try {
    New-Item -ItemType Directory -Path (Join-Path $root '.github'), (Join-Path $root 'src/NxFileViewer') -Force | Out-Null
    $template = Join-Path $root '.github/release-download-guide.md'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../release-download-guide.md') -Destination $template
    $order = Join-Path $root '.github/release-notes.conf'
    $notices = Join-Path $root '.github/release-notices.md'
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot '../release-notes.conf') -Destination $order
    [IO.File]::WriteAllText($notices, '<!-- No release notices in this fixture. -->')
    [IO.File]::WriteAllText((Join-Path $root 'src/NxFileViewer/NxFileViewer.csproj'),
        '<Project><PropertyGroup><ExplorerPackageVersion>1.0.2.0</ExplorerPackageVersion></PropertyGroup></Project>')
    [IO.File]::WriteAllText((Join-Path $root 'nxfileviewer-update.json'),
        '{"SchemaVersion":1,"ApplicationId":"NxFileViewerFork","Version":"4.2.1-beta3"}')
    $notes = Join-Path $root 'notes.md'
    [IO.File]::WriteAllText($notes, "### Fixed`n- Preserve the changelog text.`n")
    $arguments = @{Version='4.2.1-beta3'; NotesPath=$notes; PackageDirectory=$root; RepositoryRoot=$root}

    & $helper @arguments
    $text = [IO.File]::ReadAllText($notes)
    Assert ($text.StartsWith('### Fixed')) 'Changelog content was not preserved.'
    Assert ($text.Contains('NxFileViewerFork_v4.2.1-beta3_')) 'Viewer version was not inserted.'
    Assert ($text.Contains('NxFileViewerFork.Explorer_1.0.2.0_win-{Arch}.zip')) 'Explorer version was not inserted.'
    Assert ($text.Contains('NxFileViewerFork.FirmwareHashes_v4.2.1-beta3.zip')) 'Firmware reference version was not inserted.'
    Assert (!$text.Contains('{{')) 'An unresolved version placeholder remains.'
    Assert (!$text.Contains('nxfileviewer-release-notices')) 'Empty notices were included.'

    & $helper @arguments
    Assert ([IO.File]::ReadAllText($notes) -ceq $text) 'Appending again changed or duplicated the guide.'

    [IO.File]::WriteAllText($order, "downloads`nnotices`nchangelog`n")
    [IO.File]::WriteAllText($notices, '#### Data migration in {{ViewerVersion}}')
    [IO.File]::WriteAllText($template, '#### Downloads for {{ViewerVersion}}')
    & $helper @arguments
    $edited = [IO.File]::ReadAllText($notes)
    Assert ($edited.Contains('#### Downloads for 4.2.1-beta3')) 'The editable template was not loaded.'
    Assert (!$edited.Contains('Which ZIP file')) 'The previous guide was not replaced.'
    Assert ($edited.IndexOf('#### Downloads') -lt $edited.IndexOf('#### Data migration in 4.2.1-beta3') -and
        $edited.IndexOf('#### Data migration in 4.2.1-beta3') -lt $edited.IndexOf('### Fixed')) 'Configured section order was not used.'
    & $helper @arguments
    Assert ([IO.File]::ReadAllText($notes) -ceq $edited) 'Reordered notes were duplicated.'

    $arguments.Version = '4.2.0'
    $failed = $false
    try { & $helper @arguments } catch { $failed = $true }
    Assert $failed 'A mismatched descriptor version was accepted.'
    Assert ([IO.File]::ReadAllText($notes) -ceq $edited) 'A failed render changed the release notes.'
    Write-Host 'Release guide scenarios passed.'
}
finally {
    $resolved = [IO.Path]::GetFullPath($root)
    if ($resolved.StartsWith($tempBase.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase) -and
        [IO.Path]::GetFileName($resolved).StartsWith('nxfv-release-guide-') -and (Test-Path -LiteralPath $resolved)) {
        Remove-Item -LiteralPath $resolved -Recurse -Force
    }
}
