using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Emignatik.NxFileViewer.Test.Views;
using NxFileViewer.Avalonia;
using NxFileViewer.Avalonia.Updates;
using Xunit;

namespace Emignatik.NxFileViewer.Test.Services;

[Collection("Avalonia desktop")]
public sealed class UpdateAvailabilitySummaryTest
{
    [Fact]
    public Task DockerUpdateShowsImageInstructionsWithoutDesktopInstallButtons() =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var window = new MainWindow();
            try
            {
                window.SetApplicationUpdateOffer(null, "4.2.1 available", "Install", dockerUpdateAvailable: true);
                window.RefreshHomeUpdateNotice();
                Assert.True(window.FindControl<Control>("HomeUpdatePanel")!.IsVisible);
                Assert.Contains("edge", window.FindControl<TextBlock>("HomeUpdateText")!.Text);
                Assert.False(window.FindControl<Button>("HomeInstallUpdate")!.IsVisible);
                Assert.False(window.FindControl<Button>("ApplicationInstallUpdate")!.IsVisible);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData("HomeInstallUpdate")]
    [InlineData("ApplicationInstallUpdate")]
    public Task EitherInstallButtonOpensUpdateSettingsForTheSharedOffer(string button) =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var window = new MainWindow();
            try
            {
                var offer = new AvaloniaRelease("4.2.0", "update.zip", "https://example.test/update.zip", null, true);
                window.SetApplicationUpdateOffer(offer, "4.2.0 available", "Install");
                window.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.Equal("SettingsTab", (window.FindControl<TabControl>("Workspace")!.SelectedItem as TabItem)?.Name);
                Assert.Equal("UpdatesTab", (window.FindControl<TabControl>("SettingsPages")!.SelectedItem as TabItem)?.Name);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public Task HomeDistinguishesViewerInstallActionFromAddOnNotice(bool viewer, bool addOn) =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var window = new MainWindow();
            try
            {
                var offer = viewer ? new AvaloniaRelease("4.2.0", "update.zip", "https://example.test/update.zip", null, true) : null;
                window.SetApplicationUpdateOffer(offer, "4.2.0 available", "Install");
                window.FindControl<TextBlock>("UpdateFirmwareAvailable")!.Classes.Set("update-available", addOn);
                window.RefreshHomeUpdateNotice();
                Assert.Equal(viewer || addOn, window.FindControl<Control>("HomeUpdatePanel")!.IsVisible);
                Assert.Equal(viewer || addOn, window.FindControl<Button>("HomeUpdatesButton")!.Classes.Contains("update-available"));
                Assert.Equal(viewer, window.FindControl<Button>("HomeInstallUpdate")!.IsVisible);
                Assert.Equal(viewer, window.FindControl<Button>("ApplicationInstallUpdate")!.IsVisible);
                Assert.Equal(addOn, window.FindControl<TextBlock>("HomeExtraUpdateText")!.IsVisible);
                if (viewer) Assert.Contains("NxFileViewer: 4.2.0", window.FindControl<TextBlock>("HomeUpdateText")!.Text);
            }
            finally { window.Close(); }
        }, TestContext.Current.CancellationToken);
}
