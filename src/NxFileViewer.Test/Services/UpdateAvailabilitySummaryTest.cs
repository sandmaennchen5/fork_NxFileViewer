using System.Linq;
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
                window.SetApplicationUpdateOffer(null, "4.2.1 available", dockerUpdateAvailable: true);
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
    public Task EitherUpdateButtonShowsReleaseNotesBeforeInstalling(string button) =>
        AvaloniaWorkspace.RunAsync(() =>
        {
            var window = new MainWindow();
            try
            {
                window.Show();
                var offer = new AvaloniaRelease("4.2.0", "update.zip", "https://example.test/update.zip", null, true,
                    ReleaseNotes: "Changes in 4.2.0\n<!-- nxfileviewer-release-notices -->\nImportant notice\n<!-- /nxfileviewer-release-notices -->");
                window.SetApplicationUpdateOffer(offer, "4.2.0 available");
                var workspace = window.FindControl<TabControl>("Workspace")!;
                var originalPage = workspace.SelectedItem;
                window.FindControl<Button>(button)!.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                var dialog = Assert.Single(window.OwnedWindows, child => child.GetType() == typeof(Window));
                var content = Assert.IsType<StackPanel>(dialog.Content);
                var summary = Assert.IsType<StackPanel>(Assert.IsType<ScrollViewer>(content.Children[0]).Content);
                var details = Assert.IsType<StackPanel>(summary.Children[1]);
                Assert.Contains(details.Children.OfType<SelectableTextBlock>(), item => item.Text == "Changes in 4.2.0");
                Assert.Contains(details.Children.OfType<SelectableTextBlock>(), item => item.Text == "Important notice");
                var buttons = Assert.IsType<StackPanel>(content.Children[1]);
                var cancel = Assert.Single(buttons.Children.OfType<Button>(), item => item.IsCancel);
                cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Assert.DoesNotContain(dialog, window.OwnedWindows);
                Assert.Same(originalPage, workspace.SelectedItem);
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
                window.SetApplicationUpdateOffer(offer, "4.2.0 available");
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
