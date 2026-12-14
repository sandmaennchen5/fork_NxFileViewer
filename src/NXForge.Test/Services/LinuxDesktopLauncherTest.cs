using System;
using System.IO;
using System.Collections.Generic;
using NxFileViewer.Avalonia;
using Xunit;

namespace Emignatik.NxFileViewer.Test.Services;

public sealed class LinuxDesktopLauncherTest : IDisposable
{
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory("nx-launcher-");

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void WritesIndependentLaunchersWithDirectExecutableAndPersistentIcon(bool appImage)
    {
        var program = _root.CreateSubdirectory("Folder 50%");
        var executable = Path.Combine(program.FullName, appImage ? "NxFileViewer.AppImage" : "NxFileViewerFork");
        File.WriteAllText(executable, "");
        var icon = Path.Combine(program.FullName, "nxfv-icon.png");
        if (!appImage) File.WriteAllBytes(icon, [137, 80, 78, 71]);
        var data = _root.CreateSubdirectory("user-data").FullName;
        var menu = Path.Combine(data, "applications");
        var desktop = Path.Combine(_root.FullName, "Desktop");

        var menuLauncher = LinuxDesktopLauncher.Create(executable, data, menu, appImage);
        Assert.Equal("NXForge.desktop", Path.GetFileName(menuLauncher));
        Assert.False(Directory.Exists(desktop));
        var desktopLauncher = LinuxDesktopLauncher.Create(executable, data, desktop, appImage);
        var contents = File.ReadAllText(menuLauncher);
        Assert.Equal(contents, File.ReadAllText(desktopLauncher));
        Assert.Contains(appImage ? "NxFileViewer.AppImage\" %F" : "NxFileViewerFork\" %F", contents);
        Assert.Contains("Folder 50%%", contents);
        if (appImage)
        {
            Assert.Contains("NXForge.png", contents);
            Assert.Equal(new byte[] { 137, 80, 78, 71 }, File.ReadAllBytes(Path.Combine(data, "icons", "NXForge.png"))[..4]);
        }
        else Assert.Contains("nxfv-icon.png", contents);
    }

    [Fact]
    public void RemovingAssociationsKeepsOtherAppsAndUnrelatedSections()
    {
        const string input = """
            [Default Applications]
            application/x-nsp=NxFileViewerFork.desktop;other.desktop;
            application/x-xci=NxFileViewerFork.AppImage.desktop;

            [Removed Associations]
            application/x-nsp=NxFileViewerFork.desktop;

            [Added Associations]
            application/x-nsp=other.desktop;NxFileViewerFork.AppImage.desktop;
            text/plain=editor.desktop;
            """;
        const string expected = """
            [Default Applications]
            application/x-nsp=other.desktop;

            [Removed Associations]
            application/x-nsp=NxFileViewerFork.desktop;

            [Added Associations]
            application/x-nsp=other.desktop;
            text/plain=editor.desktop;
            """;
        Assert.Equal(expected, MainWindow.RemoveLinuxDefaultEntries(input,
            ["NxFileViewerFork.desktop", "NxFileViewerFork.AppImage.desktop"]));
    }

    [Fact]
    public void PromotesMatchingDesktopIdsWhileKeepingLegacyPinsAndMimeTypes()
    {
        var current = Path.Combine(_root.FullName, "NxFileViewerFork.AppImage");
        var first = Path.Combine(_root.FullName, "NxFileViewerFork.desktop");
        var second = Path.Combine(_root.FullName, "NxFileViewerFork.AppImage.desktop");
        var entry = "[Desktop Entry]\nName=NXForge\nExec=" + LinuxDesktopLauncher.ExecutableCommand(current);
        File.WriteAllText(first, entry + "\nMimeType=application/x-nsp;\n");
        File.WriteAllText(second, entry + "\nMimeType=application/x-xci;\n");
        var migrated = new HashSet<string>();

        InstallationIntegrationMigration.PromoteLinuxDesktopEntries(_root.FullName, current, migrated);

        Assert.Contains("NoDisplay=true", File.ReadAllText(first));
        Assert.Contains("Hidden=true", File.ReadAllText(first));
        Assert.Contains("NoDisplay=true", File.ReadAllText(second));
        var launcher = File.ReadAllText(Path.Combine(_root.FullName, "NXForge.desktop"));
        Assert.Contains("MimeType=application/x-nsp;application/x-xci;", launcher);
        Assert.DoesNotContain("NoDisplay", launcher);
        var input = "[Default Applications]\r\napplication/x-nsp=other.desktop;NxFileViewerFork.desktop;NXForge.desktop;\r\n" +
            "[Added Associations]\r\napplication/x-xci=NxFileViewerFork.AppImage.desktop;unrelated.desktop;\r\n" +
            "[Custom]\r\nitem=NxFileViewerFork.desktop;\r\n";
        var output = InstallationIntegrationMigration.RewriteLinuxDesktopIds(input, migrated);
        Assert.Contains("application/x-nsp=other.desktop;NXForge.desktop;\r\n", output);
        Assert.Contains("application/x-xci=NXForge.desktop;unrelated.desktop;\r\n", output);
        Assert.Contains("item=NxFileViewerFork.desktop;\r\n", output);
        Assert.Equal(output, InstallationIntegrationMigration.RewriteLinuxDesktopIds(output, migrated));
    }

    [Fact]
    public void ExistingNxForgeDesktopEntryForDifferentInstallationWins()
    {
        var current = Path.Combine(_root.FullName, "NxFileViewerFork.AppImage");
        var legacy = Path.Combine(_root.FullName, "NxFileViewerFork.desktop");
        var canonical = Path.Combine(_root.FullName, "NXForge.desktop");
        File.WriteAllText(legacy, "[Desktop Entry]\nExec=" + LinuxDesktopLauncher.ExecutableCommand(current) + "\n");
        const string other = "[Desktop Entry]\nExec=/other/NxFileViewerFork.AppImage %F\n";
        File.WriteAllText(canonical, other);
        var migrated = new HashSet<string>();

        InstallationIntegrationMigration.PromoteLinuxDesktopEntries(_root.FullName, current, migrated);

        Assert.Empty(migrated);
        Assert.Equal(other, File.ReadAllText(canonical));
        Assert.DoesNotContain("NoDisplay", File.ReadAllText(legacy));
    }

    [Fact]
    public void RecreatingMenuShortcutKeepsMimeRegistrationAndMultipleFileSupport()
    {
        var executable = Path.Combine(_root.FullName, "NxFileViewer.AppImage");
        File.WriteAllText(executable, "");
        var menu = Path.Combine(_root.FullName, "applications");
        LinuxDesktopLauncher.Create(executable, _root.FullName, menu, true, ["application/x-nxfileviewer-nsp"]);
        var launcher = LinuxDesktopLauncher.Create(executable, _root.FullName, menu, true);

        var entry = File.ReadAllText(launcher);
        Assert.Contains("MimeType=application/x-nxfileviewer-nsp;", entry);
        Assert.Contains("\" %F", entry);
    }

    [Fact]
    public void RemovesOnlyEquivalentLegacyDesktopShortcuts()
    {
        var current = Path.Combine(_root.FullName, "NXForge.AppImage");
        var canonical = Path.Combine(_root.FullName, "NXForge.desktop");
        var duplicate = Path.Combine(_root.FullName, "NxFileViewerFork.desktop");
        var custom = Path.Combine(_root.FullName, "NxFileViewerFork.AppImage.desktop");
        var entry = "[Desktop Entry]\nName=NXForge\nExec=" + LinuxDesktopLauncher.ExecutableCommand(current);
        File.WriteAllText(canonical, entry + "\nIcon=new.png\n");
        File.WriteAllText(duplicate, entry + "\nIcon=old.png\n");
        File.WriteAllText(custom, entry + " --custom\nIcon=old.png\n");

        InstallationIntegrationMigration.RemoveDuplicateLinuxShortcuts(_root.FullName, current);

        Assert.True(File.Exists(canonical));
        Assert.False(File.Exists(duplicate));
        Assert.True(File.Exists(custom));
    }

    [Fact]
    public void WritesExplicitMimeIconsAndOnlySelectedExtensions()
    {
        Assert.True(MainWindow.WriteLinuxFileTypeDefinitions(_root.FullName, [".nsz"]));
        Assert.False(MainWindow.WriteLinuxFileTypeDefinitions(_root.FullName, [".nsz"]));
        var contents = File.ReadAllText(Path.Combine(_root.FullName, "mime", "packages", "nxfileviewer.xml"));
        Assert.Contains("application-x-nxfileviewer-nsz", contents);
        Assert.Contains("pattern=\"*.nsz\" weight=\"80\"", contents);
        Assert.DoesNotContain("*.xci", contents);
        Assert.True(MainWindow.InstallLinuxFileTypeIcon(_root.FullName, ".nsz", MainWindow.LinuxFileTypeMime(".nsz")));
        Assert.False(MainWindow.InstallLinuxFileTypeIcon(_root.FullName, ".nsz", MainWindow.LinuxFileTypeMime(".nsz")));
    }

    [Fact]
    public void InstallsMimeIconInMintYWhenThemeIsAvailable()
    {
        var mintTheme = Path.Combine(_root.FullName, "icons", "Mint-Y");
        Directory.CreateDirectory(mintTheme);
        File.WriteAllText(Path.Combine(mintTheme, "index.theme"), "[Icon Theme]\nName=Mint-Y\n");

        Assert.True(MainWindow.InstallLinuxFileTypeIcon(_root.FullName, ".nsz", MainWindow.LinuxFileTypeMime(".nsz")));

        const string iconName = "application-x-nxfileviewer-nsz.png";
        var standard = Path.Combine(_root.FullName, "icons", "hicolor", "256x256", "mimetypes", iconName);
        var mint = Path.Combine(mintTheme, "mimetypes", "48", iconName);
        Assert.Equal(File.ReadAllBytes(standard), File.ReadAllBytes(mint));
        Assert.False(MainWindow.InstallLinuxFileTypeIcon(_root.FullName, ".nsz", MainWindow.LinuxFileTypeMime(".nsz")));
    }

    public void Dispose() => _root.Delete(recursive: true);
}
