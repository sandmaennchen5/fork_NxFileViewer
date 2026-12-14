using System;
using System.Collections.Generic;
using System.IO;

namespace NxFileViewer.Avalonia;

internal static class LinuxDesktopLauncher
{
    internal static string Create(string executable, string dataHome, string directory, bool appImage,
        IEnumerable<string>? mimeTypes = null)
    {
        if (!Path.IsPathFullyQualified(executable) || !File.Exists(executable))
            throw new FileNotFoundException("The application executable could not be located.", executable);
        var icon = Path.Combine(Path.GetDirectoryName(executable)!, "nxfv-icon.png");
        if (appImage || !File.Exists(icon)) icon = InstallIcon(dataHome);

        var launcher = Path.Combine(Directory.CreateDirectory(directory).FullName, DesktopFile);
        if (mimeTypes == null && File.Exists(launcher))
            mimeTypes = Array.FindAll(File.ReadAllLines(launcher), line => line.StartsWith("MimeType=", StringComparison.Ordinal))
                is [var registered] ? registered[9..].Split(';', StringSplitOptions.RemoveEmptyEntries) : null;
        var contents = $"[Desktop Entry]\nType=Application\nName={EscapeValue(ViewerBrand.DisplayName)}\n" +
            $"Exec={ExecutableCommand(executable)}\nIcon={EscapeValue(icon)}\nStartupWMClass={LauncherName}\nTerminal=false\nCategories=Utility;\n";
        if (mimeTypes != null)
            contents += "MimeType=" + string.Join(';', mimeTypes) + ";\n";
        WriteAtomically(launcher, output =>
        {
            var bytes = System.Text.Encoding.UTF8.GetBytes(contents);
            output.Write(bytes);
            if (OperatingSystem.IsLinux())
                File.SetUnixFileMode(output.Name, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        });
        return launcher;
    }

    internal static string InstallIcon(string dataHome)
    {
        var iconDirectory = Directory.CreateDirectory(Path.Combine(dataHome, "icons")).FullName;
        var icon = Path.Combine(iconDirectory, LauncherName + ".png");
        using var resource = typeof(LinuxDesktopLauncher).Assembly.GetManifestResourceStream("Viewer.LinuxLauncherIcon")
            ?? throw new InvalidOperationException("The application icon is missing.");
        using var buffer = new MemoryStream();
        resource.CopyTo(buffer);
        var bytes = buffer.ToArray();
        if (!File.Exists(icon) || !bytes.AsSpan().SequenceEqual(File.ReadAllBytes(icon)))
            WriteAtomically(icon, output => output.Write(bytes));
        return icon;
    }

    internal const string LauncherName = "NXForge";
    internal const string DesktopFile = LauncherName + ".desktop";
    internal static readonly string[] LegacyDesktopFiles = ["NxFileViewerFork.desktop", "NxFileViewerFork.AppImage.desktop", "nxfileviewerfork.desktop", "NxFileViewer.desktop", "NxFileViewer Fork.desktop"];

    internal static string ExecutableCommand(string executable) => QuoteExecutable(executable) + " %F";

    internal static string QuoteExecutable(string executable)
    {
        var command = executable.Replace("\\", "\\\\").Replace("\"", "\\\"")
            .Replace(((char)96).ToString(), "\\" + (char)96).Replace("$", "\\$").Replace("%", "%%");
        return $"\"{EscapeValue(command)}\"";
    }

    internal static string EscapeValue(string value) =>
        value.Replace("\\", "\\\\").Replace("\n", "\\n").Replace("\r", "\\r").Replace("\t", "\\t");

    private static void WriteAtomically(string path, Action<FileStream> write)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write)) write(output);
            File.Move(temporary, path, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }
}
