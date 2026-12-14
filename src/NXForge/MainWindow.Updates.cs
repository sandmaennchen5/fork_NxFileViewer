using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Emignatik.NxFileViewer.Services.Updates;
using NxFileViewer.Avalonia.Updates;
using Emignatik.NxFileViewer.Services;
using Emignatik.NxFileViewer.Logging;

namespace NxFileViewer.Avalonia;

public partial class MainWindow
{
    private sealed record UpdateRow(string Installed, string Status)
    {
        public AvaloniaRelease? ApplicationRelease { get; init; }
        public bool Available { get; init; }
        public bool ShowStatus => !string.Equals(Installed, Status, StringComparison.Ordinal);
    }
    private static string CurrentUpdateRuntime => (OperatingSystem.IsWindows() ? "win-" : OperatingSystem.IsLinux() ? "linux-" : OperatingSystem.IsMacOS() ? "osx-" : throw new PlatformNotSupportedException()) + RuntimeInformation.ProcessArchitecture.ToString().ToLowerInvariant();
    private static string ApplicationInstallDirectory =>
        (AvaloniaAppUpdater.GetRunningAppImage() ?? AvaloniaAppUpdater.GetRunningMacBundle()) is { } package
            ? Path.GetDirectoryName(package)! : AppContext.BaseDirectory;
    private static bool CanSwitchUpdateToX64 => OperatingSystem.IsWindows() &&
        RuntimeInformation.ProcessArchitecture == Architecture.X86 && RuntimeInformation.OSArchitecture == Architecture.X64;
    private CancellationTokenSource? _updateCancellation;
    private bool _applicationUpdatePending;
    private static string ApplicationUpdateName => ViewerBrand.DisplayName;
    private static readonly (string Component, string Name)[] PluginUpdateNames =
    [
        ("NxNandManager", "NxNandManager"), ("NSZ", "nicoboss/nsz"), ("NXPress", "NXPress"),
        ("Rust", "nscb_rust"), ("Desktop", "NSCB Desktop"), ("Kronos", "Kronos / NSC_BUILDER")
    ];
    private readonly Dictionary<string, string?> _pluginUpdateStatuses = new();
    private readonly Dictionary<string, TextBlock> _pluginUpdateMessages = new();
    private readonly HashSet<string> _availablePluginUpdates = new();
    private AvaloniaRelease? _applicationUpdateOffer;
    private bool _dockerUpdateAvailable;

    internal void RefreshHomeUpdateNotice()
    {
        var extras = _availablePluginUpdates.Count > 0 ||
            UpdateTitleDbAvailable.Classes.Contains("update-available") ||
            UpdateFirmwareAvailable.Classes.Contains("update-available");
        var applicationUpdateAvailable = _applicationUpdateOffer != null || _dockerUpdateAvailable;
        HomeUpdateText.IsVisible = applicationUpdateAvailable;
        HomeInstallUpdate.IsVisible = _applicationUpdateOffer != null;
        HomeExtraUpdateText.IsVisible = extras;
        HomeExtraUpdateText.Text = _text.Update_ExtrasAvailable;
        HomeUpdatePanel.IsVisible = applicationUpdateAvailable || extras;
        HomeUpdatesButton.Classes.Set("update-available", HomeUpdatePanel.IsVisible);
    }

    internal async Task CheckDataUpdatesAsync(GitHubUpdateRequests requests, bool automatic, CancellationToken token,
        RepositoryMirrors? firmwareMirrors = null)
    {
        async Task Check(TextBlock label, Func<Task<bool>> check)
        {
            try
            {
                var available = await check();
                if (!_closed) SetUpdateMessage(label, available ? _text.Component_UpdateAvailable : null, available);
            }
            catch (Exception error) when (error is IOException or InvalidDataException or HttpRequestException or JsonException or InvalidOperationException)
            {
                if (!_closed) SetUpdateMessage(label, error.Message);
            }
        }

        var titleDb = TitleDbSources.Resolve(_preferences.TitleDbRepository);
        var region = TitleDbRegion;
        var titleCheck = Check(UpdateTitleDbAvailable, async () =>
        {
            foreach (var catalog in new[] { region, TitleDbSources.FallbackRegion }.Distinct())
            {
                var response = await requests.GetAsync(titleDb.ApiUrl(catalog + ".json"), automatic, token);
                using var json = JsonDocument.Parse(response.Body);
                var path = TitleDbSources.CatalogPath(ApplicationDataPaths.TitleDb(ViewerDataDirectory.Root), titleDb, catalog);
                if (!RepositoryMirrors.MatchesGitBlob(path, json.RootElement.GetProperty("sha").GetString()!)) return true;
            }
            return false;
        });
        var firmwareCheck = Check(UpdateFirmwareAvailable, async () =>
        {
            var mirrors = firmwareMirrors ?? new RepositoryMirrors(requests: requests, automatic: automatic);
            var entries = await mirrors.FirmwareListingAsync(ExternalSources.Current.FirmwareHashes, token);
            var folder = ApplicationDataPaths.FirmwareHashes(ViewerDataDirectory.Root);
            return entries.Any(entry => !RepositoryMirrors.MatchesGitBlob(Path.Combine(folder, entry.Name), entry.Sha));
        });
        await Task.WhenAll(titleCheck, firmwareCheck);
        if (!_closed) RefreshHomeUpdateNotice();
    }

    internal void SetApplicationUpdateOffer(AvaloniaRelease? offer, string status, bool dockerUpdateAvailable = false)
    {
        _applicationUpdateOffer = offer;
        _dockerUpdateAvailable = dockerUpdateAvailable;
        ApplicationInstallUpdate.IsVisible = offer != null;
        ApplicationInstallUpdate.Content = _text.Update_Show;
        HomeUpdateText.Text = ViewerBrand.DisplayName + ": " + status +
            (dockerUpdateAvailable ? Environment.NewLine + _text.Update_DockerImageHint : "");
        HomeInstallUpdate.Content = _text.Update_Show;
    }

    private void SetApplicationInstallEnabled(bool enabled)
    {
        HomeInstallUpdate.IsEnabled = enabled;
        ApplicationInstallUpdate.IsEnabled = enabled;
    }

    private JsonDocument ReadUpdateConfiguration(string resource)
    {
        using var stream = typeof(MainWindow).Assembly.GetManifestResourceStream(resource)
            ?? throw new InvalidDataException(_text.Update_ConfigurationMissing);
        return JsonDocument.Parse(stream);
    }

    private string ApplicationUpdateRepository()
    {
        using var manifest = ReadUpdateConfiguration("Viewer.PackageManifest.json");
        var source = manifest.RootElement.GetProperty("UpdateSources").EnumerateArray()
            .Select(value => value.GetString())
            .FirstOrDefault(value => value?.StartsWith("github:", StringComparison.Ordinal) == true);
        return source?[7..] ?? ExternalSources.Current.FirmwareHashes.Repository;
    }

    private string InstalledUpdateLabel(string installed) =>
        installed == _text.Component_NotInstalled || installed == _text.Component_CustomVersion
            ? installed.TrimEnd('.')
            : string.Format(_text.Update_InstalledVersion, installed.TrimStart('v'));

    private void InitializeApplicationUpdateRow()
    {
        var version = typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!
            .InformationalVersion.Split('+')[0];
        SetUpdateHeading(ApplicationUpdateHeading, ApplicationUpdateName, InstalledUpdateLabel(version));
        ApplicationUpdateActions.Children.Add(CreateReleaseButton(ApplicationUpdateRepository()));
        RefreshDataMigration();
        UpdateStatus.Text = _text.Status_Ready;
        _ = RefreshApplicationBackupsAsync();
    }

    private async Task RefreshApplicationBackupsAsync()
    {
        try
        {
            try
            {
                await Task.Run(() =>
                {
                    AvaloniaAppUpdater.RelocateCompletedStages(ApplicationInstallDirectory, ViewerDataDirectory.Root);
                    AvaloniaAppUpdater.ArchiveCompletedProgramBackups(ApplicationInstallDirectory, ViewerDataDirectory.Root);
                    AvaloniaAppUpdater.TrimCompletedStages(ApplicationInstallDirectory, ViewerDataDirectory.Root);
                    AvaloniaAppUpdater.CleanEmptyLegacyUpdateDirectory(ApplicationInstallDirectory, ViewerDataDirectory.Root);
                });
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                if (!_closed) LogSession("WARN", error.Message);
            }
            var state = await Task.Run(() => (
                HasRollback: (AvaloniaAppUpdater.GetRunningAppImage() ?? Environment.ProcessPath) is { } current &&
                    AvaloniaAppUpdater.FindRollback(current, ViewerDataDirectory.Root) != null,
                HasBackups: AvaloniaAppUpdater.CompletedStages(ApplicationInstallDirectory, ViewerDataDirectory.Root).Length > 0));
            if (_closed) return;
            ApplicationRollback.IsEnabled = state.HasRollback;
            ApplicationCleanup.IsEnabled = state.HasBackups;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!_closed) LogSession("WARN", error.Message);
        }
    }

    private void UpdateSettingsPageChanged(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(e.Source, SettingsPages) && ReferenceEquals(SettingsPages.SelectedItem, ProgramSettingsTab) &&
            ReferenceEquals(Workspace.SelectedItem, SettingsTab))
            RefreshProgramIntegrations();
        if (ReferenceEquals(e.Source, SettingsPages) && ReferenceEquals(SettingsPages.SelectedItem, UpdatesTab) && ApplicationRollback != null)
            _ = RefreshApplicationBackupsAsync();
    }

    private async void CleanApplicationUpdates(object? sender, RoutedEventArgs e)
    {
        if (_updateCancellation != null || _applicationUpdatePending) return;
        ApplicationCleanup.IsEnabled = false;
        try
        {
            var stages = await Task.Run(() => AvaloniaAppUpdater.CompletedStages(ApplicationInstallDirectory, ViewerDataDirectory.Root));
            if (_closed || stages.Length == 0) return;
            if (!await ConfirmPluginCleanupAsync(_text.Update_Cleanup,
                string.Format(_text.Update_CleanupConfirm, string.Join(Environment.NewLine, stages.Select(Path.GetFileName))),
                _text.Update_Cleanup) || _closed || _updateCancellation != null) return;
            using var workspaceJob = LockWorkspace(SettingsTab);
            await Task.Run(() => AvaloniaAppUpdater.CleanCompletedStages(ApplicationInstallDirectory, stages, ViewerDataDirectory.Root));
            if (!_closed) UpdateStatus.Text = _text.Status_Ready;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            if (!_closed) UpdateStatus.Text = error.Message;
        }
        finally { if (!_closed) await RefreshApplicationBackupsAsync(); }
    }

    private void RefreshUpdateDataSummaries()
    {
        DockerUpdateHint.IsVisible = SessionEnvironment.IsDockerContainer();
        var titleDb = TitleDbSources.Resolve(_preferences.TitleDbRepository);
        var region = TitleDbRegion;
        string CatalogStatus(string catalogRegion)
        {
            var path = TitleDbSources.CatalogPath(ApplicationDataPaths.TitleDb(ViewerDataDirectory.Root), titleDb, catalogRegion);
            return File.Exists(path)
                ? string.Format(_text.DataUpdate_TitleCatalogDate, catalogRegion, File.GetLastWriteTime(path).ToString("g",
                    System.Globalization.CultureInfo.GetCultureInfo(_text.CultureName)))
                : string.Format(_text.DataUpdate_TitleCatalogMissing, catalogRegion);
        }

        UpdateTitleDbSummary.Text = $"TitleDB - {titleDb.Repository}{Environment.NewLine}{CatalogStatus(region)}";
        if (region != TitleDbSources.FallbackRegion)
            UpdateTitleDbSummary.Text += Environment.NewLine + CatalogStatus(TitleDbSources.FallbackRegion);

        var firmwareVersion = InstalledDataStatus.LocalFirmwareVersion(ViewerDataDirectory.Root);
        var firmwareStatus = firmwareVersion == null ? _text.DataUpdate_NoLocalFirmware :
            string.Format(_text.DataUpdate_LocalFirmwareVersion, firmwareVersion);
        UpdateFirmwareSummary.Text = $"{_text.DataUpdate_Firmware} - {firmwareStatus}";
        RefreshUpdateExplorerSummary();
    }

    private async void UpdateFirmwareHashes(object? sender, RoutedEventArgs e)
    {
        if (_updateCancellation != null) return;
        var save = sender is Button { Tag: "Save" };
        using var workspaceJob = LockWorkspace(SettingsTab);
        using var cancellation = new CancellationTokenSource();
        _updateCancellation = cancellation;
        UpdateFirmwareActions.IsEnabled = UpdateCheckButton.IsEnabled = false;
        UpdateCancelButton.IsEnabled = true;
        UpdateStatus.Text = _text.DataUpdate_Working;
        try
        {
            var manifests = await new RepositoryMirrors().FirmwareManifestsAsync(
                ExternalSources.Current.FirmwareHashes, cancellation.Token);
            if (save)
                await Task.Run(() => Emignatik.NxFileViewer.Services.Integrity.FirmwareReferenceStore.Save(
                    manifests, ViewerDataDirectory.Root, cancellation.Token), cancellation.Token);
            if (_closed) return;
            RefreshUpdateDataSummaries();
            if (save)
            {
                SetUpdateMessage(UpdateFirmwareAvailable, null);
                RefreshHomeUpdateNotice();
            }
            UpdateStatus.Text = string.Format(save ? _text.DataUpdate_FirmwareSaved : _text.DataUpdate_FirmwareChecked, manifests.Count);
            var version = InstalledDataStatus.HighestFirmwareVersion(manifests.Values);
            if (!save && version != null)
                UpdateStatus.Text += " " + string.Format(_text.DataUpdate_OnlineFirmwareVersion, version);
        }
        catch (OperationCanceledException)
        {
            if (!_closed) UpdateStatus.Text = _text.Update_Cancelled;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or HttpRequestException or JsonException or UnauthorizedAccessException)
        {
            if (!_closed) UpdateStatus.Text = _text.Update_Failed + " " + ex.Message;
        }
        finally
        {
            _updateCancellation = null;
            if (!_closed)
            {
                UpdateFirmwareActions.IsEnabled = UpdateCheckButton.IsEnabled = true;
                UpdateCancelButton.IsEnabled = false;
            }
        }
    }

    internal static bool IsExplorerRegisteredForViewer(string? registeredExecutable, string? currentExecutable) =>
        !string.IsNullOrWhiteSpace(registeredExecutable) &&
        string.Equals(registeredExecutable, currentExecutable, StringComparison.OrdinalIgnoreCase);

    private void RefreshUpdateExplorerSummary()
    {
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            using var user = Emignatik.NxFileViewer.Services.FileAssociations.ExplorerRegistration.UserRegistry();
            using var config = user.OpenSubKey(Emignatik.NxFileViewer.Services.FileAssociations.ExplorerRegistration.ConfigurationKey);
            var active = IsExplorerRegisteredForViewer(config?.GetValue("Executable") as string, Environment.ProcessPath);
            UpdateExplorerSummary.IsVisible = active;
            UpdateExplorerSummary.Text = _text.Update_ExplorerRegistered;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            UpdateExplorerSummary.IsVisible = false;
        }
    }

    private static void SetUpdateHeading(TextBlock heading, string name, string suffix)
    {
        heading.Inlines!.Clear();
        heading.Inlines.Add(new global::Avalonia.Controls.Documents.Run(name) { FontWeight = global::Avalonia.Media.FontWeight.Bold });
        heading.Inlines.Add(new global::Avalonia.Controls.Documents.Run(" - " + suffix));
    }

    private async void CheckUpdates(object? sender, RoutedEventArgs e)
    {
        if (_updateCancellation != null) return;
        using var workspaceJob = ReferenceEquals(sender, UpdateCheckButton) ? LockWorkspace(SettingsTab) : null;
        using var cancellation = new CancellationTokenSource();
        _updateCancellation = cancellation;
        UpdateCheckButton.IsEnabled = false;
        UpdateCancelButton.IsEnabled = true;
        SetApplicationInstallEnabled(false);
        UpdateStatus.Text = _text.Update_Checking;
        try
        {
            var config = ExternalSources.Current;
            var components = new[]
            {
                (Name: ApplicationUpdateName, Repository: ApplicationUpdateRepository(), Path: Environment.ProcessPath, IsApplication: true),
                (Name: "NxNandManager", Repository: config.NandRepository, Path: EffectivePluginPath(NandGuiPath), IsApplication: false),
                (Name: "nicoboss/nsz", Repository: config.NszRepository, Path: EffectivePluginPath(NszCliPath), IsApplication: false),
                (Name: "NXPress", Repository: config.NxPressRepository, Path: ManagedNxPress().Executable, IsApplication: false),
                (Name: "nscb_rust", Repository: config.RustPackageRepository, Path: EffectivePluginPath(RustBackendPath), IsApplication: false),
                (Name: "NSCB Desktop", Repository: config.RustDesktopRepository, Path: EffectivePluginPath(RustDesktopPath), IsApplication: false)
            };
            var requests = GitHubUpdateRequests.For(null);
            var automatic = ReferenceEquals(sender, this);
            var docker = SessionEnvironment.IsDockerContainer();
            foreach (var component in components)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                if (!component.IsApplication && !PluginUpdateNames.Any(plugin =>
                    plugin.Name == component.Name && _preferences.IsPluginEnabled(plugin.Component))) continue;
                if (!Regex.IsMatch(component.Repository, @"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+$"))
                    throw new InvalidDataException(_text.Update_RepositoryInvalid);
                var installed = component.IsApplication
                    ? typeof(MainWindow).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!.InformationalVersion.Split('+')[0]
                    : ReadInstalledVersion(component.Path);
                UpdateRow row;
                AvaloniaRelease? x64Release = null;
                try
                {
                    var repository = component.Repository;
                    var endpoint = "https://api.github.com/repos/" + repository +
                        (component.IsApplication ? "/releases?per_page=30" : "/releases/latest");
                    GitHubUpdateResponse response;
                    try
                    {
                        response = await requests.GetAsync(endpoint, automatic, cancellation.Token);
                    }
                    catch (HttpRequestException error) when (component.IsApplication &&
                        error.StatusCode == System.Net.HttpStatusCode.NotFound && repository != ViewerUpdateService.Repository)
                    {
                        repository = ViewerUpdateService.Repository;
                        endpoint = "https://api.github.com/repos/" + repository + "/releases?per_page=30";
                        response = await requests.GetAsync(endpoint, automatic, cancellation.Token);
                    }
                    using var json = JsonDocument.Parse(response.Body);
                    var releases = component.IsApplication ? json.RootElement.EnumerateArray().ToArray() : new[] { json.RootElement };
                    var candidates = releases.Where(item => !item.GetProperty("draft").GetBoolean() &&
                            (_preferences.IncludePreReleases || !item.GetProperty("prerelease").GetBoolean()))
                        .OrderByDescending(item => component.IsApplication && AvaloniaAppUpdater.IsNxForgeRelease(item))
                        .ThenByDescending(item => AvaloniaAppUpdater.ParseVersion(AvaloniaAppUpdater.VersionFromTag(item.GetProperty("tag_name").GetString() ?? ""))).ToArray();
                    var release = candidates.FirstOrDefault(item => !component.IsApplication || (docker
                        ? AvaloniaAppUpdater.ParseVersion(AvaloniaAppUpdater.VersionFromTag(item.GetProperty("tag_name").GetString() ?? "")) != null
                        : SelectApplicationRelease(item, repository) != null));
                    if (component.IsApplication && CanSwitchUpdateToX64)
                        x64Release = AvaloniaAppUpdater.SelectX64SwitchRelease(candidates, repository, installed, ViewerDistribution.IsSelfContained);
                    if (release.ValueKind == JsonValueKind.Undefined)
                    {
                        row = new UpdateRow(installed, _text.Update_Current);
                    }
                    else
                    {
                        var latest = release.GetProperty("tag_name").GetString()!;
                        var newer = component.IsApplication ? AvaloniaAppUpdater.MeetsInstalledVersion(installed, AvaloniaAppUpdater.VersionFromTag(latest), ViewerBrand.IsNxForgeRelease, AvaloniaAppUpdater.IsNxForgeRelease(release))
                            : ViewerVersion.TryParse(installed, out var before) && ViewerVersion.TryParse(latest, out var after)
                                ? after.CompareTo(before) > 0 : !string.Equals(installed.TrimStart('v'), latest.TrimStart('v'), StringComparison.OrdinalIgnoreCase);
                        var status = installed == _text.Component_NotInstalled ? _text.Component_NotInstalled :
                            newer ? string.Format(_text.Update_Available, component.IsApplication && AvaloniaAppUpdater.IsNxForgeRelease(release)
                                ? "NXForge " + AvaloniaAppUpdater.VersionFromTag(latest) : latest) : _text.Update_Current;
                        row = new UpdateRow(installed, status)
                        {
                            ApplicationRelease = component.IsApplication && newer && !docker ? SelectApplicationRelease(release, repository) : null,
                            Available = newer && installed != _text.Component_NotInstalled
                        };
                    }
                }
                catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException)
                {
                    row = new UpdateRow(installed, ex.Message);
                }
                if (_closed) return;
                var statusMessage = row.ShowStatus ? row.Status : null;
                if (component.IsApplication)
                {
                    ApplicationSwitchToX64.Tag = x64Release;
                    ApplicationSwitchToX64.IsVisible = x64Release != null && row.ApplicationRelease?.RuntimeIdentifier != "win-x64";
                    SetUpdateMessage(ApplicationUpdateMessage, statusMessage, row.Available);
                    SetApplicationUpdateOffer(row.ApplicationRelease, row.Status, docker && row.Available);
                }
                else
                {
                    _pluginUpdateStatuses[component.Name] = statusMessage;
                    if (_pluginUpdateMessages.TryGetValue(component.Name, out var message))
                    {
                        if (row.Available) _availablePluginUpdates.Add(component.Name);
                        else _availablePluginUpdates.Remove(component.Name);
                        SetUpdateMessage(message, statusMessage, row.Available);
                    }
                }
                RefreshHomeUpdateNotice();
            }
            await CheckDataUpdatesAsync(requests, automatic, cancellation.Token);
            if (!_closed) UpdateStatus.Text = _text.Status_Ready;
        }
        catch (OperationCanceledException)
        {
            if (!_closed) UpdateStatus.Text = _text.Update_Cancelled;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidOperationException)
        {
            if (!_closed) UpdateStatus.Text = ex.Message;
        }
        finally
        {
            _updateCancellation = null;
            if (!_closed)
            {
                UpdateCheckButton.IsEnabled = true;
                UpdateCancelButton.IsEnabled = false;
                SetApplicationInstallEnabled(true);
            }
        }
    }

    private static AvaloniaRelease? SelectApplicationRelease(JsonElement release, string repository) =>
        AvaloniaAppUpdater.SelectApplicationPackage(release, repository, CurrentUpdateRuntime, ViewerDistribution.IsSelfContained,
            ViewerDataDirectory.IsAppImage, AvaloniaAppUpdater.GetRunningMacBundle() != null,
            AvaloniaAppUpdater.IsPortableUnixExecutable(Environment.ProcessPath) &&
                !ViewerDataDirectory.HasDataDirectoryOverride && ViewerDataDirectory.IsDedicatedLocation(ViewerDataDirectory.Root),
            preferWindowsX64: CanSwitchUpdateToX64);

    private Task<bool> ShowApplicationUpdateAsync(AvaloniaRelease release, bool switchToX64)
    {
        var (changelog, notices) = AvaloniaAppUpdater.SplitReleaseNotes(release.ReleaseNotes);
        var details = new StackPanel { Spacing = 8 };
        void AddSection(string heading, string content)
        {
            details.Children.Add(new TextBlock { Text = heading, FontWeight = global::Avalonia.Media.FontWeight.SemiBold });
            details.Children.Add(new SelectableTextBlock
            {
                Text = Regex.Replace(content, @"(?m)^#{1,6}[ \t]+", ""),
                TextWrapping = global::Avalonia.Media.TextWrapping.Wrap
            });
        }

        AddSection(_text.Update_Changelog, changelog.Length == 0 ? _text.Update_NoReleaseNotes : changelog);
        if (notices.Length > 0) AddSection(_text.Update_ReleaseNotices, notices);
        var message = switchToX64
            ? string.Format(release.SelfContained ? _text.Update_SwitchToX64Confirm : _text.Update_SwitchToX64ConfirmAvaloniaRuntime, release.Version)
            : string.Format(_text.Update_Available, release.Version);
        return ConfirmPluginCleanupAsync(_text.Update_Show, message, _text.Update_Install, _text.CancelAction, details);
    }

    private async void InstallApplicationUpdate(object? sender, RoutedEventArgs e)
    {
        if (_updateCancellation != null || sender is not Button button) return;
        if (SessionEnvironment.IsDockerContainer())
        {
            Workspace.SelectedItem = SettingsTab;
            SettingsPages.SelectedItem = UpdatesTab;
            UpdateStatus.Text = _text.Update_DockerImageHint;
            return;
        }
        var rollback = ReferenceEquals(button, ApplicationRollback);
        var switchToX64 = ReferenceEquals(button, ApplicationSwitchToX64);
        var release = switchToX64 ? button.Tag as AvaloniaRelease : _applicationUpdateOffer;
        switchToX64 = release?.RuntimeIdentifier == "win-x64" && CurrentUpdateRuntime == "win-x86";
        if ((!rollback && release == null) || (switchToX64 && !CanSwitchUpdateToX64)) return;
        if (!rollback && !await ShowApplicationUpdateAsync(release!, switchToX64)) return;
        if (_closed || _updateCancellation != null) return;
        Workspace.SelectedItem = SettingsTab;
        SettingsPages.SelectedItem = UpdatesTab;
        if (_batchCancellation != null || _extractionCancellation != null || _fileFirmwareCancellation != null || _mtpCancellation != null ||
            _nandCancellation != null || _contentReads > 0 || _renameBatchCancellation != null || _fileVerificationCancellation != null)
        {
            UpdateStatus.Text = _text.Update_FinishTasks;
            return;
        }
        if (!typeof(MainWindow).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().Any(value => value.Key == "ViewerSingleFile" && bool.TryParse(value.Value, out var single) && single))
        {
            UpdateStatus.Text = _text.Update_SingleFileRequired;
            return;
        }
        if (rollback && !await ConfirmPluginCleanupAsync(_text.Nsz_Rollback, _text.Update_RollbackConfirm, _text.Nsz_Rollback)) return;
        if (_closed || _updateCancellation != null) return;
        using var cancellation = new CancellationTokenSource();
        _updateCancellation = cancellation;
        _applicationUpdatePending = true;
        UpdateCheckButton.IsEnabled = false; UpdateCancelButton.IsEnabled = true;
        SetApplicationInstallEnabled(false);
        using var workspaceJob = LockWorkspace(SettingsTab);
        try
        {
            var worker = Environment.ProcessPath ?? throw new IOException(_text.Update_ExecutablePathUnavailable);
            var image = AvaloniaAppUpdater.GetRunningAppImage();
            var bundle = AvaloniaAppUpdater.GetRunningMacBundle();
            if (ViewerDataDirectory.IsAppImage && image == null) throw new IOException(_text.Update_AppImagePathUnavailable);
            var executable = image ?? worker;
            string job;
            if (rollback)
            {
                UpdateStatus.Text = _text.Nsz_Rollback;
                job = await Task.Run(() => AvaloniaAppUpdater.PrepareRollback(executable,
                    workerExecutable: image == null ? null : worker, dataRoot: ViewerDataDirectory.Root), cancellation.Token);
            }
            else
            {
                UpdateStatus.Text = _text.Update_Downloading;
                using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(15) };
                client.DefaultRequestHeaders.UserAgent.ParseAdd("NXForge-Updater/1.0");
                var nativeMigration = release!.NativeMigrationTarget;
                var stage = await AvaloniaAppUpdater.DownloadAsync(client, release, ApplicationInstallDirectory,
                    release.RuntimeIdentifier ?? CurrentUpdateRuntime, release.SelfContained,
                    cancellation.Token, image == null ?
                        (nativeMigration == AvaloniaAppUpdater.DefaultAppImageName ? nativeMigration : null) : Path.GetFileName(image),
                    macBundle: bundle != null || nativeMigration == AvaloniaAppUpdater.DefaultMacAppName,
                    dataRoot: ViewerDataDirectory.Root);
                cancellation.Token.ThrowIfCancellationRequested();
                job = nativeMigration != null
                    ? await Task.Run(() => AvaloniaAppUpdater.CreateNativeMigrationJob(stage, executable, CurrentUpdateRuntime, nativeMigration), cancellation.Token)
                    : bundle != null
                    ? await Task.Run(() => AvaloniaAppUpdater.CreateMacBundleJob(stage, bundle, worker, CurrentUpdateRuntime), cancellation.Token)
                    : AvaloniaAppUpdater.CreateJob(stage, executable, workerExecutable: image == null ? null : worker);
            }
            cancellation.Token.ThrowIfCancellationRequested();
            UpdateStatus.Text = _text.Update_Installing;
            AvaloniaAppUpdater.StartWorker(job, ApplicationInstallDirectory, ViewerDataDirectory.Root);
            if (global::Avalonia.Application.Current?.ApplicationLifetime is global::Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime desktop) desktop.Shutdown();
        }
        catch (OperationCanceledException) { UpdateStatus.Text = _text.Update_Cancelled; }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidDataException or UnauthorizedAccessException or JsonException or System.Xml.XmlException or InvalidOperationException or System.ComponentModel.Win32Exception)
        { UpdateStatus.Text = error.Message; }
        finally
        {
            _applicationUpdatePending = false;
            _updateCancellation = null;
            if (!_closed)
            {
                UpdateCheckButton.IsEnabled = true;
                UpdateCancelButton.IsEnabled = false;
                SetApplicationInstallEnabled(true);
            }
        }
    }

    private string ReadInstalledVersion(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || !File.Exists(path)) return _text.Component_NotInstalled;
        var directory = Path.GetDirectoryName(Path.GetFullPath(path));
        for (var depth = 0; depth < 3 && directory != null; depth++, directory = Path.GetDirectoryName(directory))
        {
            var state = Path.Combine(directory, "installation.json");
            if (!File.Exists(state)) continue;
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(state));
                if (json.RootElement.TryGetProperty("Version", out var value)) return value.GetString() ?? _text.Component_CustomVersion;
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        return FileVersionInfo.GetVersionInfo(path).ProductVersion ?? _text.Component_CustomVersion;
    }

    private void CancelUpdateCheck(object? sender, RoutedEventArgs e) => _updateCancellation?.Cancel();

    private Button CreateReleaseButton(string repository)
    {
        var button = new Button { Content = _text.Update_GitHubReleases, Tag = "https://github.com/" + repository + "/releases" };
        button.Click += OpenUpdateRelease;
        return button;
    }

    private static void SetUpdateMessage(TextBlock text, string? message, bool available = false)
    {
        text.Text = message;
        text.IsVisible = !string.IsNullOrWhiteSpace(message);
        text.Classes.Set("update-available", available);
    }

    private void OpenUpdateRelease(object? sender, RoutedEventArgs e)
    {
        if ((sender as Button)?.Tag is not string url) return;
        try { using var process = Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        { UpdateStatus.Text = ex.Message; }
    }
}
