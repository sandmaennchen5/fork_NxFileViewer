using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;

namespace NxFileViewer.Avalonia;

public partial class MainWindow
{
    private void AddLinuxShortcutSettings()
    {
        var group = ProgramGroup(_text.LinuxShortcuts);
        var status = new TextBlock { TextWrapping = TextWrapping.Wrap };
        var activity = new SelectableTextBlock { TextWrapping = TextWrapping.Wrap };
        var menu = new Button
        {
            Content = _text.LinuxShortcutMenu,
            Margin = new Thickness(0, 0, 8, 4)
        };
        var desktop = new Button { Content = _text.LinuxShortcutDesktop };
        menu.Click += (_, _) => CreateShortcut(false);
        desktop.Click += (_, _) => CreateShortcut(true);
        group.Children.Add(new WrapPanel { Children = { menu, desktop } });
        group.Children.Add(activity);
        group.Children.Add(status);
        _refreshShortcutStatus = () =>
        {
            try
            {
                var executable = ViewerDataDirectory.IsAppImage ? Environment.GetEnvironmentVariable("APPIMAGE") : Environment.ProcessPath;
                activity.Text = string.Join(Environment.NewLine, new[] { false, true }.Select(onDesktop =>
                {
                    var directory = ShortcutDirectory(onDesktop);
                    var label = onDesktop ? _text.Integration_Desktop : _text.Integration_ApplicationMenu;
                    if (directory == null) return label + " — " + _text.LinuxShortcutNoDesktop;
                    var active = new[] { LinuxDesktopLauncher.DesktopFile }.Concat(LinuxDesktopLauncher.LegacyDesktopFiles)
                        .Select(id => Path.Combine(directory, id)).Where(File.Exists)
                        .Where(path => !File.ReadLines(path).Contains("NoDisplay=true", StringComparer.Ordinal)).Select(path =>
                        {
                            var command = File.ReadLines(path).FirstOrDefault(line => line.StartsWith("Exec=", StringComparison.Ordinal));
                            return IntegrationStatus(command?[5..] ?? path,
                                executable != null && command == "Exec=" + LinuxDesktopLauncher.ExecutableCommand(executable));
                        }).ToArray();
                    return label + Environment.NewLine + (active.Length == 0 ? IntegrationInactive : string.Join(Environment.NewLine, active));
                }));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or ArgumentException)
            {
                activity.Text = error.Message;
            }
        };

        void CreateShortcut(bool onDesktop)
        {
            try
            {
                var appImage = ViewerDataDirectory.IsAppImage;
                var executable = (appImage ? Environment.GetEnvironmentVariable("APPIMAGE") : Environment.ProcessPath)
                    ?? throw new IOException(_text.LinuxShortcutNoExecutable);
                var dataHome = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                    Environment.SpecialFolderOption.DoNotVerify);
                var directory = ShortcutDirectory(onDesktop) ?? throw new IOException(_text.LinuxShortcutNoDesktop);
                var launcher = LinuxDesktopLauncher.Create(executable, dataHome, directory, appImage);
                _refreshShortcutStatus?.Invoke();
                status.Text = _text.LinuxShortcutCreated + Environment.NewLine + launcher;
                if (onDesktop)
                    status.Text += Environment.NewLine + _text.LinuxShortcutAllow;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
            {
                status.Text = error.Message;
            }
        }
    }

    private static string? ShortcutDirectory(bool onDesktop)
    {
        if (!onDesktop)
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData,
                Environment.SpecialFolderOption.DoNotVerify), "applications");
        var path = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolderOption.DoNotVerify);
        return string.IsNullOrEmpty(path) || Path.TrimEndingDirectorySeparator(path) ==
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile) ? null : path;
    }
}
