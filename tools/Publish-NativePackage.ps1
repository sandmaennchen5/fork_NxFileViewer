# Packages an already published Avalonia application on its target OS.
[CmdletBinding()]
param(
    [ValidateSet('AppImage','Dmg','App')][string]$Format,
    [string]$Tool,
    [string]$RuntimeIdentifier,
    [string]$Version,
    [string]$AppName,
    [string]$AssetName,
    [string]$PublishDirectory,
    [string]$ExecutableName,
    [string]$OutputDirectory,
    [switch]$IncludeDmg, [switch]$AppBundle
)

$ErrorActionPreference = 'Stop'
$utf8 = [Text.UTF8Encoding]::new($false)
$stage = Split-Path -Parent $PublishDirectory
$project = [xml](Get-Content -LiteralPath (Join-Path $PSScriptRoot '../src/NXForge/NXForge.csproj') -Raw)
$displayName = $project.SelectSingleNode('/Project/PropertyGroup/ViewerDisplayName').InnerText
if ($AppName -eq 'NxFileViewerFork.LogViewer') { $displayName += ' LogViewer' }
$iconSource = Join-Path $PSScriptRoot '../src/Resources/NXForge.png'

if ($Format -eq 'AppImage') {
    $asset = Join-Path $stage "$AssetName.AppImage"
    $appDir = (New-Item -ItemType Directory -Path (Join-Path $stage "$AssetName.AppDir")).FullName
    Get-ChildItem -LiteralPath $PublishDirectory -Force |
        Where-Object Name -ne 'nxfv-icon.png' |
        Copy-Item -Destination $appDir -Recurse
    $appRun = Join-Path $appDir 'AppRun'
    $template = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'linux/start.sh.in'))
    [IO.File]::WriteAllText($appRun, $template.Replace('@@EXECUTABLE@@', $ExecutableName).Replace("`r`n", "`n"), $utf8)
    & chmod +x $appRun (Join-Path $appDir $ExecutableName)
    if ($LASTEXITCODE -ne 0) { throw 'Could not set AppImage executable permissions.' }

    $id = if ($AppName -eq 'NxFileViewerFork.LogViewer') { $AppName.ToLowerInvariant() } else { 'NXForge' }
    $windowClass = if ($AppName -eq 'NxFileViewerFork.LogViewer') { $AppName } else { $id }
    $desktop = @"
[Desktop Entry]
Type=Application
Name=$displayName
Exec=$ExecutableName %F
Icon=$id
StartupWMClass=$windowClass
Categories=Utility;
Terminal=false
"@
    [IO.File]::WriteAllText((Join-Path $appDir "$id.desktop"), $desktop.Replace("`r`n", "`n") + "`n", $utf8)
    $summary = if ($AppName -eq 'NxFileViewerFork.LogViewer') {
        'View and search NXForge session logs'
    } else {
        'Inspect and verify Nintendo Switch files'
    }
    $description = if ($AppName -eq 'NxFileViewerFork.LogViewer') {
        'Open diagnostic logs, filter messages and inspect details from NXForge sessions.'
    } else {
        'Inspect package contents, view title metadata and verify the integrity of Nintendo Switch files.'
    }
    $metadataDirectory = (New-Item -ItemType Directory -Path (Join-Path $appDir 'usr/share/metainfo') -Force).FullName
    $metadata = @"
<?xml version="1.0" encoding="UTF-8"?>
<component type="desktop-application">
  <id>io.github.sandmaennchen5.$id</id>
  <name>$([Security.SecurityElement]::Escape($displayName))</name>
  <summary>$summary</summary>
  <metadata_license>CC0-1.0</metadata_license>
  <project_license>GPL-3.0-only</project_license>
  <description><p>$description</p></description>
  <launchable type="desktop-id">$id.desktop</launchable>
  <url type="homepage">https://github.com/sandmaennchen5/fork_NxFileViewer</url>
</component>
"@
    $metadataPath = Join-Path $metadataDirectory "$id.appdata.xml"
    [void][xml]$metadata
    [IO.File]::WriteAllText($metadataPath, $metadata.Replace("`r`n", "`n") + "`n", $utf8)
    $validator = Get-Command appstreamcli -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($validator) {
        $PSNativeCommandUseErrorActionPreference = $false
        & $validator validate --no-net $metadataPath | Out-Host
        if ($LASTEXITCODE -ne 0) {
            Write-Warning "AppStream validation failed for $AppName. Building the AppImage without optional catalog metadata."
            Remove-Item -LiteralPath $metadataPath
        }
    }
    Copy-Item -LiteralPath $iconSource -Destination (Join-Path $appDir "$id.png")
    Copy-Item -LiteralPath (Join-Path $appDir "$id.png") -Destination (Join-Path $appDir '.DirIcon')

    $previousArch = $env:ARCH
    $previousExtractAndRun = $env:APPIMAGE_EXTRACT_AND_RUN
    try {
        $env:ARCH = if ($RuntimeIdentifier -eq 'linux-arm64') { 'aarch64' } else { 'x86_64' }
        $env:APPIMAGE_EXTRACT_AND_RUN = '1'
        $arguments = @('--no-appstream', $appDir, $asset)
        if ($env:NXFV_APPIMAGE_RUNTIME_DIR) {
            $runtime = Join-Path $env:NXFV_APPIMAGE_RUNTIME_DIR "runtime-$($env:ARCH)"
            if (!(Test-Path -LiteralPath $runtime -PathType Leaf)) { throw "AppImage runtime missing: $runtime" }
            $arguments = @('--runtime-file', $runtime) + $arguments
        }
        & $Tool @arguments | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "appimagetool failed ($LASTEXITCODE)." }
    } finally {
        $env:ARCH = $previousArch
        $env:APPIMAGE_EXTRACT_AND_RUN = $previousExtractAndRun
    }
} else {
    $imageRoot = Join-Path $stage "$AssetName-$Format-bundle"
    $bundle = Join-Path $imageRoot "$AppName.app"
    $contents = Join-Path $bundle 'Contents'
    $bin = (New-Item -ItemType Directory -Path (Join-Path $contents 'MacOS') -Force).FullName
    Get-ChildItem -LiteralPath $PublishDirectory -Force | Copy-Item -Destination $bin -Recurse
    & /bin/chmod +x (Join-Path $bin $ExecutableName)
    if ($LASTEXITCODE -ne 0) { throw 'Could not set macOS executable permissions.' }

    $resources = (New-Item -ItemType Directory -Path (Join-Path $contents 'Resources') -Force).FullName
    $iconSet = (New-Item -ItemType Directory -Path (Join-Path $stage "$AssetName-$Format.iconset")).FullName
    foreach ($size in 16, 32, 128, 256, 512) {
        foreach ($scale in 1, 2) {
            $pixels = $size * $scale
            $suffix = if ($scale -eq 2) { '@2x' } else { '' }
            $png = Join-Path $iconSet "icon_${size}x${size}$suffix.png"
            & /usr/bin/sips -z $pixels $pixels $iconSource --out $png | Out-Null
            if ($LASTEXITCODE -ne 0) { throw "Could not render the macOS app icon at $pixels px." }
        }
    }
    $iconFile = Join-Path $resources 'AppIcon.icns'
    & /usr/bin/iconutil -c icns -o $iconFile $iconSet
    if ($LASTEXITCODE -ne 0 -or !(Test-Path -LiteralPath $iconFile -PathType Leaf)) {
        throw 'Could not create the macOS app icon.'
    }

    $bundleVersion = ($Version -split '-', 2)[0]
    $documentTypes = ''
    if ($AppName -notlike '*.LogViewer') {
        $extensions = @('nsp', 'nsz', 'xci', 'xcz', 'nro', 'nup', 'nca')
        $documents = foreach ($ext in $extensions) {
            $label = $ext.ToUpperInvariant()
            Copy-Item -LiteralPath (Join-Path $PSScriptRoot "../src/Resources/FileTypes/$label.icns") -Destination $resources
            @"
        <dict>
            <key>CFBundleTypeName</key><string>NXForge $label file</string>
            <key>CFBundleTypeIconFile</key><string>$label.icns</string>
            <key>CFBundleTypeRole</key><string>Viewer</string>
            <key>LSHandlerRank</key><string>Alternate</string>
            <key>LSItemContentTypes</key><array><string>io.github.nxfileviewer.document.$ext</string></array>
        </dict>
"@
        }
        $declarations = foreach ($ext in $extensions) {
            @"
        <dict>
            <key>UTTypeIdentifier</key><string>io.github.nxfileviewer.document.$ext</string>
            <key>UTTypeDescription</key><string>$($ext.ToUpperInvariant()) file</string>
            <key>UTTypeIconFile</key><string>$($ext.ToUpperInvariant()).icns</string>
            <key>UTTypeConformsTo</key><array><string>public.data</string></array>
            <key>UTTypeTagSpecification</key><dict>
                <key>public.filename-extension</key><array><string>$ext</string></array>
            </dict>
        </dict>
"@
        }
        $documentTypes = @"
    <key>CFBundleDocumentTypes</key>
    <array>
$($documents -join "`n")
    </array>
    <key>UTImportedTypeDeclarations</key>
    <array>
$($declarations -join "`n")
    </array>
"@
    }
    $plist = @"
<?xml version="1.0" encoding="UTF-8"?>
<!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
<plist version="1.0">
<dict>
    <key>CFBundleExecutable</key><string>$ExecutableName</string>
    <key>CFBundleIdentifier</key><string>io.github.nxfileviewer.$($AppName.ToLowerInvariant()).avalonia</string>
    <key>CFBundleName</key><string>$([Security.SecurityElement]::Escape($displayName))</string>
    <key>CFBundleDisplayName</key><string>$([Security.SecurityElement]::Escape($displayName))</string>
    <key>CFBundleIconFile</key><string>AppIcon.icns</string>
    <key>CFBundlePackageType</key><string>APPL</string>
    <key>CFBundleShortVersionString</key><string>$bundleVersion</string>
    <key>CFBundleVersion</key><string>$bundleVersion</string>
$documentTypes
</dict>
</plist>
"@
    [IO.File]::WriteAllText((Join-Path $contents 'Info.plist'), $plist, $utf8)
    if ($Format -eq 'App' -and $AppBundle) {
        $destination = Join-Path $OutputDirectory ([IO.Path]::GetFileName($bundle))
        Move-Item -LiteralPath $bundle -Destination $destination -Force
        return $destination
    }
    if ($Format -eq 'App') {
        $asset = Join-Path $stage "$AssetName.app.zip"
        & /usr/bin/ditto -c -k --keepParent $bundle $asset
        if ($LASTEXITCODE -ne 0) { throw "Archiving the macOS app failed ($LASTEXITCODE)." }
    }
    if ($Format -eq 'Dmg' -or $IncludeDmg) {
        $dmg = Join-Path $stage "$AssetName.dmg"
        & /bin/ln -s /Applications (Join-Path $imageRoot 'Applications')
        if ($LASTEXITCODE -ne 0) { throw 'Could not create the Applications link.' }
        & $Tool create -srcfolder $imageRoot -volname $displayName -format UDZO $dmg | Out-Host
        if ($LASTEXITCODE -ne 0) { throw "hdiutil failed ($LASTEXITCODE)." }
        if ($Format -eq 'Dmg') { $asset = $dmg }
        else { Move-Item -LiteralPath $dmg -Destination $OutputDirectory -Force }
    }
}
if (!(Test-Path -LiteralPath $asset -PathType Leaf)) { throw "Native package missing: $asset" }
$destination = Join-Path $OutputDirectory ([IO.Path]::GetFileName($asset))
Move-Item -LiteralPath $asset -Destination $destination -Force
$destination
