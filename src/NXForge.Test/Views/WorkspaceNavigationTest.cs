using System;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using NxFileViewer.Avalonia;
using Xunit;

namespace Emignatik.NxFileViewer.Test.Views;

[Collection("Avalonia desktop")]
public sealed class WorkspaceNavigationTest
{
    [Theory]
    [InlineData("INFO", null, false, false, true, true)]
    [InlineData("WARN", "DEBUG", false, true, true, true)]
    [InlineData("OFF", null, false, false, false, false)]
    public Task LogFiltersReflectRecordingLevels(string minimum, string? pluginLevel,
        bool trace, bool debug, bool info, bool critical) =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            (ViewerPreferences.Load() with
            {
                LogMinimumLevel = minimum,
                PluginLogLevels = pluginLevel == null ? null : new() { ["NXPRESS"] = pluginLevel }
            }).Save();
            var window = new MainWindow();
            try
            {
                Assert.Equal(trace, window.FindControl<CheckBox>("LogTrace")!.IsVisible);
                Assert.Equal(debug, window.FindControl<CheckBox>("LogDebug")!.IsVisible);
                Assert.Equal(info, window.FindControl<CheckBox>("LogInfo")!.IsVisible);
                Assert.Equal(critical, window.FindControl<CheckBox>("LogCritical")!.IsVisible);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);


    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task NxPressDirectLaunchFollowsOptionalFeature(bool enabled) =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var executable = System.IO.Path.Combine(ViewerDataDirectory.Root, "nxpress.exe");
            System.IO.File.WriteAllText(executable, "");
            (ViewerPreferences.Load() with { NxPressDirectStart = enabled, NxPressPath = executable }).Save();
            var window = new MainWindow();
            try
            {
                var launch = window.FindControl<Button>("HomeNxPressLaunch")!;
                Assert.Equal(enabled, launch.IsVisible);
                Assert.True(launch.IsEnabled);
                Assert.Equal((bool?)enabled, window.FindControl<CheckBox>("NxPressDirectSetting")!.IsChecked);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);


    [Fact]
    public Task KeepingAnInstalledPluginStillSavesItAsDisabled() =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var root = System.IO.Path.Combine(ViewerDataDirectory.Root, "Plugins", "NXPress");
            var staging = System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, "version-" + Guid.NewGuid().ToString("N")));
            var file = System.IO.Path.Combine(staging.FullName, "nxpress.exe");
            System.IO.File.WriteAllText(file, "fixture");
            var storage = new Emignatik.NxFileViewer.Services.Updates.PluginVersionStorage(root,
                System.IO.Path.Combine(root, "active.json"));
            var active = storage.Publish(file, new("fixture/nxpress", "1.0"));
            var window = new MainWindow();
            try
            {
                window.Show();
                window.FindControl<CheckBox>("NxPressPluginEnabledSetting")!.IsChecked = false;
                window.FindControl<Button>("ApplySettingsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var confirmation = Assert.Single(window.OwnedWindows, child => child.GetType() == typeof(Window));
                var buttons = Assert.IsType<StackPanel>(Assert.IsType<StackPanel>(confirmation.Content).Children[1]);
                Assert.Single(buttons.Children.OfType<Button>(), button => button.IsCancel)
                    .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

                Assert.DoesNotContain(confirmation, window.OwnedWindows);
                Assert.False(ViewerPreferences.Load().SharedSettings.EnableNxPressComponent);
                Assert.Equal(active, storage.Read()!.Current);
                Assert.True(System.IO.File.Exists(active));
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);


    [Fact]
    public Task DisabledPluginIsHiddenFromEnginesUpdatesAndDirectLaunch() =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var window = new MainWindow();
            try
            {
                var nsz = window.FindControl<CheckBox>("NszPluginEnabledSetting")!;
                var nszDirect = window.FindControl<CheckBox>("NszDirectSetting")!;
                nsz.IsChecked = false;
                Assert.False(nszDirect.IsEnabled);
                nsz.IsChecked = true;
                Assert.True(nszDirect.IsEnabled);
                var rust = window.FindControl<CheckBox>("RustPluginEnabledSetting")!;
                var desktop = window.FindControl<CheckBox>("DesktopPluginEnabledSetting")!;
                var desktopDirect = window.FindControl<CheckBox>("RustDirectSetting")!;
                var features = window.FindControl<TabItem>("FeaturesSettingsTab")!;
                window.FindControl<TabControl>("SettingsPages")!.SelectedItem = features;
                rust.IsChecked = false;
                Assert.False(desktop.IsEffectivelyEnabled);
                Assert.False(desktopDirect.IsEffectivelyEnabled);
                Assert.True(desktop.IsChecked == true);
                rust.IsChecked = true;
                Assert.True(desktop.IsEffectivelyEnabled);
                var toggle = window.FindControl<CheckBox>("NxPressPluginEnabledSetting")!;
                var engine = window.FindControl<ComboBox>("CompressionEngineSetting")!;
                var direct = window.FindControl<CheckBox>("NxPressDirectSetting")!;
                var rows = window.FindControl<StackPanel>("ManagedPluginRows")!;
                engine.SelectedIndex = 2;
                toggle.IsChecked = false;
                Assert.False(((ComboBoxItem)engine.Items[2]!).IsVisible);
                Assert.False(direct.IsEnabled);
                Assert.NotEqual(2, engine.SelectedIndex);

                window.FindControl<Button>("ApplySettingsButton")!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.False(ViewerPreferences.Load().SharedSettings.EnableNxPressComponent);
                Assert.False(window.FindControl<Button>("HomeNxPressLaunch")!.IsVisible);
                Assert.DoesNotContain(rows.GetLogicalDescendants().OfType<TextBlock>(),
                    text => text.Text?.Contains("NXPress", StringComparison.Ordinal) == true);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);


    [Fact]
    public Task ManagedPluginPathIsAPlaceholderAndCustomPathIsEditable() =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var root = System.IO.Path.Combine(ViewerDataDirectory.Root, "Plugins", "PackageEngines");
            var directory = System.IO.Directory.CreateDirectory(
                System.IO.Path.Combine(root, "Rust-" + Guid.NewGuid().ToString("N"))).FullName;
            var executable = System.IO.Path.Combine(directory,
                Emignatik.NxFileViewer.Services.PackageOperations.PackageEnginePaths.RustExecutableName);
            System.IO.File.WriteAllText(executable, "");
            Emignatik.NxFileViewer.Services.Updates.PluginVersionStorage.AtomicWrite(
                System.IO.Path.Combine(directory, "installation.json"),
                new Emignatik.NxFileViewer.Services.Updates.PluginInstallation(
                    Emignatik.NxFileViewer.Services.ExternalSources.Current.RustPackageRepository, "1.0.0"));
            new Emignatik.NxFileViewer.Services.Updates.PluginVersionStorage(root,
                System.IO.Path.Combine(root, "Rust", "active.json")).Write(executable, null);

            var window = new MainWindow();
            try
            {
                var path = window.FindControl<TextBox>("RustBackendPath")!;
                Assert.True(string.IsNullOrEmpty(path.Text));
                Assert.Equal(executable, path.PlaceholderText);
                path.Text = "custom executable";
                Assert.Equal("custom executable", path.Text);
                Click(window.FindControl<Button>("CancelSettingsButton")!);
                Assert.True(string.IsNullOrEmpty(path.Text));
                Assert.Equal(executable, path.PlaceholderText);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);


    [Fact]
    public Task NavigationRetainsInputsAndCancellingSettingsDiscardsOnlySettingsDraft() =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var window = new MainWindow();
            var closed = false;
            window.Closed += (_, _) => closed = true;
            try
            {
                var workspace = window.FindControl<TabControl>("Workspace")!;
                var settingsPages = window.FindControl<TabControl>("SettingsPages")!;
                var batch = window.FindControl<TabItem>("BatchTab")!;
                var batchContent = batch.Content;
                var batchPath = window.FindControl<TextBox>("BatchInputPath")!;
                var rename = window.FindControl<TabItem>("RenameTab")!;
                var renamePath = window.FindControl<TextBox>("RenameOutputPath")!;
                var settings = window.FindControl<TabItem>("SettingsTab")!;
                var level = window.FindControl<TextBox>("CompressionLevelSetting")!;
                var originalLevel = level.Text;

                ClickNavigation(window.FindControl<TabItem>("HomeTab")!, "BatchTab");
                Assert.Same(batch, workspace.SelectedItem);
                batchPath.Text = "batch-draft";
                ClickNavigation(window.FindControl<TabItem>("HomeTab")!, "RenameTab");
                Assert.Same(rename, workspace.SelectedItem);
                renamePath.Text = "rename-draft";

                ClickNavigation(rename, "NamingSettingsTab");
                Assert.Same(settings, workspace.SelectedItem);
                Assert.Same(window.FindControl<TabItem>("NamingSettingsTab"), settingsPages.SelectedItem);
                ClickNavigation(window.FindControl<TabItem>("HomeTab")!, "PluginsTab");
                Assert.Same(window.FindControl<TabItem>("PluginsTab"), settingsPages.SelectedItem);
                var compression = window.FindControl<ComboBox>("CompressionEngineSetting")!;
                var compressionBackup = window.FindControl<ComboBox>("CompressionBackupEngineSetting")!;
                var packages = window.FindControl<ComboBox>("PackageEngineSetting")!;
                var packageBackup = window.FindControl<ComboBox>("PackageBackupEngineSetting")!;
                compression.SelectedIndex = 0;
                compressionBackup.SelectedIndex = 3;
                packages.SelectedIndex = 2;
                packageBackup.SelectedIndex = 1;
                Assert.StartsWith("NXPress (", Assert.IsType<string>(Assert.IsType<ComboBoxItem>(compressionBackup.SelectedItem).Content));
                Assert.StartsWith("NXPress (", Assert.IsType<string>(Assert.IsType<ComboBoxItem>(packages.SelectedItem).Content));
                Assert.Equal(1, packageBackup.SelectedIndex);
                compression.SelectedIndex = 2;
                Assert.Equal(0, compressionBackup.SelectedIndex);
                compression.SelectedIndex = 3;
                packages.SelectedIndex = 3;
                Assert.Equal(Assert.IsType<ComboBoxItem>(compressionBackup.SelectedItem).Content,
                    Assert.IsType<ComboBoxItem>(compression.SelectedItem).Content);
                Assert.Equal(1, packageBackup.SelectedIndex);

                level.Text = "7";
                ClickNavigation(window.FindControl<TabItem>("HomeTab")!, "BatchTab");
                Assert.Same(batchContent, batch.Content);
                Assert.Equal("batch-draft", batchPath.Text);
                ClickNavigation(window.FindControl<TabItem>("HomeTab")!, "SettingsTab");
                Assert.Same(window.FindControl<TabItem>("ProgramSettingsTab"), settingsPages.SelectedItem);
                Assert.Equal("7", level.Text);

                Click(window.FindControl<Button>("CancelSettingsButton")!);
                Assert.Equal(originalLevel, level.Text);
                Assert.Equal("rename-draft", renamePath.Text);
                Assert.Equal("batch-draft", batchPath.Text);
                Assert.False(closed);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);

    [Fact]
    public Task OpeningAndClosingSinglePackageLeavesBatchDraftIntact() =>
        AvaloniaWorkspace.RunAsync(async () =>
        {
            var path = System.IO.Path.Combine(ViewerDataDirectory.Root, "fixture.nsp");
            var package = new byte[16];
            "PFS0"u8.CopyTo(package);
            System.IO.File.WriteAllBytes(path, package);
            var window = new MainWindow();
            try
            {
                var workspace = window.FindControl<TabControl>("Workspace")!;
                var batch = window.FindControl<TabItem>("BatchTab")!;
                var file = window.FindControl<TabItem>("FileTab")!;
                var batchPath = window.FindControl<TextBox>("BatchInputPath")!;
                var close = window.FindControl<Button>("FileCloseButton")!;
                batchPath.Text = "batch draft";
                workspace.SelectedItem = batch;

                await window.OpenFileAsync(path);
                Assert.Same(file, workspace.SelectedItem);
                Assert.Contains("fixture.nsp", window.Title);
                Assert.True(close.IsEnabled);
                var entries = window.FindControl<TreeView>("Entries")!;
                Assert.Single(entries.Items);

                Click(close);
                Assert.False(close.IsEnabled);
                Assert.Empty(entries.Items);
                Assert.DoesNotContain("fixture.nsp", window.Title);
                workspace.SelectedItem = batch;
                Assert.Equal("batch draft", batchPath.Text);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);

    private static void ClickNavigation(TabItem tab, string destination) =>
        Click(tab.GetLogicalDescendants().OfType<Button>().First(button => Equals(button.Tag, destination)));

    private static void Click(Button button) => button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
}
