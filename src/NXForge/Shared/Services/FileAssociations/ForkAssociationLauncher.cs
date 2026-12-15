using System;
using System.IO;
namespace Emignatik.NxFileViewer.Services.FileAssociations;

public static class ForkAssociationLauncher
{
    public const string FileName = "NxFileViewerFork.Open.exe";
    public static string PathFor(string executable) => Path.Combine(Path.GetDirectoryName(Path.GetFullPath(executable))!, FileName);
    public static byte[] Payload() {
        using var stream = typeof(ForkAssociationLauncher).Assembly.GetManifestResourceStream("Viewer.AssociationLauncher")
            ?? throw new InvalidOperationException("Embedded association launcher missing.");
        using var bytes = new MemoryStream(); stream.CopyTo(bytes); return bytes.ToArray();
    }
    private static string ReferencePath(string launcher) =>
        Path.Combine(Path.GetDirectoryName(launcher)!, "NxFileViewerFork.Open.target");

    internal static bool PointsTo(string? command, string executable)
    {
        var launcher = PathFor(executable);
        if (!string.Equals(command, ForkFileAssociations.OpenCommand(launcher), StringComparison.OrdinalIgnoreCase) &&
            !string.Equals(command, "\"" + launcher + "\" \"%L\"", StringComparison.OrdinalIgnoreCase)) return false;
        var reference = ReferencePath(launcher);
        return File.Exists(reference) && string.Equals(File.ReadAllText(reference).Trim(),
            Path.GetFileName(executable), StringComparison.OrdinalIgnoreCase);
    }

    internal static void RemoveIfOwned(string executable)
    {
        var launcher = PathFor(executable);
        var reference = ReferencePath(launcher);
        if (!File.Exists(reference) || (File.GetAttributes(reference) & FileAttributes.ReparsePoint) != 0 ||
            new FileInfo(reference).Length > 1024 ||
            !string.Equals(File.ReadAllText(reference).Trim(), Path.GetFileName(executable), StringComparison.OrdinalIgnoreCase))
            return;

        if (File.Exists(launcher))
        {
            var original = Payload();
            if ((File.GetAttributes(launcher) & FileAttributes.ReparsePoint) != 0 ||
                new FileInfo(launcher).Length != original.Length ||
                !File.ReadAllBytes(launcher).AsSpan().SequenceEqual(original))
                return;
            File.Delete(launcher);
        }
        File.Delete(reference);
    }
}
