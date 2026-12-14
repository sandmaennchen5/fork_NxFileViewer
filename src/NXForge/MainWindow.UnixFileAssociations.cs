using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Avalonia.Controls;
using Avalonia.Media;
using Emignatik.NxFileViewer.Services.FileAssociations;
using NxFileViewer.Avalonia.Updates;

namespace NxFileViewer.Avalonia;

public partial class MainWindow
{
    private SelectableTextBlock? _unixAssociationActivity;
    private CancellationTokenSource? _unixAssociationRefresh;

    private void AddUnixFileAssociationStatus()
    {
        var group = ProgramGroup(_text.Associations_UnixTitle);
        _unixAssociationActivity = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        group.Children.Add(_unixAssociationActivity);
        var setDefault = new Button
        {
            Content = _text.Associations_SetDefault,
            IsEnabled = !OperatingSystem.IsMacOS() || AvaloniaAppUpdater.GetRunningMacBundle() != null
        };
        var remove = new Button { Content = _text.Associations_Remove };
        var actions = new WrapPanel { IsEnabled = setDefault.IsEnabled, Children = { setDefault, remove } };
        setDefault.IsEnabled = true;
        var result = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        group.Children.Add(actions);
        group.Children.Add(result);
        if (!actions.IsEnabled)
            result.Text = _text.Associations_RunAppBundle;
        setDefault.Click += async (_, _) => await ChangeAssociationsAsync(false);
        remove.Click += async (_, _) => await ChangeAssociationsAsync(true);
        async Task ChangeAssociationsAsync(bool removing)
        {
            actions.IsEnabled = false;
            result.Text = "";
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            try
            {
                if (OperatingSystem.IsMacOS())
                {
                    if (removing)
                    {
                        var unresolved = await Task.Run(MacFileAssociationRegistration.Restore, timeout.Token);
                        if (unresolved.Length > 0)
                            result.Text = string.Format(_text.Associations_MacNoPreviousDefaults, string.Join(" ", unresolved));
                    }
                    else await Task.Run(MacFileAssociationRegistration.Register, timeout.Token);
                }
                else if (removing) await RemoveLinuxFileAssociationsAsync(timeout.Token);
                else await RegisterLinuxFileAssociationsAsync(timeout.Token);
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or
                InvalidOperationException or OperationCanceledException or System.Xml.XmlException or
                DllNotFoundException or EntryPointNotFoundException or JsonException)
            {
                result.Text = error is OperationCanceledException
                    ? (_text.Associations_ChangeTimedOut)
                    : error.Message;
            }
            finally
            {
                actions.IsEnabled = true;
                if (!_closed) RefreshProgramIntegrations();
            }
        }
    }

    private async Task RefreshUnixFileAssociationsAsync(SelectableTextBlock activity)
    {
        _unixAssociationRefresh?.Cancel();
        using var refresh = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        _unixAssociationRefresh = refresh;
        activity.Text = _text.Associations_CheckingDefaults;
        try
        {
            var handlers = await (OperatingSystem.IsMacOS()
                ? ReadMacFileAssociationsAsync(refresh.Token)
                : ReadLinuxFileAssociationsAsync(refresh.Token));
            if (_closed || _unixAssociationActivity != activity || _unixAssociationRefresh != refresh) return;
            activity.Text = FormatAssociationStatus(ForkFileAssociations.Extensions.Select(extension =>
            {
                var (target, current) = handlers[extension];
                return (extension, target, current);
            }));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or Win32Exception or
            JsonException or InvalidOperationException or OperationCanceledException)
        {
            if (!_closed && _unixAssociationActivity == activity && _unixAssociationRefresh == refresh)
                activity.Text = _text.Associations_DefaultsUnknown;
        }
        finally
        {
            if (_unixAssociationRefresh == refresh) _unixAssociationRefresh = null;
        }
    }

    private static async Task<Dictionary<string, (string? Target, bool Current)>> ReadMacFileAssociationsAsync(CancellationToken token)
    {
        const string script = """
            ObjC.import('AppKit')
            ObjC.import('UniformTypeIdentifiers')
            function run(extensions) {
                const result = {};
                for (const ext of extensions) {
                    const type = $.UTType.typeWithFilenameExtension(ext);
                    if (type.isNil()) continue;
                    const app = $.NSWorkspace.sharedWorkspace.URLForApplicationToOpenContentType(type);
                    if (!app.isNil()) result['.' + ext] = ObjC.unwrap(app.URLByResolvingSymlinksInPath.path);
                }
                return JSON.stringify(result);
            }
            """;
        var args = new[] { "-l", "JavaScript", "-e", script }
            .Concat(ForkFileAssociations.Extensions.Select(extension => extension[1..]));
        var output = await ReadAssociationCommandAsync("/usr/bin/osascript", args, token);
        var apps = JsonSerializer.Deserialize<Dictionary<string, string>>(output) ?? [];
        var bundle = AvaloniaAppUpdater.GetRunningMacBundle();
        if (bundle != null)
            bundle = new DirectoryInfo(bundle).ResolveLinkTarget(true)?.FullName ?? bundle;
        return ForkFileAssociations.Extensions.ToDictionary(extension => extension, extension =>
        {
            var app = apps.GetValueOrDefault(extension);
            return (app, app != null && string.Equals(app, bundle, StringComparison.Ordinal));
        });
    }

    private static async Task<Dictionary<string, (string? Target, bool Current)>> ReadLinuxFileAssociationsAsync(CancellationToken token)
    {
        var current = AvaloniaAppUpdater.GetRunningAppImage() ?? Environment.ProcessPath;
        var dataHome = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        var dataDirectories = LinuxAssociationDataDirectories(dataHome);
        var results = new Dictionary<string, (string?, bool)>();
        var handlersByMime = new Dictionary<string, (string?, bool)>();
        var temporary = Directory.CreateTempSubdirectory("nxfv-associations-");
        try
        {
            foreach (var extension in ForkFileAssociations.Extensions)
            {
                var probe = Path.Combine(temporary.FullName, "probe" + extension);
                await File.WriteAllBytesAsync(probe, new byte[] { 0, 1, 2, 3 }, token);
                var mime = await ReadAssociationCommandAsync("xdg-mime", ["query", "filetype", probe], token);
                if (mime is "" or "application/octet-stream" or "application/x-zerosize" or "text/plain")
                {
                    mime = FindRegisteredLinuxMimeType(extension, dataDirectories);
                    if (mime == "")
                    {
                        results[extension] = (null, false);
                        continue;
                    }
                }
                if (!handlersByMime.TryGetValue(mime, out var handler))
                {
                    var desktopId = await ReadAssociationCommandAsync("xdg-mime", ["query", "default", mime], token);
                    handler = ReadLinuxDesktopHandler(desktopId, dataDirectories, current);
                    handlersByMime[mime] = handler;
                }
                results[extension] = handler;
            }
        }
        finally
        {
            foreach (var extension in ForkFileAssociations.Extensions)
                File.Delete(Path.Combine(temporary.FullName, "probe" + extension));
            temporary.Delete();
        }
        return results;
    }

    internal static string[] LinuxAssociationDataDirectories(string dataHome)
    {
        var systemData = Environment.GetEnvironmentVariable("XDG_DATA_DIRS");
        return new[] { dataHome }.Concat(
            (string.IsNullOrEmpty(systemData) ? "/usr/local/share:/usr/share" : systemData).Split(':'))
            .Where(Path.IsPathFullyQualified).Distinct().ToArray();
    }

    private static async Task RemoveLinuxFileAssociationsAsync(CancellationToken token)
    {
        var configHome = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        var applications = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify), "applications");
        var ids = new[] { LinuxDesktopLauncher.DesktopFile }.Concat(LinuxDesktopLauncher.LegacyDesktopFiles).ToArray();
        foreach (var directory in new[] { configHome, applications }.Where(Path.IsPathFullyQualified).Distinct())
        {
            if (!Directory.Exists(directory)) continue;
            foreach (var file in Directory.EnumerateFiles(directory, "*mimeapps.list")
                .Where(path => Path.GetFileName(path) == "mimeapps.list" || path.EndsWith("-mimeapps.list", StringComparison.Ordinal))
                .Append(Path.Combine(directory, "defaults.list")))
                await RewriteLinuxAssociationFileAsync(file, text => RemoveLinuxDefaultEntries(text, ids), token);
        }
        foreach (var id in ids)
            await RewriteLinuxAssociationFileAsync(Path.Combine(applications, id),
                text => Regex.Replace(text, @"^MimeType=[^\r\n]*(?:\r?\n|$)", "", RegexOptions.Multiline), token);
        if (Directory.Exists(applications))
        {
            try { await ReadAssociationCommandAsync("update-desktop-database", [applications], token); }
            catch (Win32Exception error) when (error.NativeErrorCode == 2) { }
        }
    }

    internal static string RemoveLinuxDefaultEntries(string text, string[] ids)
    {
        var associations = false;
        return Regex.Replace(text, @"[^\r\n]+(?:\r?\n|$)", match =>
        {
            var line = match.Value.Trim();
            if (line.StartsWith('['))
                associations = line is "[Default Applications]" or "[Added Associations]";
            var equals = line.IndexOf('=');
            if (!associations || equals <= 0 || line.StartsWith('#') || line.StartsWith(';')) return match.Value;
            var entries = line[(equals + 1)..].Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var remaining = entries.Where(entry => !ids.Contains(entry, StringComparer.Ordinal)).ToArray();
            if (remaining.Length == entries.Length) return match.Value;
            if (remaining.Length == 0) return "";
            var newline = match.Value.EndsWith("\r\n", StringComparison.Ordinal) ? "\r\n" :
                match.Value.EndsWith('\n') ? "\n" : "";
            return line[..(equals + 1)] + string.Join(';', remaining) + ";" + newline;
        });
    }

    private static async Task RewriteLinuxAssociationFileAsync(string path, Func<string, string> edit, CancellationToken token)
    {
        if (!File.Exists(path)) return;
        var original = await File.ReadAllTextAsync(path, token);
        var updated = edit(original);
        if (original == updated) return;
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            await File.WriteAllTextAsync(temporary, updated, token);
            if (OperatingSystem.IsLinux()) File.SetUnixFileMode(temporary, File.GetUnixFileMode(path));
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    private async Task RegisterLinuxFileAssociationsAsync(CancellationToken token)
    {
        var image = AvaloniaAppUpdater.GetRunningAppImage();
        var executable = image ?? Environment.ProcessPath ?? throw new IOException(_text.Associations_ExecutableUnavailable);
        if (image == null && Path.GetFileName(executable) == "dotnet")
            throw new IOException(_text.Associations_RunPublishedApp);
        var dataHome = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
            Environment.SpecialFolderOption.DoNotVerify);
        var dataDirectories = LinuxAssociationDataDirectories(dataHome);
        var mimeRoot = Path.Combine(dataHome, "mime");
        XNamespace mimeNamespace = "http://www.freedesktop.org/standards/shared-mime-info";
        var definitions = new XElement(mimeNamespace + "mime-info");
        var mimeTypes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var extension in ForkFileAssociations.Extensions)
        {
            var own = "application/x-nxfileviewer-" + extension[1..];
            var existing = FindRegisteredLinuxMimeType(extension, dataDirectories);
            if (existing == "" || existing == own)
                definitions.Add(new XElement(mimeNamespace + "mime-type", new XAttribute("type", own),
                    new XElement(mimeNamespace + "comment", extension[1..].ToUpperInvariant() + " file"),
                    new XElement(mimeNamespace + "glob", new XAttribute("pattern", "*" + extension))));
            var mime = existing == "" ? own : existing;
            mimeTypes.Add(mime);
            InstallLinuxFileTypeIcon(dataHome, extension, mime);
        }
        if (definitions.HasElements)
        {
            var packages = Directory.CreateDirectory(Path.Combine(mimeRoot, "packages")).FullName;
            using (var stream = new MemoryStream())
            {
                new XDocument(definitions).Save(stream);
                await File.WriteAllBytesAsync(Path.Combine(packages, "nxfileviewer.xml"), stream.ToArray(), token);
            }
            await ReadAssociationCommandAsync("update-mime-database", [mimeRoot], token);
        }
        RefreshLinuxFileTypeIcons(dataHome);
        var applications = Path.Combine(dataHome, "applications");
        var entry = LinuxDesktopLauncher.Create(executable, dataHome, applications, image != null, mimeTypes);
        try { await ReadAssociationCommandAsync("update-desktop-database", [applications], token); }
        catch (Win32Exception error) when (error.NativeErrorCode == 2) { }
        await ReadAssociationCommandAsync("xdg-mime", new[] { "default", Path.GetFileName(entry) }.Concat(mimeTypes), token);
    }

    internal static bool InstallLinuxFileTypeIcon(string dataHome, string extension, string mime) =>
        ForkFileAssociations.InstallTypeIcon(extension, "png",
            Path.Combine(dataHome, "icons", "hicolor", "256x256", "mimetypes", mime.Replace('/', '-') + ".png"));

    internal static void RefreshLinuxFileTypeIcons(string dataHome)
    {
        var theme = Path.Combine(dataHome, "icons", "hicolor");
        if (!Directory.Exists(theme)) return;
        if (File.Exists(Path.Combine(theme, "icon-theme.cache")))
            File.Delete(Path.Combine(theme, "icon-theme.cache"));
        Directory.SetLastWriteTimeUtc(theme, DateTime.UtcNow);
    }

    internal static string FindRegisteredLinuxMimeType(string extension, IEnumerable<string> dataDirectories)
    {
        var highestWeight = -1;
        var mime = "";
        foreach (var directory in dataDirectories)
        {
            var globs = Path.Combine(directory, "mime", "globs2");
            if (!File.Exists(globs)) continue;
            foreach (var line in File.ReadLines(globs))
            {
                var fields = line.Split(':', 4);
                if (fields.Length < 3 || fields[2] != "*" + extension || fields[1] is "application/octet-stream" or "text/plain" ||
                    !int.TryParse(fields[0], out var weight) || weight <= highestWeight) continue;
                highestWeight = weight;
                mime = fields[1];
            }
        }
        return mime;
    }

    private static (string? Target, bool Current) ReadLinuxDesktopHandler(string id, IEnumerable<string> dataDirectories, string? current)
    {
        if (id.Length == 0) return (null, false);
        if (Path.GetFileName(id) != id || !id.EndsWith(".desktop", StringComparison.Ordinal)) return (id, false);
        foreach (var directory in dataDirectories)
        {
            var root = Path.Combine(directory, "applications");
            var entry = Path.Combine(root, id);
            if (!File.Exists(entry))
            {
                if (!id.Contains('-') || !Directory.Exists(root)) continue;
                var nested = Directory.EnumerateFiles(root, "*.desktop", new EnumerationOptions
                    { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint })
                    .FirstOrDefault(path => Path.GetRelativePath(root, path).Replace('/', '-') == id);
                if (nested == null) continue;
                entry = nested;
            }
            var fields = File.ReadLines(entry).SkipWhile(line => line.Trim() != "[Desktop Entry]").Skip(1)
                .TakeWhile(line => !line.TrimStart().StartsWith('[')).ToArray();
            var name = fields.FirstOrDefault(line => line.StartsWith("Name=", StringComparison.Ordinal))?[5..] ?? id;
            var command = fields.FirstOrDefault(line => line.StartsWith("Exec=", StringComparison.Ordinal))?[5..];
            var executable = command?.StartsWith('"') == true ? ReadQuotedExecutable(command) : command?.Split(' ', 2)[0];
            var currentCommand = current == null ? null : LinuxDesktopLauncher.QuoteExecutable(current);
            var currentApp = current != null && (string.Equals(executable, current, StringComparison.Ordinal) ||
                command == currentCommand || command?.StartsWith(currentCommand + " ", StringComparison.Ordinal) == true);
            return (name + " (" + (currentApp ? current : command ?? entry) + ")", currentApp);
        }
        return (id, false);
    }

    private static async Task<string> ReadAssociationCommandAsync(string executable, IEnumerable<string> arguments, CancellationToken token)
    {
        var start = new ProcessStartInfo(executable) { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true };
        foreach (var argument in arguments) start.ArgumentList.Add(argument);
        using var process = Process.Start(start) ?? throw new IOException("Could not start " + executable);
        try
        {
            var output = process.StandardOutput.ReadToEndAsync(token);
            var error = process.StandardError.ReadToEndAsync(token);
            await process.WaitForExitAsync(token);
            if (process.ExitCode != 0) throw new IOException(await error);
            return (await output).Trim();
        }
        finally
        {
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
            }
        }
    }
}
