using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Emignatik.NxFileViewer.Services.FileAssociations;
using Microsoft.Win32;
using NxFileViewer.Avalonia.Updates;

namespace NxFileViewer.Avalonia;

internal static class InstallationIntegrationMigration
{
    internal static async Task ApplyAsync(string previous, string current, Action<string> report, bool upgradeExplorer = true)
    {
        if (OperatingSystem.IsWindows())
            await MigrateWindowsAsync(previous, current, report, upgradeExplorer);
        else if (OperatingSystem.IsLinux())
            Attempt(() => MigrateLinux(previous, current, report), report);
        else if (OperatingSystem.IsMacOS() && current.EndsWith(".app", StringComparison.OrdinalIgnoreCase))
        {
            Attempt(() => MacFileAssociationRegistration.RegisterApplication(current), report);
            if (!SamePath(previous, current))
            {
                var folders = UserShortcutFolders();
                Attempt(() => MigrateSymbolicLinks(folders, previous, current, report), report);
                Attempt(() => MacFileAssociationRegistration.MigrateAliases(previous, current, folders, report), report);
                try { await RewriteMacDockAsync(current, [previous]); }
                catch (Exception error) when (IntegrationError(error)) { report(error.Message); }
            }
        }
    }

    private static bool SamePath(string? value, string expected) =>
        string.Equals(value, expected, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal);

    private static string[] UserShortcutFolders()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
        return new[] { desktop, Path.Combine(home, "Applications"), Path.Combine(home, ".local", "bin"), Path.Combine(home, "bin") }
            .Where(folder => Path.IsPathFullyQualified(folder) && !SamePath(folder, home) && Directory.Exists(folder))
            .Distinct().ToArray();
    }

    private static void MigrateLinux(string previous, string current, Action<string> report)
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
        var applications = Path.Combine(home, "applications");
        var icon = LinuxDesktopLauncher.InstallIcon(home);
        foreach (var directory in UserShortcutFolders().Append(applications).Where(Path.IsPathFullyQualified).Distinct())
        {
            if (!Directory.Exists(directory)) continue;
            foreach (var path in Directory.EnumerateFiles(directory, "*.desktop", new EnumerationOptions
            {
                RecurseSubdirectories = directory == applications, IgnoreInaccessible = true,
                AttributesToSkip = FileAttributes.ReparsePoint
            }))
                Attempt(() =>
                {
                    if (new FileInfo(path).LinkTarget != null) return;
                    var text = File.ReadAllText(path);
                    var migrated = RewriteDesktopEntry(text, previous, current);
                    if (TargetsLinuxApplication(migrated, current))
                        migrated = SetDesktopEntryValue(migrated, "Icon", LinuxDesktopLauncher.EscapeValue(icon));
                    if (migrated == text) return;
                    WriteLinuxIntegrationFile(path, migrated, path, overwrite: true);
                }, report);
        }
        MigrateLinuxDesktopIds(applications, current, report);
        foreach (var directory in UserShortcutFolders())
            Attempt(() => RemoveDuplicateLinuxShortcuts(directory, current), report);
        if (!SamePath(previous, current))
            MigrateSymbolicLinks(UserShortcutFolders(), previous, current, report);
    }

    internal static void ResumeLinuxDesktopIdMigration(string current, Action<string> report)
    {
        Attempt(() =>
        {
            var data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            if (!Path.IsPathFullyQualified(data)) return;
            var applications = Path.Combine(data, "applications");
            if (File.Exists(Path.Combine(applications, LinuxDesktopLauncher.DesktopFile)) ||
                LinuxDesktopLauncher.LegacyDesktopFiles.Any(id => File.Exists(Path.Combine(applications, id))))
                MigrateLinux(current, current, report);
        }, report);
    }

    private static void MigrateLinuxDesktopIds(string applications, string current, Action<string> report)
    {
        var migratedIds = new HashSet<string>(StringComparer.Ordinal);
        Attempt(() => PromoteLinuxDesktopEntries(applications, current, migratedIds), report);
        if (migratedIds.Count > 0)
        {
            var config = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData, Environment.SpecialFolderOption.DoNotVerify);
            foreach (var directory in new[] { config, applications }.Where(Path.IsPathFullyQualified).Distinct().Where(Directory.Exists))
                foreach (var path in Directory.EnumerateFiles(directory, "*mimeapps.list").Append(Path.Combine(directory, "defaults.list")))
                    Attempt(() =>
                    {
                        if (!File.Exists(path) || new FileInfo(path).LinkTarget != null) return;
                        var original = File.ReadAllText(path);
                        var migrated = RewriteLinuxDesktopIds(original, migratedIds);
                        if (original != migrated) WriteLinuxIntegrationFile(path, migrated, path, overwrite: true);
                    }, report);
            Attempt(() => RunLinuxTool("update-desktop-database", applications), report);
            Attempt(() => MigrateGnomeFavorites(migratedIds), report);
        }
        Attempt(() =>
        {
            var entry = Path.Combine(applications, LinuxDesktopLauncher.DesktopFile);
            if (!File.Exists(entry) || new FileInfo(entry).LinkTarget != null) return;
            var text = File.ReadAllText(entry);
            if (!TargetsLinuxApplication(text, current)) return;
            var dataHome = Path.GetDirectoryName(applications)!;
            var dataDirectories = MainWindow.LinuxAssociationDataDirectories(dataHome);
            var mimeTypes = DesktopEntryMimeTypes(text);
            var ownExtensions = ForkFileAssociations.Extensions.Where(extension =>
                mimeTypes.Contains(MainWindow.LinuxFileTypeMime(extension), StringComparer.Ordinal)).ToArray();
            if (MainWindow.WriteLinuxFileTypeDefinitions(dataHome, ownExtensions))
                RunLinuxTool("update-mime-database", Path.Combine(dataHome, "mime"));
            var iconsChanged = false;
            foreach (var extension in ForkFileAssociations.Extensions)
            {
                var mime = ownExtensions.Contains(extension) ? MainWindow.LinuxFileTypeMime(extension) :
                    MainWindow.FindRegisteredLinuxMimeType(extension, dataDirectories);
                if (mimeTypes.Contains(mime, StringComparer.Ordinal))
                    iconsChanged |= MainWindow.InstallLinuxFileTypeIcon(dataHome, extension, mime);
            }
            if (iconsChanged) MainWindow.RefreshLinuxFileTypeIcons(dataHome);
        }, report);
    }

    internal static void RemoveDuplicateLinuxShortcuts(string directory, string current)
    {
        var canonical = Path.Combine(directory, LinuxDesktopLauncher.DesktopFile);
        if (!File.Exists(canonical) || new FileInfo(canonical).LinkTarget != null) return;
        var text = File.ReadAllText(canonical);
        if (!TargetsLinuxApplication(text, current)) return;
        foreach (var id in LinuxDesktopLauncher.LegacyDesktopFiles)
        {
            var path = Path.Combine(directory, id);
            if (!File.Exists(path) || new FileInfo(path).LinkTarget != null) continue;
            var legacy = File.ReadAllText(path);
            if (TargetsLinuxApplication(legacy, current) && EquivalentShortcut(legacy).SequenceEqual(EquivalentShortcut(text)))
                File.Delete(path);
        }

        static IEnumerable<string> EquivalentShortcut(string value) =>
            value.Split('\n').Select(line => line.TrimEnd('\r')).Where(line => line.Length != 0 &&
                !line.StartsWith("Icon=", StringComparison.Ordinal) && !line.StartsWith("StartupWMClass=", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal);
    }

    internal static void PromoteLinuxDesktopEntries(string directory, string current, HashSet<string> migratedIds)
    {
        if (!Directory.Exists(directory)) return;
        var canonical = Path.Combine(directory, LinuxDesktopLauncher.DesktopFile);
        var legacy = LinuxDesktopLauncher.LegacyDesktopFiles
            .Select(id => Path.Combine(directory, id))
            .Distinct(OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal)
            .Where(path => File.Exists(path) && new FileInfo(path).LinkTarget == null)
            .Select(path => (Path: path, Text: File.ReadAllText(path)))
            .Where(entry => TargetsLinuxApplication(entry.Text, current))
            .ToArray();
        if (legacy.Length == 0) return;

        var main = new FileInfo(canonical);
        if (main.LinkTarget != null) return;
        var original = main.Exists ? File.ReadAllText(canonical) : null;
        if (original != null && !TargetsLinuxApplication(original, current)) return;
        var source = original ?? legacy[0].Text;
        var mime = legacy.SelectMany(entry => DesktopEntryMimeTypes(entry.Text))
            .Concat(DesktopEntryMimeTypes(source)).Distinct(StringComparer.Ordinal).ToArray();
        var updated = SetDesktopEntryValue(source, "StartupWMClass", LinuxDesktopLauncher.LauncherName);
        if (original == null && DesktopEntryValue(source, "Hidden") == "true")
            updated = SetDesktopEntryValue(SetDesktopEntryValue(updated, "Hidden", "false"), "NoDisplay", "false");
        if (mime.Length > 0) updated = SetDesktopEntryValue(updated, "MimeType", string.Join(';', mime) + ";");
        if (updated != original)
            WriteLinuxIntegrationFile(canonical, updated, original == null ? legacy[0].Path : canonical, overwrite: original != null);

        foreach (var entry in legacy)
        {
            var hidden = SetDesktopEntryValue(SetDesktopEntryValue(entry.Text, "NoDisplay", "true"), "Hidden", "true");
            if (hidden != entry.Text) WriteLinuxIntegrationFile(entry.Path, hidden, entry.Path, overwrite: true);
            migratedIds.Add(Path.GetFileName(entry.Path));
        }
    }

    private static bool TargetsLinuxApplication(string text, string executable)
    {
        var command = DesktopEntryValue(text, "Exec");
        if (command == null) return false;
        var quoted = LinuxDesktopLauncher.QuoteExecutable(executable);
        return StartsWithExecutable(command, quoted) ||
            !executable.Any(char.IsWhiteSpace) && StartsWithExecutable(command, executable);
    }

    private static bool StartsWithExecutable(string command, string executable) =>
        command.StartsWith(executable, StringComparison.Ordinal) &&
        (command.Length == executable.Length || char.IsWhiteSpace(command[executable.Length]));

    private static readonly Regex DesktopEntry = new(@"(?m)^\[Desktop Entry\]\r?\n(?:(?!\[)[^\r\n]*(?:\r?\n|$))*");

    private static string? DesktopEntryValue(string text, string key) =>
        DesktopEntry.Match(text).Value.Split('\n')
            .FirstOrDefault(line => line.StartsWith(key + "=", StringComparison.Ordinal))?[(key.Length + 1)..].TrimEnd('\r');

    private static string[] DesktopEntryMimeTypes(string text) =>
        DesktopEntryValue(text, "MimeType")?.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries) ?? [];

    private static string SetDesktopEntryValue(string text, string key, string value)
    {
        var section = DesktopEntry.Match(text);
        if (!section.Success) return text;
        var attribute = new Regex(@"(?m)^" + Regex.Escape(key) + @"=[^\r\n]*");
        if (attribute.IsMatch(section.Value))
            return text[..section.Index] + attribute.Replace(section.Value, _ => key + "=" + value, 1) + text[(section.Index + section.Length)..];
        var firstLineEnd = text.IndexOf('\n', section.Index);
        var newline = firstLineEnd > 0 && text[firstLineEnd - 1] == '\r' ? "\r\n" : "\n";
        return text.Insert(firstLineEnd + 1, key + "=" + value + newline);
    }

    internal static string RewriteLinuxDesktopIds(string text, IReadOnlySet<string> legacyIds)
    {
        var associations = !Regex.IsMatch(text, @"(?m)^\s*\[");
        return Regex.Replace(text, @"(?m)^[^\r\n]+", match =>
        {
            var line = match.Value.Trim();
            if (line.StartsWith('['))
                associations = line is "[Default Applications]" or "[Added Associations]" or "[Removed Associations]";
            var equals = match.Value.IndexOf('=');
            if (!associations || equals <= 0 || line.StartsWith('#') || line.StartsWith(';')) return match.Value;
            var ids = match.Value[(equals + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (!ids.Any(legacyIds.Contains)) return match.Value;
            var replacements = ids.Select(id => legacyIds.Contains(id) ? LinuxDesktopLauncher.DesktopFile : id).Distinct(StringComparer.Ordinal);
            return match.Value[..(equals + 1)] + string.Join(';', replacements) + ";";
        });
    }

    private static void WriteLinuxIntegrationFile(string path, string contents, string modeSource, bool overwrite)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, contents);
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(modeSource));
            File.Move(temporary, path, overwrite);
        }
        finally { File.Delete(temporary); }
    }

    private static void MigrateGnomeFavorites(IReadOnlySet<string> legacyIds)
    {
        var desktop = Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")?.Split(':');
        if (desktop?.Contains("GNOME", StringComparer.OrdinalIgnoreCase) != true) return;
        var favorites = RunLinuxTool("gsettings", "get", "org.gnome.shell", "favorite-apps");
        if (favorites == null || !favorites.StartsWith('[') || !favorites.EndsWith(']')) return;
        // gsettings emits a GVariant array of quoted strings. Leave unrecognized syntax alone.
        var items = Regex.Matches(favorites, "'[^'\\\\]*'").Select(match => match.Value).ToArray();
        if (items.Length == 0 || Regex.Replace(favorites, "'[^'\\\\]*'|[\\[\\],\\s]", "").Length != 0 ||
            !items.Any(item => legacyIds.Contains(item[1..^1]))) return;
        var migrated = items.Select(item => legacyIds.Contains(item[1..^1]) ? "'" + LinuxDesktopLauncher.DesktopFile + "'" : item)
            .Distinct(StringComparer.Ordinal);
        RunLinuxTool("gsettings", "set", "org.gnome.shell", "favorite-apps", "[" + string.Join(", ", migrated) + "]");
    }

    private static string? RunLinuxTool(string tool, params string[] arguments)
    {
        var start = new ProcessStartInfo(tool) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        try
        {
            using var process = Process.Start(start) ?? throw new IOException("Could not start " + tool);
            var output = process.StandardOutput.ReadToEndAsync();
            var error = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(3000))
            {
                process.Kill();
                throw new IOException(tool + " timed out.");
            }
            if (process.ExitCode != 0) throw new IOException(error.GetAwaiter().GetResult().Trim());
            return output.GetAwaiter().GetResult().Trim();
        }
        catch (System.ComponentModel.Win32Exception error) when (error.NativeErrorCode == 2) { return null; }
    }

    internal static string RewriteDesktopEntry(string text, string previous, string current)
    {
        var quotedPrevious = LinuxDesktopLauncher.QuoteExecutable(previous);
        var quotedCurrent = LinuxDesktopLauncher.QuoteExecutable(current);
        var changedMainCommand = false;
        var inDesktopEntry = false;
        var migrated = Regex.Replace(text, @"^[^\r\n]+", line =>
        {
            if (line.Value.StartsWith('[')) inDesktopEntry = line.Value == "[Desktop Entry]";
            if (line.Value.StartsWith("TryExec=", StringComparison.Ordinal) && line.Value[8..] == previous)
                return "TryExec=" + current;
            if (!line.Value.StartsWith("Exec=", StringComparison.Ordinal)) return line.Value;
            var command = line.Value[5..];
            foreach (var executable in new[] { quotedPrevious, previous })
            {
                if (executable == previous && previous.Any(char.IsWhiteSpace)) continue;
                if (!StartsWithExecutable(command, executable)) continue;
                changedMainCommand |= inDesktopEntry;
                return "Exec=" + quotedCurrent + command[executable.Length..];
            }
            return line.Value;
        }, RegexOptions.Multiline);
        if (!changedMainCommand) return migrated;
        return Regex.Replace(migrated, @"(?m)(^\[Desktop Entry\]\r?\n(?:(?!\[)[^\r\n]*\r?\n)*?)^Name=(?:NxFileViewer Fork(?:[ ·-]+Avalonia)?|NxFileViewer)(?=\r?$)",
            match => match.Groups[1].Value + "Name=" + ViewerBrand.DisplayName);
    }

    private static void MigrateSymbolicLinks(IEnumerable<string> folders, string previous, string current, Action<string> report)
    {
        foreach (var folder in folders)
            foreach (var entry in Directory.EnumerateFileSystemEntries(folder))
                Attempt(() =>
                {
                    var path = new FileInfo(entry);
                    if (path.LinkTarget is not { } target ||
                        !SamePath(Path.GetFullPath(target, folder), previous)) return;
                    var temp = entry + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try
                    {
                        File.CreateSymbolicLink(temp, current);
                        File.Move(temp, entry, overwrite: true);
                    }
                    finally { File.Delete(temp); }
                }, report);
    }

    [SupportedOSPlatform("windows")]
    private static async Task MigrateWindowsAsync(string previous, string current, Action<string> report, bool upgradeExplorer)
    {
        Attempt(() => MigrateWindowsAssociations(previous, current), report);
        var migrateModern = false;
        Attempt(() => migrateModern = MigrateWindowsExplorer(previous, current), report);
        if (!SamePath(previous, current)) Attempt(() => MigrateWindowsShortcuts(previous, current, report), report);
        if (!migrateModern || !upgradeExplorer || !ViewerBrand.IsNxForgeRelease) return;
        try
        {
            if (await ExplorerIntegration.InstalledModernPackageAsync() is { IsNxForge: false })
                await ExplorerIntegration.InstallModernFromRelease(includePrereleases: false);
        }
        catch (Exception error) when (IntegrationError(error)) { report(error.Message); }
    }

    [SupportedOSPlatform("windows")]
    private static void MigrateWindowsAssociations(string previous, string current)
    {
        using var user = ExplorerRegistration.UserRegistry();
        using var association = user.OpenSubKey(@"Software\Classes\" + ForkFileAssociations.ProgId + @"\shell\open\command");
        var command = association?.GetValue("") as string;
        if (ForkAssociationLauncher.PointsTo(command, previous) || IsOpenCommandFor(command, previous))
            ForkFileAssociations.Register(current);

        var applicationPath = @"Software\Classes\Applications\" + Path.GetFileName(previous);
        using (var open = user.OpenSubKey(applicationPath + @"\shell\open\command", true))
        {
            if (IsOpenCommandFor(open?.GetValue("") as string, previous))
            {
                var launcher = ForkAssociationLauncher.Ensure(current);
                open!.SetValue("", "\"" + launcher + "\" \"%1\"");
                using var application = user.OpenSubKey(applicationPath, true);
                application?.SetValue("FriendlyAppName", ViewerBrand.DisplayName);
                using var icon = user.OpenSubKey(applicationPath + @"\DefaultIcon", true);
                if (SamePath(icon?.GetValue("") as string, "\"" + previous + "\",0"))
                    icon!.SetValue("", "\"" + current + "\",0");
                ExplorerRegistration.NotifyShell();
            }
        }
    }

    [SupportedOSPlatform("windows")]
    private static bool MigrateWindowsExplorer(string previous, string current)
    {
        using var user = ExplorerRegistration.UserRegistry();
        using var config = user.OpenSubKey(ExplorerRegistration.ConfigurationKey);
        if (!SamePath(config?.GetValue("Executable") as string, previous)) return false;
        var language = Emignatik.NxFileViewer.Localization.LocalizationManager.Instance.Current.Keys.CultureName;
        var classic = new[] { "*", "Directory" }.Any(type =>
        {
            using var key = user.OpenSubKey(@"Software\Classes\" + type + @"\shell\NxFileViewerFork");
            return SamePath(key?.GetValue("ExplorerCommandHandler") as string, ExplorerIntegration.ClassId);
        });
        if (classic) ExplorerIntegration.RegisterClassic(current);
        else ExplorerRegistration.RegisterTarget(language, current);
        return true;
    }

    [SupportedOSPlatform("windows")]
    internal static void RefreshWindowsClassicMenu(string current)
    {
        using var user = ExplorerRegistration.UserRegistry();
        using var config = user.OpenSubKey(ExplorerRegistration.ConfigurationKey);
        if (!SamePath(config?.GetValue("Executable") as string, current)) return;
        foreach (var type in new[] { "*", "Directory" })
        {
            using var key = user.OpenSubKey(@"Software\Classes\" + type + @"\shell\NxFileViewerFork");
            if (!SamePath(key?.GetValue("ExplorerCommandHandler") as string, ExplorerIntegration.ClassId) ||
                string.Equals(key?.GetValue("MUIVerb") as string, ViewerBrand.DisplayName, StringComparison.Ordinal)) continue;
            ExplorerIntegration.RegisterClassic(current);
            return;
        }
    }

    private static bool IsOpenCommandFor(string? command, string executable) =>
        SamePath(command, "\"" + executable + "\" \"%1\"") || SamePath(command, "\"" + executable + "\" \"%L\"");

    [SupportedOSPlatform("windows")]
    private static void MigrateWindowsShortcuts(string previous, string current, Action<string> report)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host is unavailable.");
        var shell = Activator.CreateInstance(type) ?? throw new InvalidOperationException("Windows Script Host could not start.");
        try
        {
            var roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            var locations = new[] { Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.Programs),
                Path.Combine(roaming, @"Microsoft\Internet Explorer\Quick Launch\User Pinned"),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms) };
            foreach (var folder in locations.Where(Path.IsPathFullyQualified).Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase))
            foreach (var link in Directory.EnumerateFiles(folder, "*.lnk", new EnumerationOptions
            {
                RecurseSubdirectories = folder != locations[0] && folder != locations[3],
                IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint
            }))
                Attempt(() =>
                {
                    var shortcut = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, [link])!;
                    try
                    {
                        var shortcutType = shortcut.GetType();
                        string? Get(string name) => shortcutType.InvokeMember(name, BindingFlags.GetProperty, null, shortcut, null) as string;
                        void Set(string name, string value) =>
                            shortcutType.InvokeMember(name, BindingFlags.SetProperty, null, shortcut, [value]);
                        if (!SamePath(Get("TargetPath"), previous)) return;
                        var icon = Get("IconLocation");
                        if (icon != null && icon.StartsWith(previous + ",", StringComparison.OrdinalIgnoreCase))
                            Set("IconLocation", current + icon[previous.Length..]);
                        if (SamePath(Get("WorkingDirectory"), Path.GetDirectoryName(previous)!))
                            Set("WorkingDirectory", Path.GetDirectoryName(current)!);
                        Set("TargetPath", current);
                        shortcutType.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                    }
                    finally { Marshal.ReleaseComObject(shortcut); }
                }, report);
        }
        finally { Marshal.ReleaseComObject(shell); }
    }

    internal static async Task RepairMacDockAsync(string current)
    {
        if (Path.GetFileName(current) != AvaloniaAppUpdater.BrandedMacBundle) return;
        var directory = Path.GetDirectoryName(current)!;
        var previous = new[] { "NxFileViewerFork.app", "NxFileViewer Fork Avalonia.app", "NxFileViewer Fork.app", "NxFileViewer.app" }
            .Select(name => Path.Combine(directory, name))
            .Where(path => !Directory.Exists(path) && !File.Exists(path) && new DirectoryInfo(path).LinkTarget == null)
            .ToArray();
        if (previous.Length > 0) await RewriteMacDockAsync(current, previous);
    }

    private static async Task RewriteMacDockAsync(string current, string[] previousPaths)
    {
        const string script = """
            ObjC.import('Foundation')
            ObjC.import('AppKit')
            ObjC.import('CoreFoundation')
            function run(args) {
                const [current, ...previousPaths] = args;
                const trimSlash = path => path.replace(/\/+$/, "");
                const canonical = trimSlash(current);
                const previous = new Set(previousPaths.map(trimSlash));
                const currentUrl = $.NSURL.fileURLWithPathIsDirectory(current, true);
                const errors = [];
                try {
                    const domain = $('com.apple.dock');
                    let dockChanged = false;
                    function entryPath(entry) {
                        const tile = entry.objectForKey('tile-data');
                        if (!tile || !ObjC.unwrap(tile)) return null;
                        const data = tile.objectForKey('file-data');
                        if (!data || !ObjC.unwrap(data)) return null;
                        const value = ObjC.unwrap(data.objectForKey('_CFURLString'));
                        if (typeof value !== 'string') return null;
                        const path = value.startsWith('file:') ? ObjC.unwrap($.NSURL.URLWithString(value).path) : value;
                        return typeof path === 'string' ? trimSlash(path) : null;
                    }
                    for (const key of ['persistent-apps', 'persistent-others', 'recent-apps']) {
                        const entries = $.CFPreferencesCopyAppValue($(key), domain);
                        if (!entries || !ObjC.unwrap(entries)) continue;
                        const updated = $.NSMutableArray.array;
                        let brandedExists = false;
                        for (let i = 0; i < entries.count; i++)
                            if (entryPath(entries.objectAtIndex(i)) === canonical) brandedExists = true;
                        let changed = false;
                        for (let i = 0; i < entries.count; i++) {
                            const entry = entries.objectAtIndex(i);
                            if (!previous.has(entryPath(entry))) {
                                updated.addObject(entry);
                                continue;
                            }
                            changed = true;
                            if (key === 'recent-apps' || brandedExists) continue;
                            const newEntry = entry.mutableCopy;
                            const newTile = entry.objectForKey('tile-data').mutableCopy;
                            const newData = newTile.objectForKey('file-data').mutableCopy;
                            newData.setObjectForKey(currentUrl.absoluteString, '_CFURLString');
                            newData.setObjectForKey($.NSNumber.numberWithInt(15), '_CFURLStringType');
                            newTile.setObjectForKey(newData, 'file-data');
                            newTile.setObjectForKey('NXForge', 'file-label');
                            newTile.removeObjectForKey('book');
                            newEntry.setObjectForKey(newTile, 'tile-data');
                            updated.addObject(newEntry);
                            brandedExists = true;
                        }
                        if (changed) {
                            $.CFPreferencesSetAppValue($(key), updated, domain);
                            dockChanged = true;
                        }
                    }
                    if (dockChanged) {
                        if (!$.CFPreferencesAppSynchronize(domain)) throw Error('Could not save the NXForge Dock item.');
                        const docks = $.NSRunningApplication.runningApplicationsWithBundleIdentifier('com.apple.dock');
                        for (let i = 0; i < docks.count; i++) docks.objectAtIndex(i).terminate;
                    }
                } catch (error) {
                    errors.push(error.message);
                }
                if (errors.length !== 0) throw Error(errors.join('\n'));
            }
            """;
        var start = new ProcessStartInfo("/usr/bin/osascript") { UseShellExecute = false, RedirectStandardError = true };
        foreach (var argument in new[] { "-l", "JavaScript", "-e", script, current }.Concat(previousPaths))
            start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start macOS shortcut migration.");
        var error = process.StandardError.ReadToEndAsync();
        using var timeout = new System.Threading.CancellationTokenSource(TimeSpan.FromSeconds(15));
        try { await process.WaitForExitAsync(timeout.Token); }
        catch (OperationCanceledException) { if (!process.HasExited) process.Kill(); throw; }
        if (process.ExitCode != 0) throw new IOException(await error);
    }

    private static void Attempt(Action apply, Action<string> report)
    {
        try { apply(); }
        catch (Exception error) when (IntegrationError(error)) { report(error.Message); }
    }

    private static bool IntegrationError(Exception error) => error is IOException or UnauthorizedAccessException or
        COMException or InvalidOperationException or TargetInvocationException or ArgumentException or
        System.Security.SecurityException or System.ComponentModel.Win32Exception or OperationCanceledException or
        System.Net.Http.HttpRequestException or DllNotFoundException or EntryPointNotFoundException;
}

