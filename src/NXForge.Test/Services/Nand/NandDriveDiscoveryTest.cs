using System;
using Emignatik.NxFileViewer.Services.Nand;
using Xunit;
namespace Emignatik.NxFileViewer.Test.Services.Nand;
public sealed class NandDriveDiscoveryTest {
    [Fact]
    public void ReadsMacMediaSizeWithoutUsingPartitionOrFilesystemBlockSize() {
        const string plist = """
            <?xml version="1.0" encoding="UTF-8"?>
            <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
            <plist version="1.0"><dict>
              <key>AllocationBlockSize</key><integer>65536</integer>
              <key>TotalSize</key><integer>34359738368</integer>
              <key>DeviceBlockSize</key><integer>4096</integer>
            </dict></plist>
            """;
        Assert.Equal((34359738368L, 4096), NandExplorer.ParseMacDriveGeometry(plist));
    }
    [Fact]
    public void EnumeratesPhysicalDevicesWithoutLettersOrReadProbesAndWithoutIndexLimit() {
        var paths = NandDriveDiscovery.PhysicalPaths(new[] { "PhysicalDrive40", "C:", "PhysicalDrive1", "PhysicalDrive0", "PhysicalDrive1", "PhysicalDrive2suffix", "PhysicalDrive" });
        Assert.Equal(new[] { @"\\.\PhysicalDrive0", @"\\.\PhysicalDrive1", @"\\.\PhysicalDrive40" }, paths);
    }
    [Fact]
    public void FriendlyDisplayRetainsDistinctDevicePathAndCapacity() {
        var choice = new NandDriveChoice(@"\\.\PhysicalDrive1", "SD GPP hekate", 12UL * 1024 * 1024 * 1024);
        Assert.Contains("SD GPP hekate", choice.DisplayName); Assert.Contains(choice.Path, choice.DisplayName);
        Assert.Contains("GiB", choice.DisplayName);
        Assert.Equal(@"\\.\PhysicalDrive1", choice.Path);
    }
}
