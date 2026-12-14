using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace Emignatik.NxFileViewer.Services.Mtp;

internal sealed class LibMtpBackend : IMtpBackend
{
    private const string Library = "nxfileviewer-libmtp";
    private const uint RootObject = uint.MaxValue;
    private const int NoDeviceAttached = 5;
    private const int FolderType = 0;
    private static readonly object Gate = new();
    private static bool _initialized;
    private readonly Dictionary<string, MtpEntry> _entries = new(StringComparer.Ordinal);

    static LibMtpBackend()
    {
        NativeLibrary.SetDllImportResolver(typeof(LibMtpBackend).Assembly, (name, _, _) =>
        {
            if (name != Library) return IntPtr.Zero;
            string[] candidates = OperatingSystem.IsMacOS()
                ? ["/opt/homebrew/opt/libmtp/lib/libmtp.dylib", "/usr/local/opt/libmtp/lib/libmtp.dylib", "libmtp.dylib"]
                : ["libmtp.so.9", "libmtp.so"];
            foreach (var candidate in candidates)
                if (NativeLibrary.TryLoad(candidate, out var library)) return library;
            throw new IOException("USB MTP requires libmtp (Linux: libmtp9/libmtp, macOS: brew install libmtp).");
        });
    }

    public IReadOnlyList<MtpEntry> List(string? path)
    {
        lock (Gate)
        {
            if (path == null)
            {
                return WithDevices(devices =>
                {
                    _entries.Clear();
                    var entries = new List<MtpEntry>(devices.Count);
                    foreach (var (raw, _) in devices)
                    {
                        var name = Marshal.PtrToStringUTF8(raw.Entry.Product) ?? "MTP";
                        var entry = new MtpEntry(name, DeviceKey(raw), true, true);
                        _entries[entry.Path] = entry;
                        entries.Add(entry);
                    }
                    return entries;
                });
            }
            return WithDevice(path, (device, id) =>
            {
                var entries = new List<MtpEntry>();
                var file = GetFilesAndFolders(device, 0, id);
                try
                {
                    if (GetErrorStack(device) != IntPtr.Zero)
                        throw new IOException("Could not read the MTP folder.");
                    while (file != IntPtr.Zero)
                    {
                        var metadata = Marshal.PtrToStructure<FileMetadata>(file);
                        var name = Marshal.PtrToStringUTF8(metadata.Name);
                        if (!string.IsNullOrEmpty(name))
                        {
                            var entry = new MtpEntry(name, path + "/" + metadata.Id, metadata.Type == FolderType);
                            _entries[entry.Path] = entry;
                            entries.Add(entry);
                        }
                        var current = file;
                        file = metadata.Next;
                        DestroyFile(current);
                    }
                    return entries;
                }
                finally
                {
                    while (file != IntPtr.Zero)
                    {
                        var current = file;
                        file = Marshal.PtrToStructure<FileMetadata>(file).Next;
                        DestroyFile(current);
                    }
                }
            });
        }
    }

    public MtpEntry? Parent(string path)
    {
        var index = path.LastIndexOf('/');
        lock (Gate) return index < 0 ? null : _entries.GetValueOrDefault(path[..index]);
    }

    public Stream OpenRead(string path) => throw new NotSupportedException("Use the local cache to open files with libmtp.");

    internal void Download(string path, FileStream output, Action<long, long> progress, CancellationToken token)
    {
        lock (Gate)
        {
            token.ThrowIfCancellationRequested();
            WithDevice(path, (device, id) =>
            {
                var metadata = GetFileMetadata(device, id);
                if (metadata == IntPtr.Zero) throw new IOException("MTP file is no longer available.");
                long size;
                try { size = checked((long)Marshal.PtrToStructure<FileMetadata>(metadata).Size); }
                finally { DestroyFile(metadata); }
                var progressClock = System.Diagnostics.Stopwatch.StartNew();
                var descriptor = output.SafeFileHandle;
                var status = DownloadFile(device, id, descriptor, (sent, _, _) =>
                {
                    if (token.IsCancellationRequested) return 1;
                    if (progressClock.ElapsedMilliseconds >= 200)
                    {
                        progress((long)Math.Min(sent, (ulong)size), size);
                        progressClock.Restart();
                    }
                    return 0;
                }, IntPtr.Zero);
                token.ThrowIfCancellationRequested();
                if (status != 0 || RandomAccess.GetLength(descriptor) != size)
                    throw new IOException("Incomplete MTP transfer.");
                progress(size, size);
                return true;
            });
        }
    }

    private static T WithDevice<T>(string path, Func<IntPtr, uint, T> action)
    {
        var parts = path.Split('/');
        if (parts.Length > 1 && !uint.TryParse(parts[^1], out _))
            throw new ArgumentException("Invalid MTP path.", nameof(path));
        var id = parts.Length == 1 ? RootObject : uint.Parse(parts[^1]);
        return WithDevices(devices =>
        {
            foreach (var (raw, pointer) in devices)
            {
                if (DeviceKey(raw) != parts[0]) continue;
                var device = OpenRawDevice(pointer);
                if (device == IntPtr.Zero)
                    throw new IOException("Cannot open the USB MTP device. Check USB permissions and close other MTP clients.");
                try { return action(device, id); }
                finally { ReleaseDevice(device); }
            }
            throw new IOException("The USB MTP device is no longer connected.");
        });
    }

    private static string DeviceKey(RawDevice device) =>
        $"{device.Bus}:{device.Address}:{device.Entry.VendorId}:{device.Entry.ProductId}";

    private static T WithDevices<T>(Func<List<(RawDevice Device, IntPtr Pointer)>, T> action)
    {
        if (IntPtr.Size != 8) throw new PlatformNotSupportedException("USB MTP with libmtp requires a 64-bit build.");
        if (!_initialized)
        {
            Initialize();
            _initialized = true;
        }
        var code = DetectRawDevices(out var rawDevices, out var count);
        try
        {
            var devices = new List<(RawDevice, IntPtr)>();
            if (code == NoDeviceAttached) return action(devices);
            if (code != 0) throw new IOException($"Could not discover USB MTP devices (libmtp {code}).");
            for (var index = 0; index < count; index++)
            {
                var entry = rawDevices + index * Marshal.SizeOf<RawDevice>();
                devices.Add((Marshal.PtrToStructure<RawDevice>(entry), entry));
            }
            return action(devices);
        }
        finally { Free(rawDevices); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceEntry
    {
        public IntPtr Vendor;
        public ushort VendorId;
        public IntPtr Product;
        public ushort ProductId;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawDevice
    {
        public DeviceEntry Entry;
        public uint Bus;
        public byte Address;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct FileMetadata
    {
        public uint Id;
        public uint Parent;
        public uint Storage;
        public IntPtr Name;
        public ulong Size;
        public long Modified;
        public int Type;
        public IntPtr Next;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int TransferProgress(ulong sent, ulong total, IntPtr data);

    [DllImport(Library, EntryPoint = "LIBMTP_Init")]
    private static extern void Initialize();
    [DllImport(Library, EntryPoint = "LIBMTP_Detect_Raw_Devices")]
    private static extern int DetectRawDevices(out IntPtr devices, out int count);
    [DllImport(Library, EntryPoint = "LIBMTP_Open_Raw_Device_Uncached")]
    private static extern IntPtr OpenRawDevice(IntPtr device);
    [DllImport(Library, EntryPoint = "LIBMTP_Release_Device")]
    private static extern void ReleaseDevice(IntPtr device);
    [DllImport(Library, EntryPoint = "LIBMTP_Get_Files_And_Folders")]
    private static extern IntPtr GetFilesAndFolders(IntPtr device, uint storage, uint parent);
    [DllImport(Library, EntryPoint = "LIBMTP_Get_Filemetadata")]
    private static extern IntPtr GetFileMetadata(IntPtr device, uint id);
    [DllImport(Library, EntryPoint = "LIBMTP_destroy_file_t")]
    private static extern void DestroyFile(IntPtr file);
    [DllImport(Library, EntryPoint = "LIBMTP_Get_Errorstack")]
    private static extern IntPtr GetErrorStack(IntPtr device);
    [DllImport(Library, EntryPoint = "LIBMTP_Get_File_To_File_Descriptor")]
    private static extern int DownloadFile(IntPtr device, uint id, SafeFileHandle descriptor, TransferProgress callback, IntPtr data);
    [DllImport("libc", EntryPoint = "free")]
    private static extern void Free(IntPtr pointer);
}
