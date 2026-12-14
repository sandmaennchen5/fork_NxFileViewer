using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Emignatik.NxFileViewer.Services.Updates;

namespace NxFileViewer.Avalonia.Updates;

internal static partial class AvaloniaAppUpdater
{
    internal const string BrandedWindowsExecutable = "NXForge.exe";
    internal const string BrandedAppImage = "NXForge.AppImage";
    internal const string BrandedMacBundle = "NXForge.app";
    private const string RenameReceipt = "nxforge-rename.json";
    private const string RenameReady = "nxforge-renamed-ready";

    private sealed record ProgramRename(string Source, string Sha256, int ParentId, long ParentStarted);

    internal static string? BrandedProgramName(string name) => name switch
    {
        "NxFileViewerFork.exe" or "NxFileViewerFork.Avalonia.exe" or "NxFileViewer.exe" => BrandedWindowsExecutable,
        "NxFileViewerFork.AppImage" => BrandedAppImage,
        _ when name.StartsWith("NxFileViewerFork_v", StringComparison.Ordinal) && IsAppImageName(name) => BrandedAppImage,
        "NxFileViewerFork.app" or "NxFileViewer Fork Avalonia.app" or "NxFileViewer Fork.app" or "NxFileViewer.app" => BrandedMacBundle,
        _ => null
    };

    internal static async Task<bool> StartBrandedProgramAsync(string source, string ready, string dataRoot)
    {
        if (!ViewerBrand.IsNxForgeRelease || BrandedProgramName(Path.GetFileName(source)) is not { } targetName)
            return false;

        var install = Path.GetDirectoryName(source)!;
        if (!IsReadyPath(ready, install, dataRoot)) return false;
        var stage = Path.GetDirectoryName(ready)!;
        var updates = Path.GetDirectoryName(stage)!;
        var target = Path.Combine(install, targetName);
        if (File.Exists(target) || Directory.Exists(target)) return false;

        using var updateLock = await WaitForRenameLockAsync(updates);
        if (updateLock == null || !Directory.Exists(stage) || File.Exists(Path.Combine(stage, "update-error.txt")))
            return false;
        if (!(File.Exists(Path.Combine(stage, CompletedBackup)) || File.Exists(Path.Combine(stage, ProgramArchiveReceipt))))
            return false;

        CheckDirectory(install);
        CheckDirectory(stage);
        CheckFile(source);
        var sourceExecutable = ProgramRenameExecutable(source);
        CheckFile(sourceExecutable);
        var sourceHash = Hash(sourceExecutable);
        var jobPath = Path.Combine(stage, "job.json");
        CheckFile(jobPath);
        var job = JsonSerializer.Deserialize<UpdateJob>(File.ReadAllText(jobPath));
        var jobFile = Path.GetRelativePath(Path.GetDirectoryName(source)!, sourceExecutable);
        if (Directory.Exists(source)) jobFile = Path.GetRelativePath(source, sourceExecutable);
        if (job?.Remove != null || job?.Files?.Any(file => file.Name == jobFile && file.Sha256 == sourceHash) != true)
            return false;
        var temporary = Path.Combine(install, ".nxforge-rename-" + Guid.NewGuid().ToString("N"));
        var receipt = Path.Combine(stage, RenameReceipt);
        var confirmation = Path.Combine(stage, RenameReady);
        var bundle = targetName == BrandedMacBundle;
        var installed = false;
        var succeeded = false;
        Process? next = null;
        try
        {
            if (bundle)
            {
                if (!OldVersionCleanup.SafeTree(source)) throw new IOException("The app bundle contains unsupported symbolic links.");
                var packagedFiles = MacBundleFiles(source);
                RunDitto(source, temporary);
                if (!MacBundleFiles(temporary).SequenceEqual(packagedFiles))
                    throw new IOException("The copied app bundle changed.");
                Directory.Move(temporary, target);
            }
            else
            {
                File.Copy(source, temporary);
                if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(source));
                if (Hash(temporary) != sourceHash) throw new IOException("The copied program changed.");
                File.Move(temporary, target);
            }
            installed = true;
            CheckFileIfPresent(receipt);
            CheckFileIfPresent(confirmation);
            File.Delete(confirmation);
            using var parent = Process.GetCurrentProcess();
            PluginVersionStorage.AtomicWrite(receipt, new ProgramRename(Path.GetFileName(source), sourceHash,
                parent.Id, parent.StartTime.ToUniversalTime().Ticks));

            var start = new ProcessStartInfo(ProgramRenameExecutable(target))
            {
                UseShellExecute = false, WorkingDirectory = install
            };
            start.Environment.Remove("APPIMAGE");
            start.Environment.Remove("APPDIR");
            start.Environment[ViewerDataDirectory.UpdateRestartLocationVariable] = dataRoot;
            start.ArgumentList.Add("--nxforge-finish-rename");
            start.ArgumentList.Add(ready);
            next = Process.Start(start) ?? throw new IOException("Could not start the renamed NXForge program.");
            for (var attempt = 0; attempt < 300; attempt++)
            {
                if (File.Exists(confirmation))
                {
                    succeeded = true;
                    return true;
                }
                if (next.HasExited) break;
                await Task.Delay(100);
            }
            throw new IOException("The renamed NXForge program did not confirm startup.");
        }
        finally
        {
            if (!succeeded && installed)
            {
                if (next is { HasExited: false })
                {
                    next.Kill(entireProcessTree: true);
                    await next.WaitForExitAsync();
                }
                File.Delete(receipt);
                File.Delete(confirmation);
                if (bundle && OldVersionCleanup.SafeTree(target)) Directory.Delete(target, recursive: true);
                else if (!bundle) File.Delete(target);
            }
            next?.Dispose();
            if (Directory.Exists(temporary))
            {
                if (OldVersionCleanup.SafeTree(temporary)) Directory.Delete(temporary, recursive: true);
            }
            else File.Delete(temporary);
        }
    }

    internal static async Task FinishBrandedProgramAsync(string current, string ready, string dataRoot, Action<string> report)
    {
        var install = Path.GetDirectoryName(current)!;
        if (!IsReadyPath(ready, install, dataRoot)) return;
        var stage = Path.GetDirectoryName(ready)!;
        var receipt = Path.Combine(stage, RenameReceipt);
        CheckFile(receipt);
        var rename = JsonSerializer.Deserialize<ProgramRename>(File.ReadAllText(receipt));
        if (rename == null || BrandedProgramName(rename.Source) != Path.GetFileName(current)) return;

        var source = Path.Combine(install, rename.Source);
        if (!File.Exists(source) && !Directory.Exists(source))
        {
            File.Delete(receipt);
            return;
        }
        var sourceExecutable = ProgramRenameExecutable(source);
        var currentExecutable = ProgramRenameExecutable(current);
        CheckFile(sourceExecutable);
        CheckFile(currentExecutable);
        if (Hash(sourceExecutable) != rename.Sha256 || Hash(currentExecutable) != rename.Sha256)
            throw new IOException("The old or renamed NXForge installation changed during migration.");

        var confirmation = Path.Combine(stage, RenameReady);
        CheckFileIfPresent(confirmation);
        File.WriteAllText(confirmation, "ready");

        var integrationFailed = false;
        await InstallationIntegrationMigration.ApplyAsync(source, current, message =>
        {
            integrationFailed = true;
            report(message);
        }, upgradeExplorer: false);
        if (integrationFailed) return;

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(45));
        try
        {
            using var parent = Process.GetProcessById(rename.ParentId);
            if (parent.StartTime.ToUniversalTime().Ticks == rename.ParentStarted)
                await parent.WaitForExitAsync(timeout.Token);
        }
        catch (ArgumentException) { }
        catch (InvalidOperationException) { }

        CheckFile(sourceExecutable);
        if (Hash(sourceExecutable) != rename.Sha256) return;
        if (OperatingSystem.IsWindows())
        {
            var manifestPath = Path.Combine(install, ViewerPackageLayout.ManifestName);
            if (File.Exists(manifestPath))
            {
                CheckFile(manifestPath);
                var manifest = ViewerPackageLayout.ReadManifest(File.ReadAllBytes(manifestPath));
                if (manifest.Executable.Equals(rename.Source, StringComparison.OrdinalIgnoreCase))
                    PluginVersionStorage.AtomicWrite(manifestPath, manifest with { Executable = BrandedWindowsExecutable });
            }
        }
        if (Directory.Exists(source))
        {
            if (OldVersionCleanup.SafeTree(source) && MacBundleFiles(source).SequenceEqual(MacBundleFiles(current)))
                Directory.Delete(source, recursive: true);
            else return;
        }
        else File.Delete(source);

        File.Delete(receipt);
        File.Delete(confirmation);
        if (OperatingSystem.IsWindows())
            await InstallationIntegrationMigration.ApplyAsync(current, current, report);
    }

    internal static async Task ResumeBrandedProgramRenameAsync(string current, string dataRoot, Action<string> report)
    {
        if (Path.GetFileName(current) is not (BrandedWindowsExecutable or BrandedAppImage or BrandedMacBundle)) return;
        var install = Path.GetDirectoryName(current)!;
        foreach (var stage in CompletedStages(install, dataRoot))
        {
            if (!File.Exists(Path.Combine(stage, RenameReceipt))) continue;
            await FinishBrandedProgramAsync(current, Path.Combine(stage, "ready"), dataRoot, report);
            return;
        }
    }

    private static string ProgramRenameExecutable(string program)
    {
        if (!program.EndsWith(".app", StringComparison.Ordinal)) return program;
        var rid = "osx-" + System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
        return ReadMacBundleExecutable(program, rid);
    }

    private static void CheckFileIfPresent(string path)
    {
        if (File.Exists(path)) CheckFile(path);
    }

    private static async Task<FileStream?> WaitForRenameLockAsync(string updates)
    {
        for (var attempt = 0; attempt < 60; attempt++)
        {
            try { return OpenUpdateLock(updates); }
            catch (IOException) { await Task.Delay(500); }
        }
        return null;
    }
}

