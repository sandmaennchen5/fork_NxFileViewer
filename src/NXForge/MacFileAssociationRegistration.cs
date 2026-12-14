using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Emignatik.NxFileViewer.Services.FileAssociations;
using Emignatik.NxFileViewer.Services.Updates;
using NxFileViewer.Avalonia.Updates;

namespace NxFileViewer.Avalonia;

internal static class MacFileAssociationRegistration
{
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string CoreServices = "/System/Library/Frameworks/CoreServices.framework/CoreServices";
    private const uint Utf8 = 0x08000100;
    private static string PreviousDefaultsPath => Path.Combine(ViewerDataDirectory.Root, "macos-file-associations.json");

    internal static Dictionary<string, (string? Target, bool Current)> ReadStatus()
    {
        var bundle = AvaloniaAppUpdater.GetRunningMacBundle();
        var bundleId = bundle == null ? null : ReadBundle(requireDocumentTypes: false).Id;
        var result = new Dictionary<string, (string?, bool)>(StringComparer.Ordinal);
        foreach (var group in ReadDocumentTypes().GroupBy(item => item.Extension))
        {
            var handler = group.Select(item => ReadDefault(item.Type)).FirstOrDefault(id => id != null);
            var current = handler != null && string.Equals(handler, bundleId, StringComparison.OrdinalIgnoreCase);
            result[group.Key] = (current ? bundle : handler, current);
        }
        return result;
    }

    internal static void Register()
    {
        var (bundle, bundleId) = ReadBundle();
        RegisterApplication(bundle);

        var types = ReadDocumentTypes();
        var saved = ReadPreviousDefaults();
        var changes = types.Where(item =>
        {
            var previous = ReadDefault(item.Type);
            if (string.Equals(previous, bundleId, StringComparison.OrdinalIgnoreCase)) return false;
            saved[item.Type] = previous;
            return true;
        }).ToArray();
        if (changes.Length == 0) return;
        PluginVersionStorage.AtomicWrite(PreviousDefaultsPath, saved);
        var failures = new List<string>();
        foreach (var item in changes)
        {
            try { SetDefault(item.Type, bundleId, item.Extension); }
            catch (IOException error) { failures.Add(error.Message); }
        }
        if (failures.Count > 0) throw new IOException(string.Join(Environment.NewLine, failures));
    }

    internal static void RegisterApplication(string bundle)
    {
        var path = Encoding.UTF8.GetBytes(bundle);
        var url = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, path, path.Length, 1);
        if (url == IntPtr.Zero) throw new IOException("Launch Services could not read the app bundle path.");
        try { CheckStatus(LSRegisterURL(url, 1), bundle); }
        finally { CFRelease(url); }
    }

    internal static string[] Restore()
    {
        var (_, bundleId) = ReadBundle();
        var saved = ReadPreviousDefaults();
        var unresolved = new HashSet<string>();
        foreach (var (extension, type) in ReadDocumentTypes())
        {
            if (!string.Equals(ReadDefault(type), bundleId, StringComparison.OrdinalIgnoreCase)) continue;
            if (saved.GetValueOrDefault(type) is not { Length: > 0 } previous)
            {
                unresolved.Add(extension.ToUpperInvariant());
                continue;
            }
            SetDefault(type, previous, extension);
        }
        return unresolved.ToArray();
    }

    internal static void MigrateAliases(string previous, string current, IEnumerable<string> folders, Action<string> report)
    {
        const nuint suitableForAliasFile = 1 << 10;
        var target = CreateFileUrl(current);
        try
        {
            var replacement = CFURLCreateBookmarkData(IntPtr.Zero, target, suitableForAliasFile, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero);
            if (replacement == IntPtr.Zero) throw new IOException("Could not create an alias to " + current);
            try
            {
                foreach (var folder in folders)
                    foreach (var file in Directory.EnumerateFiles(folder))
                    {
                        try { MigrateAlias(file, previous, replacement); }
                        catch (Exception error) when (error is IOException or UnauthorizedAccessException) { report(error.Message); }
                    }
            }
            finally { CFRelease(replacement); }
        }
        finally { CFRelease(target); }
    }

    private static void MigrateAlias(string file, string previous, IntPtr replacement)
    {
        if (new FileInfo(file).LinkTarget != null) return;
        var alias = CreateFileUrl(file);
        try
        {
            var bookmark = CFURLCreateBookmarkDataFromFile(IntPtr.Zero, alias, IntPtr.Zero);
            if (bookmark == IntPtr.Zero) return;
            try
            {
                const nuint noUIOrMounting = (1 << 8) | (1 << 9);
                var resolved = CFURLCreateByResolvingBookmarkData(IntPtr.Zero, bookmark, noUIOrMounting,
                    IntPtr.Zero, IntPtr.Zero, out _, IntPtr.Zero);
                if (resolved == IntPtr.Zero) return;
                try
                {
                    var path = CFURLCopyFileSystemPath(resolved, 0);
                    if (path == IntPtr.Zero) return;
                    try { if (!string.Equals(ReadString(path), previous, StringComparison.Ordinal)) return; }
                    finally { CFRelease(path); }
                }
                finally { CFRelease(resolved); }
                var temporaryName = Path.Combine(Path.GetDirectoryName(file)!, ".nxforge-" + Guid.NewGuid().ToString("N") + ".alias");
                var temporary = CreateFileUrl(temporaryName);
                try
                {
                    if (CFURLWriteBookmarkDataToFile(replacement, temporary, 0, IntPtr.Zero) == 0)
                        throw new IOException("Could not update Finder alias " + file);
                    File.Move(temporaryName, file, overwrite: true);
                }
                finally { CFRelease(temporary); File.Delete(temporaryName); }
            }
            finally { CFRelease(bookmark); }
        }
        finally { CFRelease(alias); }
    }

    private static IntPtr CreateFileUrl(string path)
    {
        var bytes = Encoding.UTF8.GetBytes(path);
        var url = CFURLCreateFromFileSystemRepresentation(IntPtr.Zero, bytes, bytes.Length, Directory.Exists(path) ? (byte)1 : (byte)0);
        return url != IntPtr.Zero ? url : throw new IOException("Could not read the file URL " + path);
    }

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCreateBookmarkData(IntPtr allocator, IntPtr url, nuint options, IntPtr keys, IntPtr relativeTo, IntPtr error);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCreateBookmarkDataFromFile(IntPtr allocator, IntPtr url, IntPtr error);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCreateByResolvingBookmarkData(IntPtr allocator, IntPtr bookmark, nuint options,
        IntPtr relativeTo, IntPtr keys, out byte stale, IntPtr error);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCopyFileSystemPath(IntPtr url, nint pathStyle);

    [DllImport(CoreFoundation)]
    private static extern byte CFURLWriteBookmarkDataToFile(IntPtr bookmark, IntPtr url, nuint options, IntPtr error);

    private static (string Path, string Id) ReadBundle(bool requireDocumentTypes = true)
    {
        var bundle = AvaloniaAppUpdater.GetRunningMacBundle() ?? throw new IOException("Start the .app to change file associations.");
        var entries = XDocument.Load(Path.Combine(bundle, "Contents", "Info.plist")).Root?.Element("dict")?.Elements().ToArray() ?? [];
        var id = entries.SkipWhile(entry => entry.Name != "key" || entry.Value != "CFBundleIdentifier").Skip(1).FirstOrDefault()?.Value;
        if (string.IsNullOrEmpty(id) || requireDocumentTypes && !entries.Any(entry => entry.Name == "key" && entry.Value == "CFBundleDocumentTypes"))
            throw new IOException("This app bundle has no document registration. Use a newly published .app.");
        return (bundle, id);
    }

    private static Dictionary<string, string?> ReadPreviousDefaults()
    {
        var path = PreviousDefaultsPath;
        return File.Exists(path) ? JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(path)) ?? [] : [];
    }

    private static List<(string Extension, string Type)> ReadDocumentTypes()
    {
        var types = new List<(string, string)>();
        var extensionTag = CreateString("public.filename-extension");
        try
        {
            foreach (var extension in ForkFileAssociations.Extensions)
            {
                var type = "io.github.nxfileviewer.document." + extension[1..];
                types.Add((extension, type));
                var filenameExtension = CreateString(extension[1..]);
                try
                {
                    var preferred = UTTypeCreatePreferredIdentifierForTag(extensionTag, filenameExtension, IntPtr.Zero);
                    if (preferred == IntPtr.Zero) continue;
                    try
                    {
                        var preferredType = ReadString(preferred);
                        if (preferredType != type && !preferredType.StartsWith("dyn.", StringComparison.Ordinal) &&
                            !preferredType.StartsWith("public.", StringComparison.Ordinal)) types.Insert(0, (extension, preferredType));
                    }
                    finally { CFRelease(preferred); }
                }
                finally { CFRelease(filenameExtension); }
            }
        }
        finally
        {
            CFRelease(extensionTag);
        }
        return types;
    }

    private static string? ReadDefault(string type)
    {
        var identifier = CreateString(type);
        try
        {
            var handler = LSCopyDefaultRoleHandlerForContentType(identifier, uint.MaxValue);
            if (handler == IntPtr.Zero) return null;
            try { return ReadString(handler); }
            finally { CFRelease(handler); }
        }
        finally { CFRelease(identifier); }
    }

    private static void SetDefault(string type, string bundleId, string extension)
    {
        var identifier = CreateString(type);
        try
        {
            var handler = CreateString(bundleId);
            try { CheckStatus(LSSetDefaultRoleHandlerForContentType(identifier, uint.MaxValue, handler), extension); }
            finally { CFRelease(handler); }
        }
        finally { CFRelease(identifier); }
    }

    private static string ReadString(IntPtr value)
    {
        var buffer = new byte[1024];
        if (CFStringGetCString(value, buffer, buffer.Length, Utf8) == 0)
            throw new IOException("Launch Services returned an invalid identifier.");
        return Encoding.UTF8.GetString(buffer, 0, Array.IndexOf(buffer, (byte)0));
    }

    private static IntPtr CreateString(string value)
    {
        var result = CFStringCreateWithCString(IntPtr.Zero, value, Utf8);
        return result != IntPtr.Zero ? result : throw new IOException("Launch Services could not read " + value);
    }

    private static void CheckStatus(int status, string subject)
    {
        if (status != 0) throw new IOException($"Launch Services could not register {subject} ({status}).");
    }

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFStringCreateWithCString(IntPtr allocator, [MarshalAs(UnmanagedType.LPUTF8Str)] string value, uint encoding);

    [DllImport(CoreFoundation)]
    private static extern IntPtr CFURLCreateFromFileSystemRepresentation(IntPtr allocator, byte[] buffer, nint length, byte isDirectory);

    [DllImport(CoreFoundation)]
    private static extern void CFRelease(IntPtr value);

    [DllImport(CoreFoundation)]
    private static extern byte CFStringGetCString(IntPtr value, [Out] byte[] buffer, nint length, uint encoding);

    [DllImport(CoreServices)]
    private static extern int LSRegisterURL(IntPtr url, byte update);

    [DllImport(CoreServices)]
    private static extern int LSSetDefaultRoleHandlerForContentType(IntPtr contentType, uint roles, IntPtr bundleIdentifier);

    [DllImport(CoreServices)]
    private static extern IntPtr LSCopyDefaultRoleHandlerForContentType(IntPtr contentType, uint roles);

    [DllImport(CoreServices)]
    private static extern IntPtr UTTypeCreatePreferredIdentifierForTag(IntPtr tagClass, IntPtr tag, IntPtr conformingType);
}
