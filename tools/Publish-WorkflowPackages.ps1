<# Convert a workflow platform matrix entry to the shared Publish.ps1 output selections. #>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$MatrixJson,
    [Parameter(Mandatory)][string]$OutputDirectory,
    [ValidateSet('Viewer','LogViewer')][string[]]$Applications = @('Viewer','LogViewer'),
    [string]$Version,
    [switch]$SkipFirmwareHashes
)
$ErrorActionPreference = 'Stop'
$matrix = $MatrixJson | ConvertFrom-Json
$outputs = @{}
$variants = [Collections.Generic.HashSet[bool]]::new()
function Add-WorkflowOutput([string]$key, [string[]]$selectedVariants, [string]$mode) {
    $outputs[$key] = @{}
    foreach ($variant in $selectedVariants) {
        $withRuntime = $variant -eq 'with-net'
        $name = if ($withRuntime) { 'WithDotNet' } else { 'WithoutDotNet' }
        $outputs[$key][$name] = $mode
        [void]$variants.Add($withRuntime)
    }
}
foreach ($rid in $matrix.runtimes) {
    if ($matrix.zipVariants.Count) { Add-WorkflowOutput $rid $matrix.zipVariants 'Zip' }
}
foreach ($package in $matrix.nativePackages) {
    $format = $package.format.ToLowerInvariant()
    $mode = if ($format -eq 'dmg') { 'Folder' } else { 'Zip' }
    foreach ($rid in $package.runtimes) {
        Add-WorkflowOutput "$rid-$format" $package.variants $mode
    }
}
if (!$outputs.Count) { throw 'No workflow outputs were selected.' }
& (Join-Path $PSScriptRoot 'Publish-Applications.ps1') -Framework Avalonia -Applications $Applications -Version $Version -OutputDirectory $OutputDirectory -RuntimeIdentifiers @($matrix.runtimes) -RuntimeVariants @($variants) -FormatTargets @($outputs.Keys) -TargetOutputs $outputs -WorkflowPackageLayout -SkipFirmwareHashes:$SkipFirmwareHashes -NoCopy
