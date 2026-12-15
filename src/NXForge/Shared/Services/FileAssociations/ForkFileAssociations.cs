using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Linq;
using Microsoft.Win32;

namespace Emignatik.NxFileViewer.Services.FileAssociations;

public sealed record AssociationEntry(string Key, string Name, string Value);
public static class ForkFileAssociations
{
    public const string ProgId = "NxFileViewerFork.File";
    public const string ApplicationName = "NXForge";
    private const string LegacyApplicationName = "NxFileViewer Fork";
    private const string Capabilities = @"Software\NxFileViewerFork\Capabilities";
    private static readonly string[] LegacyApplicationExecutables =
        ["NxFileViewerFork.exe", "NxFileViewer.exe", "NxFileViewerFork.Avalonia.exe", "NxFileViewer.Avalonia.exe"];
    public static IReadOnlyList<string> Extensions { get; } = Array.AsReadOnly(new[] { ".nsp", ".nsz", ".xci", ".xcz", ".nro", ".nup", ".nca" });
    internal static string TypeProgId(string extension) => ProgId + extension.ToUpperInvariant();
    private static string TypeIconPath(string executable, string extension) =>
        Path.Combine(Path.GetDirectoryName(executable)!, "NXForge-FileIcons", extension[1..].ToUpperInvariant() + ".ico");

    // Keep this calculation aligned with WindowsFileTypeIcons.targets.
    internal static int NativeIconId(string extension) =>
        40000 + ((extension[1] - 'a') * 26 + extension[2] - 'a') * 26 + extension[3] - 'a';

    public static IReadOnlyList<AssociationEntry> Entries(string executable, bool embeddedIcons = true)
    {
        executable = Path.GetFullPath(executable);
        if (!Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) ||
            Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase) || executable.Contains('"'))
            throw new ArgumentException("Select the NXForge executable.", nameof(executable));
        const string classes = @"Software\Classes\";
        var command = OpenCommand(executable);
        var application = classes + @"Applications\" + Path.GetFileName(executable);
        var icon = "\"" + executable + "\",0";
        var entries = new List<AssociationEntry> {
            new(application, "FriendlyAppName", ApplicationName),
            new(application + @"\DefaultIcon", "", icon),
            new(application + @"\shell\open", "MultiSelectModel", "Player"),
            new(application + @"\shell\open\command", "", command),
            new(classes + ProgId, "", ApplicationName),
            new(classes + ProgId + @"\DefaultIcon", "", icon),
            new(classes + ProgId + @"\shell\open", "MultiSelectModel", "Player"),
            new(classes + ProgId + @"\shell\open\command", "", command),
            new(classes + ProgId + @"\Application", "ApplicationName", ApplicationName),
            new(classes + ProgId + @"\Application", "ApplicationIcon", icon),
            new(Capabilities, "ApplicationName", ApplicationName),
            new(Capabilities, "ApplicationDescription", "Nintendo Switch file viewer"),
            new(Capabilities, "ApplicationIcon", icon),
            new(@"Software\RegisteredApplications", ApplicationName, Capabilities)
        };
        foreach (var extension in Extensions) {
            entries.Add(new(application + @"\SupportedTypes", extension, ""));
            var typeId = TypeProgId(extension);
            var fileType = classes + typeId;
            entries.Add(new(classes + extension + @"\OpenWithProgids", typeId, ""));
            entries.Add(new(Capabilities + @"\FileAssociations", extension, typeId));
            entries.Add(new(fileType, "", "NXForge " + extension[1..].ToUpperInvariant() + " file"));
            var fileIcon = embeddedIcons
                ? "\"" + executable + "\"," + (-NativeIconId(extension)).ToString(System.Globalization.CultureInfo.InvariantCulture)
                : "\"" + TypeIconPath(executable, extension) + "\",0";
            entries.Add(new(fileType + @"\DefaultIcon", "", fileIcon));
            entries.Add(new(fileType + @"\shell\open", "MultiSelectModel", "Player"));
            entries.Add(new(fileType + @"\shell\open\command", "", command));
            entries.Add(new(fileType + @"\Application", "ApplicationName", ApplicationName));
        }
        return entries;
    }
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void RegisterCurrentExecutable()
    {
        Register(Environment.ProcessPath ?? throw new InvalidOperationException("Executable path unavailable."));
    }
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Register(string executable)
    {
        if (!File.Exists(executable)) throw new FileNotFoundException("Executable not found.", executable);
        var embeddedIcons = HasNativeIcons(executable);
        if (!embeddedIcons)
            foreach (var extension in Extensions)
                InstallTypeIcon(extension, "ico", TypeIconPath(executable, extension));
        foreach (var entry in Entries(executable, embeddedIcons)) {
            using var key = Registry.CurrentUser.CreateSubKey(entry.Key);
            key.SetValue(entry.Name, entry.Value, RegistryValueKind.String);
        }
        using (var applications = Registry.CurrentUser.OpenSubKey(@"Software\RegisteredApplications", true))
            RemoveLegacyApplicationName(applications);
        MigrateRegistration(Registry.CurrentUser, executable, executable);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED
        if (embeddedIcons) RemoveExtractedIcons(executable);
    }

    internal static string OpenCommand(string executable) => "\"" + Path.GetFullPath(executable) + "\" \"%1\"";

    private static bool IsOpenCommandFor(string? command, string executable) =>
        string.Equals(command, OpenCommand(executable), StringComparison.OrdinalIgnoreCase) ||
        string.Equals(command, "\"" + Path.GetFullPath(executable) + "\" \"%L\"", StringComparison.OrdinalIgnoreCase);

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void MigrateCurrentExecutable()
    {
        if (Environment.ProcessPath is { } executable && Path.GetExtension(executable).Equals(".exe", StringComparison.OrdinalIgnoreCase) &&
            !Path.GetFileName(executable).Equals("dotnet.exe", StringComparison.OrdinalIgnoreCase))
            Migrate(executable, executable);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static void Migrate(string previous, string current)
    {
        using var user = ExplorerRegistration.UserRegistry();
        if (MigrateRegistration(user, previous, current))
            ExplorerRegistration.NotifyShell();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    internal static bool MigrateRegistration(RegistryKey user, string previous, string current)
    {
        const string classes = @"Software\Classes\";
        var registrations = Extensions.Select(TypeProgId).Prepend(ProgId)
            .Concat(LegacyApplicationExecutables.Concat([Path.GetFileName(previous), Path.GetFileName(current), ForkAssociationLauncher.FileName])
                .Select(name => @"Applications\" + name)).Distinct(StringComparer.OrdinalIgnoreCase);
        var changed = false;
        var ownsRegistration = false;
        foreach (var registration in registrations)
        {
            var path = classes + registration;
            using var command = user.OpenSubKey(path + @"\shell\open\command", true);
            var value = command?.GetValue("") as string;
            if (!IsOpenCommandFor(value, previous) && !ForkAssociationLauncher.PointsTo(value, previous))
                continue;

            ownsRegistration = true;
            using var verb = user.OpenSubKey(path + @"\shell\open", true);
            var newCommand = OpenCommand(current);
            if (value != newCommand || verb?.GetValue("MultiSelectModel") as string != "Player")
            {
                verb!.SetValue("MultiSelectModel", "Player");
                command!.SetValue("", newCommand);
                changed = true;
            }

            using var icon = user.OpenSubKey(path + @"\DefaultIcon", true);
            RetargetIcon(icon, "", previous, current);
            using var application = user.OpenSubKey(path + @"\Application", true);
            RetargetIcon(application, "ApplicationIcon", previous, current);
        }
        if (changed)
        {
            using var capabilities = user.OpenSubKey(Capabilities, true);
            RetargetIcon(capabilities, "ApplicationIcon", previous, current);
        }

        // Leave the old Applications key usable for existing Windows UserChoice entries.
        // Its command now opens NXForge directly, so the two files can be removed.
        if (ownsRegistration)
        {
            try { ForkAssociationLauncher.RemoveIfOwned(previous); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.TraceWarning("Could not remove the previous association launcher: {0}", error.Message);
            }
        }
        return changed;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RetargetIcon(RegistryKey? key, string name, string previous, string current)
    {
        var prefix = "\"" + previous + "\",";
        if (!string.Equals(previous, current, StringComparison.OrdinalIgnoreCase) &&
            key?.GetValue(name) is string icon && icon.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            key.SetValue(name, "\"" + current + "\"," + icon[prefix.Length..]);
    }

    private static bool HasNativeIcons(string executable)
    {
        const uint loadAsDataFile = 0x00000002;
        var module = LoadLibraryEx(executable, IntPtr.Zero, loadAsDataFile);
        if (module == IntPtr.Zero) return false;
        try { return Extensions.All(extension => FindResource(module, (IntPtr)NativeIconId(extension), (IntPtr)14) != IntPtr.Zero); }
        finally { FreeLibrary(module); }
    }

    private static void RemoveExtractedIcons(string executable)
    {
        var folder = Path.GetDirectoryName(TypeIconPath(executable, Extensions[0]))!;
        if (!Directory.Exists(folder) || (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) return;
        try
        {
            foreach (var extension in Extensions)
            {
                var path = TypeIconPath(executable, extension);
                if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) == 0 &&
                    File.ReadAllBytes(path).AsSpan().SequenceEqual(ReadTypeIcon(extension, "ico")))
                    File.Delete(path);
            }
            if (!Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        { System.Diagnostics.Trace.TraceWarning("Could not remove previous NXForge icons: {0}", error.Message); }
    }
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void Unregister()
    {
        RemoveRegistration(Registry.CurrentUser, Environment.ProcessPath);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }

    /// <summary>Remove only this fork's registration, leaving other apps and UserChoice alone.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static void RemoveRegistration(RegistryKey user, string? executable = null)
    {
        foreach (var extension in Extensions)
        {
            using var openWith = user.OpenSubKey(@"Software\Classes\" + extension + @"\OpenWithProgids", true);
            openWith?.DeleteValue(ProgId, false);
            var typeId = TypeProgId(extension);
            openWith?.DeleteValue(typeId, false);
            var historyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\" + extension;
            using var historyProgIds = user.OpenSubKey(historyPath + @"\OpenWithProgids", true);
            historyProgIds?.DeleteValue(ProgId, false);
            historyProgIds?.DeleteValue(typeId, false);
            user.DeleteSubKeyTree(@"Software\Classes\" + typeId, false);
            using var history = user.OpenSubKey(historyPath + @"\OpenWithList", true);
            if (history != null)
            {
                var removed = history.GetValueNames().Where(name => name != "MRUList" &&
                    string.Equals(history.GetValue(name) as string, ForkAssociationLauncher.FileName, StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (var name in removed) history.DeleteValue(name, false);
                if (history.GetValue("MRUList") is string order && removed.Length > 0)
                    history.SetValue("MRUList", new string(order.Where(c => !removed.Contains(c.ToString())).ToArray()));
            }
        }
        user.DeleteSubKeyTree(@"Software\Classes\" + ProgId, false);
        user.DeleteSubKeyTree(@"Software\Classes\Applications\" + ForkAssociationLauncher.FileName, false);
        if (executable != null)
            foreach (var name in LegacyApplicationExecutables.Append(Path.GetFileName(executable)).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                var application = @"Software\Classes\Applications\" + name;
                using var command = user.OpenSubKey(application + @"\shell\open\command");
                if (IsOpenCommandFor(command?.GetValue("") as string, executable))
                    user.DeleteSubKeyTree(application, false);
            }
        user.DeleteSubKeyTree(@"Software\NxFileViewerFork\Capabilities", false);
        using var applications = user.OpenSubKey(@"Software\RegisteredApplications", true);
        applications?.DeleteValue(ApplicationName, false);
        RemoveLegacyApplicationName(applications);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void RemoveLegacyApplicationName(RegistryKey? applications)
    {
        if (applications?.GetValue(LegacyApplicationName) as string == Capabilities)
            applications.DeleteValue(LegacyApplicationName, false);
    }

    private static byte[] ReadTypeIcon(string extension, string format)
    {
        var name = "Viewer.FileTypeIcons." + extension[1..].ToUpperInvariant() + "." + format;
        using var resource = typeof(ForkFileAssociations).Assembly.GetManifestResourceStream(name)
            ?? throw new IOException("Missing NXForge file type icon " + name);
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        return buffer.ToArray();
    }

    internal static bool InstallTypeIcon(string extension, string format, string destination)
    {
        var bytes = ReadTypeIcon(extension, format);
        if (File.Exists(destination) && File.ReadAllBytes(destination).AsSpan().SequenceEqual(bytes)) return false;
        Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
        var temporary = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllBytes(temporary, bytes);
            File.Move(temporary, destination, overwrite: true);
        }
        finally { File.Delete(temporary); }
        return true;
    }

    [DllImport("kernel32.dll", EntryPoint = "LoadLibraryExW", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadLibraryEx(string file, IntPtr reserved, uint flags);

    [DllImport("kernel32.dll", EntryPoint = "FindResourceW")]
    private static extern IntPtr FindResource(IntPtr module, IntPtr name, IntPtr type);

    [DllImport("kernel32.dll")]
    private static extern bool FreeLibrary(IntPtr module);

    [DllImport("shell32.dll")]
    private static extern void SHChangeNotify(uint eventId, uint flags, IntPtr item1, IntPtr item2);
}
