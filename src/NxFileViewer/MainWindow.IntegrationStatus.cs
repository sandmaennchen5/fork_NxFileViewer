using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Media;
using Emignatik.NxFileViewer.Services.FileAssociations;
using NxFileViewer.Avalonia.Updates;

namespace NxFileViewer.Avalonia;

public partial class MainWindow
{
    private Action? _refreshShortcutStatus;
    private int _integrationStatusVersion;
    private bool IntegrationStatusGerman => _text.CultureName.StartsWith("de", StringComparison.OrdinalIgnoreCase);

    private string IntegrationActive => IntegrationStatusGerman ? "Aktiv" : "Active";
    private string IntegrationOther => IntegrationStatusGerman ? "Andere App" : "Other app";
    private string IntegrationInactive => IntegrationStatusGerman ? "Inaktiv" : "Inactive";

    private string IntegrationStatus(string? registered, bool current) => registered == null ? IntegrationInactive :
        (current ? IntegrationActive : IntegrationOther) + (registered.Length == 0 ? "" : " — " + registered);

    private string FormatAssociationStatus(IEnumerable<(string Extension, string? Target, bool Current)> associations)
    {
        var rows = associations.ToArray();
        static string Extensions(IEnumerable<(string Extension, string? Target, bool Current)> items)
            => string.Join(" ", items.Select(item => item.Extension.ToUpperInvariant()));
        string Group(string heading, IEnumerable<(string Extension, string? Target, bool Current)> items)
        {
            var extensions = Extensions(items);
            return heading + " (" + (extensions.Length == 0 ? "—" : extensions) + ")";
        }
        var other = rows.Where(row => row.Target != null && !row.Current).ToArray();
        return string.Join(Environment.NewLine, new[]
        {
            Group(IntegrationActive, rows.Where(row => row.Current)),
            Group(IntegrationOther, other),
            Group(IntegrationInactive, rows.Where(row => row.Target == null))
        }.Concat(other.GroupBy(row => row.Target).Select(group => Extensions(group) + " — " + group.Key)));
    }

    private void RefreshProgramIntegrations()
    {
        _refreshShortcutStatus?.Invoke();
        if (_unixAssociationActivity is { } activity) _ = RefreshUnixFileAssociationsAsync(activity);
        if (OperatingSystem.IsWindows()) _ = RefreshWindowsIntegrationsAsync();
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private async Task RefreshWindowsIntegrationsAsync()
    {
        var version = ++_integrationStatusVersion;
        try
        {
            using var user = ExplorerRegistration.UserRegistry();
            using var config = user.OpenSubKey(ExplorerRegistration.ConfigurationKey);
            var registered = config?.GetValue("Executable") as string;
            var current = Environment.ProcessPath;
            using var classic = user.OpenSubKey(@"Software\Classes\*\shell\NxFileViewerFork");
            var classicRegistered = string.Equals(classic?.GetValue("ExplorerCommandHandler") as string, ExplorerIntegration.ClassId,
                StringComparison.OrdinalIgnoreCase);
            ClassicExplorerActivity.Text = (IntegrationStatusGerman ? "Klassisch" : "Classic") + " — " + IntegrationStatus(classicRegistered ? registered : null,
                IsExplorerRegisteredForViewer(registered, current));

            AssociationActivity.Text = FormatAssociationStatus(ForkFileAssociations.Extensions.Select(extension =>
            {
                var target = ReadWindowsAssociationTarget(extension);
                return (extension, target, IsExplorerRegisteredForViewer(target, current));
            }));

            if (!ModernExplorerActions.IsVisible) return;
            ModernExplorerActivity.Text = IntegrationStatusGerman ? "Modernes Menü wird geprüft …" : "Checking modern menu …";
            var installed = await ExplorerIntegration.InstalledModernVersionAsync();
            if (!_closed && version == _integrationStatusVersion)
                ModernExplorerActivity.Text = "Modern — " + IntegrationStatus(installed != null ? registered : null,
                    IsExplorerRegisteredForViewer(registered, current)) + (installed == null ? "" : " · Version " + installed);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.Security.SecurityException or
            InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException or
            OperationCanceledException or FormatException)
        {
            if (!_closed && version == _integrationStatusVersion)
            {
                if (ModernExplorerActions.IsVisible) ModernExplorerActivity.Text = error.Message;
                else ExplorerRegistrationStatus.Text = error.Message;
            }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? ReadWindowsAssociationTarget(string extension)
    {
        const uint ignoreUnknown = 0x400;
        const uint executable = 2;
        const uint friendlyAppName = 4;
        string? Query(uint kind)
        {
            uint size = 0;
            if (AssocQueryString(ignoreUnknown, kind, extension, null, null, ref size) != 1 || size <= 1) return null;
            var value = new StringBuilder((int)size);
            return AssocQueryString(ignoreUnknown, kind, extension, null, value, ref size) == 0 ? value.ToString() : null;
        }
        var target = Query(executable);
        if (target == null) return Query(friendlyAppName);
        if (!Path.IsPathFullyQualified(target) ||
            !string.Equals(Path.GetFileName(target), ForkAssociationLauncher.FileName, StringComparison.OrdinalIgnoreCase))
            return target;
        var folder = Path.GetDirectoryName(target)!;
        var reference = Path.Combine(folder, "NxFileViewerFork.Open.target");
        if (!File.Exists(reference)) return target;
        var name = File.ReadAllText(reference).Trim();
        return name.Length > 0 && name == Path.GetFileName(name) ? Path.Combine(folder, name) : target;
    }

    [DllImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int AssocQueryString(uint flags, uint kind, string association, string? verb, StringBuilder? value, ref uint size);

    private static string? ReadQuotedExecutable(string? command)
    {
        if (command == null || !command.StartsWith('"')) return null;
        var end = command.IndexOf('"', 1);
        return end > 1 ? command[1..end] : null;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private void AddWindowsShortcutStatus()
    {
        var group = ProgramGroup(_text.LinuxShortcuts);
        var status = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        var result = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var startMenu = new Button
        {
            Content = IntegrationStatusGerman ? "Im Startmenü erstellen" : "Create in Start menu",
            Margin = new global::Avalonia.Thickness(0, 0, 8, 4)
        };
        var desktop = new Button { Content = _text.LinuxShortcutDesktop };
        startMenu.Click += (_, _) => CreateShortcut(Environment.SpecialFolder.Programs);
        desktop.Click += (_, _) => CreateShortcut(Environment.SpecialFolder.DesktopDirectory);
        group.Children.Add(new WrapPanel { Children = { startMenu, desktop } });
        group.Children.Add(status);
        group.Children.Add(result);
        _refreshShortcutStatus = () =>
        {
            try
            {
                var shell = CreateWindowsShortcutShell();
                try
                {
                    var roots = new[]
                    {
                        (Environment.SpecialFolder.DesktopDirectory, false), (Environment.SpecialFolder.CommonDesktopDirectory, false),
                        (Environment.SpecialFolder.Programs, true), (Environment.SpecialFolder.CommonPrograms, true)
                    };
                    var current = Environment.ProcessPath;
                    var links = roots.SelectMany(root =>
                    {
                        var folder = Environment.GetFolderPath(root.Item1);
                        return Directory.Exists(folder) ? Directory.EnumerateFiles(folder, "*.lnk", new EnumerationOptions
                        {
                            RecurseSubdirectories = root.Item2, IgnoreInaccessible = true,
                            AttributesToSkip = FileAttributes.ReparsePoint
                        }) : [];
                    }).Distinct(StringComparer.OrdinalIgnoreCase);
                    var lines = new List<string>();
                    foreach (var link in links)
                    {
                        var name = Path.GetFileNameWithoutExtension(link);
                        var normalized = name.Replace(" ", "", StringComparison.Ordinal);
                        if (normalized.Contains("LogViewer", StringComparison.OrdinalIgnoreCase)) continue;
                        if (!normalized.StartsWith("NxFileViewer", StringComparison.OrdinalIgnoreCase) &&
                            !normalized.Equals(ViewerBrand.DisplayName.Replace(" ", "", StringComparison.Ordinal), StringComparison.OrdinalIgnoreCase))
                            continue;
                        var target = WindowsShortcutTarget(shell, link);
                        var programs = Environment.GetFolderPath(Environment.SpecialFolder.Programs);
                        var sharedPrograms = Environment.GetFolderPath(Environment.SpecialFolder.CommonPrograms);
                        var location = new[] { programs, sharedPrograms }.Any(path => path.Length > 0 &&
                            link.StartsWith(Path.TrimEndingDirectorySeparator(path) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                            ? (IntegrationStatusGerman ? "Startmenü" : "Start menu") : "Desktop";
                        lines.Add(location + " — " + name + " — " + IntegrationStatus(string.IsNullOrEmpty(target) ? null : target,
                            IsExplorerRegisteredForViewer(target, current)));
                    }
                    status.Text = lines.Count > 0 ? string.Join(Environment.NewLine, lines) : IntegrationInactive;
                }
                finally { Marshal.ReleaseComObject(shell); }
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or
                InvalidOperationException or TargetInvocationException or MissingMemberException)
            {
                status.Text = error.Message;
            }
        };

        void CreateShortcut(Environment.SpecialFolder folder)
        {
            try
            {
                var executable = Environment.ProcessPath;
                if (executable == null || !File.Exists(executable) ||
                    string.Equals(Path.GetFileName(executable), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
                    throw new IOException(_text.LinuxShortcutNoExecutable);
                var directory = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.Create);
                if (string.IsNullOrEmpty(directory))
                    throw new IOException(folder == Environment.SpecialFolder.DesktopDirectory ? _text.LinuxShortcutNoDesktop :
                        IntegrationStatusGerman ? "Kein Startmenü-Ordner eingerichtet." : "No Start menu folder is available.");
                var link = Path.Combine(directory, ViewerBrand.DisplayName + ".lnk");
                var shell = CreateWindowsShortcutShell();
                try { WindowsShortcutTarget(shell, link, executable); }
                finally { Marshal.ReleaseComObject(shell); }
                result.Text = _text.LinuxShortcutCreated + Environment.NewLine + link;
                _refreshShortcutStatus?.Invoke();
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or COMException or
                InvalidOperationException or TargetInvocationException or MissingMemberException)
            {
                result.Text = error.InnerException?.Message ?? error.Message;
            }
        }
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static object CreateWindowsShortcutShell()
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Windows Script Host unavailable.");
        return Activator.CreateInstance(type) ?? throw new InvalidOperationException("Could not start Windows Script Host.");
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? WindowsShortcutTarget(object shell, string path, string? executable = null)
    {
        var shortcut = shell.GetType().InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, [path])!;
        try
        {
            var type = shortcut.GetType();
            if (executable == null)
                return type.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null) as string;
            type.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, [executable]);
            type.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, [Path.GetDirectoryName(executable)!]);
            type.InvokeMember("Arguments", BindingFlags.SetProperty, null, shortcut, [""]);
            type.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, [executable + ",0"]);
            type.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
            return executable;
        }
        finally { Marshal.ReleaseComObject(shortcut); }
    }

    private void AddMacApplicationStatus()
    {
        var group = ProgramGroup(_text.LinuxShortcuts);
        ProgramLabel(group, IntegrationStatusGerman ? "macOS-App-Bundle" : "macOS app bundle");
        var status = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        group.Children.Add(status);
        _refreshShortcutStatus = () =>
        {
            var current = AvaloniaAppUpdater.GetRunningMacBundle();
            var names = new[] { "NxFileViewerFork.app", "NxFileViewer Fork Avalonia.app", ViewerBrand.DisplayName + ".app" };
            var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var otherBundles = new[] { "/Applications", Path.Combine(home, "Applications") }
                .SelectMany(directory => names.Select(name => Path.Combine(directory, name)))
                .Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists)
                .Where(path => !string.Equals(path, current, StringComparison.OrdinalIgnoreCase));
            status.Text = string.Join(Environment.NewLine, new[] { IntegrationStatus(current, true) }
                .Concat(otherBundles.Select(path => IntegrationStatus(path, false))));
        };
    }
}
