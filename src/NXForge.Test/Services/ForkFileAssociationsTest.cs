using System;
using System.Linq;
using System.IO;
using System.Collections.Generic;
using NxFileViewer.Avalonia;
using Emignatik.NxFileViewer.Services.FileAssociations;
using Xunit;
using Microsoft.Win32;
namespace Emignatik.NxFileViewer.Test.Services;
public sealed class ForkFileAssociationsTest {
    [Fact]
    public void RemovalDeletesOnlyTheForkRegistrationAndLeavesMenusAndOtherApps()
    {
        var testKey = @"Software\NxFileViewerFork\Tests\" + Guid.NewGuid().ToString("N");
        try {
            using var user = Registry.CurrentUser.CreateSubKey(testKey);
            foreach (var entry in ForkFileAssociations.Entries(@"C:\Apps\NxFileViewer.exe")) {
                using var key = user.CreateSubKey(entry.Key); key.SetValue(entry.Name, entry.Value);
            }
            using (var other = user.CreateSubKey(@"Software\Classes\.nsp\OpenWithProgids")) other.SetValue("OtherViewer.File", "");
            using (var choice = user.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.nsp\UserChoice")) choice.SetValue("ProgId", "OtherViewer.File");
            const string historyPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.nsp\OpenWithList";
            using (var history = user.CreateSubKey(historyPath)) {
                history.SetValue("a", ForkAssociationLauncher.FileName); history.SetValue("b", "OtherViewer.exe"); history.SetValue("MRUList", "ba");
            }
            using (var menu = user.CreateSubKey(ExplorerIntegration.ConfigurationKey)) menu.SetValue("Executable", @"C:\Apps\NxFileViewer.exe");
            ForkFileAssociations.RemoveRegistration(user, @"C:\Apps\NxFileViewer.exe");
            ForkFileAssociations.RemoveRegistration(user, @"C:\Apps\NxFileViewer.exe"); // Removing twice is safe.
            Assert.Null(user.OpenSubKey(@"Software\Classes\" + ForkFileAssociations.ProgId));
            Assert.Null(user.OpenSubKey(@"Software\Classes\Applications\" + ForkAssociationLauncher.FileName));
            Assert.Null(user.OpenSubKey(@"Software\NxFileViewerFork\Capabilities"));
            using var apps = user.OpenSubKey(@"Software\RegisteredApplications");
            Assert.Null(apps?.GetValue(ForkFileAssociations.ApplicationName));
            using var openWith = user.OpenSubKey(@"Software\Classes\.nsp\OpenWithProgids");
            Assert.Null(openWith?.GetValue(ForkFileAssociations.ProgId));
            Assert.NotNull(openWith?.GetValue("OtherViewer.File"));
            using var originalChoice = user.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.nsp\UserChoice");
            Assert.Equal("OtherViewer.File", originalChoice?.GetValue("ProgId"));
            using var originalHistory = user.OpenSubKey(historyPath);
            Assert.Null(originalHistory?.GetValue("a"));
            Assert.Equal("OtherViewer.exe", originalHistory?.GetValue("b"));
            Assert.Equal("b", originalHistory?.GetValue("MRUList"));
            using var originalMenu = user.OpenSubKey(ExplorerIntegration.ConfigurationKey);
            Assert.Equal(@"C:\Apps\NxFileViewer.exe", originalMenu?.GetValue("Executable"));
        } finally { Registry.CurrentUser.DeleteSubKeyTree(testKey, false); }
    }
    [Fact]
    public void InstallsMatchingWindowsAndLinuxIconsForEachFileType()
    {
        var directory = Directory.CreateTempSubdirectory("nxforge-type-icons-");
        try
        {
            foreach (var extension in ForkFileAssociations.Extensions)
            {
                var ico = Path.Combine(directory.FullName, extension[1..] + ".ico");
                var png = Path.Combine(directory.FullName, extension[1..] + ".png");
                ForkFileAssociations.InstallTypeIcon(extension, "ico", ico);
                ForkFileAssociations.InstallTypeIcon(extension, "png", png);
                Assert.Equal(new byte[] { 0, 0, 1, 0 }, File.ReadAllBytes(ico)[..4]);
                Assert.Equal(new byte[] { 137, 80, 78, 71 }, File.ReadAllBytes(png)[..4]);
            }
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void AssociationLauncherMatchesTheRegisteredExecutableInASharedFolder()
    {
        var directory = Directory.CreateTempSubdirectory("nxforge-association-");
        try
        {
            var previous = Path.Combine(directory.FullName, "NxFileViewer.exe");
            var other = Path.Combine(directory.FullName, "NxFileViewerFork.exe");
            File.WriteAllText(Path.Combine(directory.FullName, "NxFileViewerFork.Open.target"), Path.GetFileName(previous));
            var command = "\"" + ForkAssociationLauncher.PathFor(previous) + "\" \"%1\"";
            Assert.True(ForkAssociationLauncher.PointsTo(command, previous));
            Assert.False(ForkAssociationLauncher.PointsTo(command, other));
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void RegistrationUsesForkIdentityAndQuotesExecutableAndFileArgument() {
        var executable = @"C:\Apps with spaces\NxFileViewer.exe";
        var entries = ForkFileAssociations.Entries(executable);
        var command = Assert.Single(entries, e => e.Key == @"Software\Classes\" + ForkFileAssociations.ProgId + @"\shell\open\command");
        Assert.Equal("\"" + executable + "\" \"%1\"", command.Value);
        Assert.Contains(ForkFileAssociations.ProgId, command.Key);
        var extensions = entries.Where(e => e.Key.EndsWith(@"\FileAssociations")).ToArray();
        Assert.Equal(new[] { ".nsp", ".nsz", ".xci", ".xcz", ".nro", ".nup", ".nca" }, extensions.Select(e => e.Name));
        Assert.All(extensions, entry =>
        {
            var id = ForkFileAssociations.TypeProgId(entry.Name);
            Assert.Equal(id, entry.Value);
            Assert.Contains(entries, e => e.Key == @"Software\Classes\" + id + @"\shell\open" && e.Name == "MultiSelectModel" && e.Value == "Player");
            Assert.Contains(entries, e => e.Key == @"Software\Classes\" + id + @"\DefaultIcon" &&
                e.Value == "\"" + executable + "\",-" + ForkFileAssociations.NativeIconId(entry.Name));
            Assert.Contains(ForkFileAssociations.Entries(executable, embeddedIcons: false),
                e => e.Key == @"Software\Classes\" + id + @"\DefaultIcon" &&
                e.Value.EndsWith(entry.Name[1..].ToUpperInvariant() + ".ico\",0", StringComparison.Ordinal));
        });
        Assert.Equal(extensions.Length, entries.Count(e => e.Key.EndsWith(@"\OpenWithProgids")));
        Assert.Contains(entries, e => e.Key == @"Software\Classes\Applications\NxFileViewer.exe" && e.Name == "FriendlyAppName" && e.Value == "NXForge");
        Assert.Equal(extensions.Length, entries.Count(e => e.Key.EndsWith(@"\SupportedTypes")));
        Assert.Equal(command.Value, Assert.Single(entries, e => e.Key == @"Software\Classes\Applications\NxFileViewer.exe\shell\open\command").Value);
        Assert.DoesNotContain(entries, e => e.Key.Contains("UserChoice") || e.Key.Contains(@"Applications\NxFileViewerFork.Open.exe"));
        Assert.DoesNotContain(entries, e => e.Key.EndsWith(".nsp") && e.Name.Length == 0);
    }
    [Fact]
    public void RelocationKeepsIdentityAndUpdatesExecutablePath() {
        var oldEntries = ForkFileAssociations.Entries(@"C:\Old\NxFileViewer.exe");
        var newEntries = ForkFileAssociations.Entries(@"D:\New\NxFileViewer.exe");
        Assert.Equal(oldEntries.Select(e => (e.Key, e.Name)), newEntries.Select(e => (e.Key, e.Name)));
        Assert.Contains(newEntries, e => e.Value == @"""D:\New\NxFileViewer.exe"" ""%1""");
        Assert.Throws<ArgumentException>(() => ForkFileAssociations.Entries(@"C:\dotnet.exe"));
    }
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MigrationRetargetsLegacyAssociationsAndOnlyRemovesOwnedHelperFiles(bool knownHelper)
    {
        var testKey = @"Software\NxFileViewerFork\Tests\" + Guid.NewGuid().ToString("N");
        var directory = Directory.CreateTempSubdirectory("nxforge-migrate-associations-");
        try
        {
            using var user = Registry.CurrentUser.CreateSubKey(testKey);
            var previous = Path.Combine(directory.FullName, "NxFileViewerFork.exe");
            var current = Path.Combine(directory.FullName, "NXForge.exe");
            var launcher = ForkAssociationLauncher.PathFor(previous);
            var target = Path.ChangeExtension(launcher, ".target");
            File.WriteAllBytes(launcher, knownHelper ? ForkAssociationLauncher.Payload() : [1, 2, 3]);
            File.WriteAllText(target, Path.GetFileName(previous));

            const string classes = @"Software\Classes\";
            const string verb = @"\shell\open";
            var legacyApplication = @"Applications\" + ForkAssociationLauncher.FileName;
            var migrated = new[] { ForkFileAssociations.ProgId, ForkFileAssociations.TypeProgId(".nsz"), legacyApplication, @"Applications\NxFileViewer.exe" };
            foreach (var registration in migrated)
            {
                using var command = user.CreateSubKey(classes + registration + verb + @"\command");
                command.SetValue("", ForkFileAssociations.OpenCommand(launcher));
            }
            var choicePath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\FileExts\.nsz\UserChoice";
            using var choice = user.CreateSubKey(choicePath);
            choice.SetValue("ProgId", legacyApplication);
            using var unrelated = user.CreateSubKey(classes + ForkFileAssociations.TypeProgId(".xci") + verb + @"\command");
            unrelated.SetValue("", ForkFileAssociations.OpenCommand(@"C:\Other\NXForge.exe"));

            Assert.True(ForkFileAssociations.MigrateRegistration(user, previous, current));
            Assert.False(ForkFileAssociations.MigrateRegistration(user, current, current));
            Assert.Equal(legacyApplication, choice.GetValue("ProgId"));
            Assert.Equal(ForkFileAssociations.OpenCommand(@"C:\Other\NXForge.exe"), unrelated.GetValue(""));
            Assert.Equal(!knownHelper, File.Exists(launcher));
            Assert.Equal(!knownHelper, File.Exists(target));
            foreach (var registration in migrated)
            {
                using var open = user.OpenSubKey(classes + registration + verb);
                using var command = open?.OpenSubKey("command");
                Assert.Equal(ForkFileAssociations.OpenCommand(current), command?.GetValue(""));
                Assert.Equal("Player", open?.GetValue("MultiSelectModel"));
            }
        }
        finally
        {
            Registry.CurrentUser.DeleteSubKeyTree(testKey, false);
            directory.Delete(recursive: true);
        }
    }

    [Fact]
    public void ConsecutiveAutomaticRequestsBecomeOneSelectionWithoutConsumingExplicitActions()
    {
        var first = ExplorerLaunchRequest.Create(ExplorerLaunchMode.Automatic, [@"C:\Test\first.nsp"]);
        var second = ExplorerLaunchRequest.Create(ExplorerLaunchMode.Automatic, [@"C:\Test\second.nsp"]);
        var explicitAction = ExplorerLaunchRequest.Create(ExplorerLaunchMode.BatchVerify, first.Paths);
        var requests = new Queue<ExplorerLaunchRequest>([first, second, first, explicitAction, second]);

        var batch = MainWindow.TakeExplorerRequest(requests, collectSelection: true);

        Assert.Equal(ExplorerLaunchMode.Automatic, batch.Mode);
        Assert.Equal(first.Paths.Concat(second.Paths), batch.Paths);
        Assert.Same(explicitAction, MainWindow.TakeExplorerRequest(requests, collectSelection: true));
        Assert.Single(requests);
    }
}
