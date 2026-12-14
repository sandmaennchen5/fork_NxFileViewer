using System;
using System.IO;
using System.Text.Json;
using Emignatik.NxFileViewer.Services.Updates;

namespace NxFileViewer.Avalonia.Updates;

internal static partial class AvaloniaAppUpdater
{
    internal const string UpdateReadyFileVariable = "NXFORGE_UPDATE_READY_FILE";
    internal const string LegacyUpdateReadyFileVariable = "NXFV_UPDATE_READY_FILE";

    internal static (string Previous, string Current)? IntegrationMigrationPaths(string ready, string install, string current)
    {
        var stage = Path.GetDirectoryName(ready)!;
        var jobPath = Path.Combine(stage, "job.json");
        if (!File.Exists(jobPath) || File.Exists(Path.Combine(stage, "update-error.txt"))) return null;
        CheckFile(jobPath);
        var job = JsonSerializer.Deserialize<UpdateJob>(File.ReadAllText(jobPath));
        if (job == null || Path.GetFileName(job.PreviousExecutable) != job.PreviousExecutable) return null;
        if (job.NativeMigrationTarget is { } native)
            return (native == DefaultAppImageName || native == DefaultMacAppName || BrandedProgramName(native) is BrandedAppImage or BrandedMacBundle) &&
                SameUpdatePath(current, Path.Combine(install, native)) && IsMacExecutable(job.PreviousExecutable)
                ? (Path.Combine(install, job.PreviousExecutable), current) : null;
        if (job.MacBundle is { } bundle)
            return IsMacBundleName(bundle) && SameUpdatePath(current, Path.Combine(install, bundle))
                ? (current, current) : null;
        if (!(UpdateExecutables.Contains(job.PreviousExecutable) || IsAppImageName(job.PreviousExecutable)) ||
            !(UpdateExecutables.Contains(job.Executable) || IsAppImageName(job.Executable)) ||
            !SameUpdatePath(current, Path.Combine(install, job.Executable))) return null;
        return (Path.Combine(install, job.PreviousExecutable), current);
    }

    internal sealed class ReadySignal : IDisposable
    {
        private readonly string? _compatibilityDirectory;
        private readonly string? _createdUpdatesDirectory;
        public string LaunchPath { get; }

        internal ReadySignal(string stage, string install)
        {
            var legacyUpdates = UpdateDirectory(install, null);
            if (SameUpdatePath(Path.GetDirectoryName(stage)!, legacyUpdates))
            {
                LaunchPath = Path.Combine(stage, "ready");
                return;
            }

            // Older versions only acknowledge readiness below the program's Updates directory.
            if (!Directory.Exists(legacyUpdates))
            {
                Directory.CreateDirectory(legacyUpdates);
                _createdUpdatesDirectory = legacyUpdates;
            }
            CheckDirectory(legacyUpdates);
            _compatibilityDirectory = NewStagePath(legacyUpdates);
            Directory.CreateDirectory(_compatibilityDirectory);
            LaunchPath = Path.Combine(_compatibilityDirectory, "ready");
        }

        public void Dispose()
        {
            if (_compatibilityDirectory == null) return;
            OldVersionCleanup.TryTrimBackups(() =>
            {
                CheckDirectory(_compatibilityDirectory);
                File.Delete(LaunchPath);
                Directory.Delete(_compatibilityDirectory);
                if (_createdUpdatesDirectory != null && Directory.GetFileSystemEntries(_createdUpdatesDirectory).Length == 0)
                    Directory.Delete(_createdUpdatesDirectory);
            });
        }
    }
}
