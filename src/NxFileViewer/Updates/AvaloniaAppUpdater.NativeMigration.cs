using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text.Json;
using Emignatik.NxFileViewer.Services.Updates;

namespace NxFileViewer.Avalonia.Updates;

internal static partial class AvaloniaAppUpdater
{
    internal const string DefaultAppImageName = "NxFileViewerFork.AppImage";
    internal const string DefaultMacAppName = "NxFileViewerFork.app";

    internal static bool IsPortableUnixExecutable(string? path) =>
        path != null && IsMacExecutable(Path.GetFileName(path));

    internal static AvaloniaRelease? SelectApplicationPackage(JsonElement release, string repository, string rid, bool selfContained,
        bool appImage, bool macBundle, bool migratePortable, bool preferWindowsX64 = false)
    {
        if (preferWindowsX64 && rid == "win-x86" && SelectWindowsX64Package(release, repository, selfContained) is { } x64)
            return x64;
        return SelectVariant(selfContained) ?? (selfContained ? null : SelectVariant(true));

        AvaloniaRelease? SelectVariant(bool withRuntime) =>
            SelectApplicationFormat(release, repository, rid, withRuntime, appImage, macBundle, migratePortable);
    }

    private static AvaloniaRelease? SelectApplicationFormat(JsonElement release, string repository, string rid, bool selfContained,
        bool appImage, bool macBundle, bool migratePortable)
    {
        if (appImage || macBundle)
            return SelectRelease(release, repository, rid, selfContained, appImage, macBundle);
        if (migratePortable)
        {
            var target = rid.StartsWith("linux-", StringComparison.Ordinal) ? DefaultAppImageName :
                rid.StartsWith("osx-", StringComparison.Ordinal) ? DefaultMacAppName : null;
            if (target != null && SelectRelease(release, repository, rid, selfContained,
                    appImage: target == DefaultAppImageName, macBundle: target == DefaultMacAppName) is { } native)
                return native with { NativeMigrationTarget = target };
        }
        return SelectRelease(release, repository, rid, selfContained);
    }

    internal static string CreateNativeMigrationJob(string stage, string currentExecutable, string rid, string target)
    {
        if (!IsPortableUnixExecutable(currentExecutable)) throw new InvalidDataException("Invalid portable update target.");
        var (executable, files) = ReadNativeMigrationPayload(stage, rid, target);
        using var parent = Process.GetCurrentProcess();
        var job = new UpdateJob(parent.Id, parent.StartTime.ToUniversalTime().Ticks, executable,
            Path.GetFileName(currentExecutable), files, Hash(currentExecutable), NativeMigrationTarget: target);
        var worker = Directory.CreateDirectory(Path.Combine(stage, "worker"));
        var workerExecutable = Path.Combine(worker.FullName, job.PreviousExecutable);
        File.Copy(currentExecutable, workerExecutable);
        MakeExecutable(workerExecutable);
        var path = Path.Combine(stage, "job.json");
        File.WriteAllText(path, JsonSerializer.Serialize(job));
        return path;
    }

    private static (string Executable, UpdateFile[] Files) ReadNativeMigrationPayload(string stage, string rid, string target)
    {
        if (target == DefaultMacAppName && rid.StartsWith("osx-", StringComparison.Ordinal))
        {
            var bundle = Path.Combine(stage, "bundle");
            CheckDirectory(bundle);
            var files = MacBundleFiles(bundle);
            return (Path.GetFileName(ReadMacBundleExecutable(bundle, rid)), files);
        }
        if (target == DefaultAppImageName && rid.StartsWith("linux-", StringComparison.Ordinal))
        {
            var directory = Path.Combine(stage, "payload");
            CheckDirectory(directory);
            var image = Path.Combine(directory, target);
            CheckFile(image);
            ValidateAppImage(image, rid);
            return (target, [new UpdateFile(target, Hash(image))]);
        }
        throw new InvalidDataException("Invalid native migration format.");
    }

    internal static void ApplyNativeMigration(string stage, string install, UpdateJob job, string rid, Action<ProcessStartInfo> launch)
    {
        if (job.NativeMigrationTarget is not { } targetName || job.MacBundle != null || job.Remove != null ||
            !IsMacExecutable(job.PreviousExecutable) || job.PreviousSha256 == null)
            throw new InvalidDataException("Invalid native migration job.");
        var (executable, files) = ReadNativeMigrationPayload(stage, rid, targetName);
        if (executable != job.Executable || !files.SequenceEqual(job.Files))
            throw new InvalidDataException("The staged native package changed.");

        CheckDirectory(install);
        var previous = Path.Combine(install, job.PreviousExecutable);
        CheckFile(previous);
        if (Hash(previous) != job.PreviousSha256) throw new InvalidDataException("The portable executable changed.");
        var target = Path.Combine(install, targetName);
        if (File.Exists(target) || Directory.Exists(target))
            throw new IOException("The native package name is already occupied: " + target);

        var release = ReadReleaseStamp(Path.Combine(stage, "backup-release.json")) ?? new ArchivedRelease(null, File.GetLastWriteTimeUtc(previous));
        var archive = VersionArchiveNames.AvailablePath(stage, "NxFileViewerFork", release.Version,
            release.ReleasedAt ?? File.GetLastWriteTimeUtc(previous));
        var receipt = Path.Combine(stage, ProgramArchiveReceipt);
        var temporary = Directory.CreateDirectory(Path.Combine(install, ".nxfv-" + Guid.NewGuid().ToString("N"))).FullName;
        var replacement = Path.Combine(temporary, targetName);
        var mac = targetName == DefaultMacAppName;
        var installed = false;
        try
        {
            using (var zip = ZipFile.Open(archive, ZipArchiveMode.Create))
                zip.CreateEntryFromFile(previous, job.PreviousExecutable);
            using (var zip = ZipFile.OpenRead(archive))
                if (!CheckArchivedFiles(zip, [new UpdateFile(job.PreviousExecutable, job.PreviousSha256)]))
                    throw new InvalidDataException("Could not verify the portable executable backup.");

            if (mac)
            {
                RunDitto(Path.Combine(stage, "bundle"), replacement);
                if (!MacBundleFiles(replacement).SequenceEqual(files)) throw new InvalidDataException("The copied app bundle changed.");
                Directory.Move(replacement, target);
            }
            else
            {
                File.Copy(Path.Combine(stage, "payload", targetName), replacement);
                MakeExecutable(replacement);
                if (Hash(replacement) != files[0].Sha256) throw new InvalidDataException("The copied AppImage changed.");
                File.Move(replacement, target);
            }
            installed = true;
            PluginVersionStorage.AtomicWrite(receipt, new ProgramArchive(Path.GetFileName(archive), release));
            launch(new ProcessStartInfo(mac ? Path.Combine(target, "Contents", "MacOS", executable) : target)
                { UseShellExecute = false, WorkingDirectory = install });
        }
        catch
        {
            if (installed)
            {
                if (mac) Directory.Move(target, replacement);
                else File.Delete(target);
            }
            File.Delete(receipt);
            File.Delete(archive);
            throw;
        }
        finally
        {
            OldVersionCleanup.TryTrimBackups(() => Directory.Delete(temporary, recursive: true));
        }
        OldVersionCleanup.TryTrimBackups(() =>
        {
            CheckFile(previous);
            if (Hash(previous) == job.PreviousSha256) File.Delete(previous);
        });
    }
}
