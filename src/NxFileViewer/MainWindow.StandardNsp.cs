using System;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using global::Avalonia.Threading;
using LibHac.Common;
using LibHac.Common.Keys;

namespace NxFileViewer.Avalonia;

public partial class MainWindow
{
    private static string StandardNspText(string german, string english) =>
        CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "de" ? german : english;

    private async void CheckStandardNspClicked(object? sender, RoutedEventArgs e) => await RunStandardNsp(false);

    private async void RebuildStandardNspClicked(object? sender, RoutedEventArgs e) => await RunStandardNsp(true);

    private async Task RunStandardNsp(bool rebuild)
    {
        if (!_preferences.SharedSettings.EnableStandardNsp || _openedPath is not { } path || _overviewPackage?.Type != "NSP" || _workspaceJobs.Count > 0) return;
        if (_keysPath is not { } keys)
        {
            StatusText.Text = StandardNspText("StandardNSP benötigt prod.keys.", "StandardNSP requires prod.keys.");
            return;
        }

        using var job = LockWorkspace(FileTab);
        using var cancellation = new CancellationTokenSource();
        var version = _openVersion;
        _fileVerificationCancellation = cancellation;
        StandardNspButton.IsEnabled = VerifyFileButton.IsEnabled = false;
        VerifyFileCancelButton.IsVisible = VerifyFileCancelButton.IsEnabled = true;
        try
        {
            string? output = null;
            if (rebuild)
            {
                output = await PickStandardNspOutput(path);
                if (output == null) return;
            }

            StatusText.Text = StandardNspText("StandardNSP wird geprüft…", "Checking StandardNSP…");
            FileStatusProgress.IsIndeterminate = FileStatusProgress.IsVisible = true;
            var progress = new Progress<string>(name =>
            {
                if (!_closed && version == _openVersion && ReferenceEquals(_fileVerificationCancellation, cancellation))
                    StatusText.Text = $"StandardNSP · {name}";
            });
            var result = await Task.Run(() => StandardNsp.Run(path, keys, output, cancellation.Token, progress, signed => PickStandardNspReference(signed, cancellation)));
            if (_closed || version != _openVersion) return;

            var summary = result.Differences.Count == 0
                ? StandardNspText("StandardNSP-konform", "StandardNSP compliant")
                : StandardNspText("StandardNSP-Abweichungen (normalisierbar)", "StandardNSP differences (can be normalized)");
            StatusText.Text = result.OutputHash == null
                ? (result.Differences.Count == 0 ? summary : $"{summary} · {result.Differences[0]}")
                : $"{StandardNspText("StandardNSP gespeichert", "StandardNSP saved")} · SHA-256 {result.OutputHash}";
            LogFileSection(_openedDisplayPath ?? path, new[] { ("INFO", summary) }
                .Concat(result.Differences.Select(message => ("WARN", message)))
                .Concat(result.OutputHash == null ? [] : new[] { ("INFO", $"{output} · SHA-256 {result.OutputHash}") }));
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed && version == _openVersion) StatusText.Text = _text.Log_NcasIntegrityCanceled;
        }
        catch (Exception error) when (IsContentError(error) || error is OverflowException)
        {
            if (_closed || version != _openVersion) return;
            var summary = error is MissingKeyException
                ? StandardNspText("StandardNSP unvollständig geprüft", "StandardNSP check incomplete")
                : StandardNspText("StandardNSP-Prüfung fehlgeschlagen", "StandardNSP check failed");
            StatusText.Text = $"{summary} · {error.Message}";
            LogFileSection(_openedDisplayPath ?? path, [("ERROR", StatusText.Text)]);
        }
        finally
        {
            _fileVerificationCancellation = null;
            if (!_closed)
            {
                StandardNspButton.IsEnabled = true;
                VerifyFileButton.IsEnabled = _openedPath != null && _overviewPackage is { Type: not "NRO" };
                VerifyFileCancelButton.IsVisible = VerifyFileCancelButton.IsEnabled = false;
                FileStatusProgress.IsVisible = false;
            }
        }
    }

    private async Task<string?> PickStandardNspOutput(string path)
    {
        var file = await StorageProvider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = StandardNspText("StandardNSP speichern", "Save StandardNSP"),
            SuggestedFileName = Path.GetFileNameWithoutExtension(path) + ".standard.nsp",
            DefaultExtension = "nsp",
            FileTypeChoices = [new FilePickerFileType("NSP") { Patterns = ["*.nsp"] }]
        });
        var output = file?.TryGetLocalPath();
        if (output != null && File.Exists(output)) throw new IOException(StandardNspText(
            "Für den Neuaufbau einen freien Dateinamen wählen.", "Choose an unused filename for the rebuilt NSP."));
        return output;
    }

    private Task<string?> PickStandardNspReference(bool signedTicket, CancellationTokenSource cancellation) => Dispatcher.UIThread.InvokeAsync(async () =>
    {
        cancellation.Token.ThrowIfCancellationRequested();
        var files = await StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = signedTicket
                ? StandardNspText("Referenz-NSP mit signiertem Update-Ticket auswählen", "Select reference NSP with signed update ticket")
                : StandardNspText("StandardNSP oder Common-Zertifikat auswählen", "Select a StandardNSP or common certificate"),
            FileTypeFilter = signedTicket ? [new FilePickerFileType("NSP") { Patterns = ["*.nsp"] }]
                : [new FilePickerFileType("NSP / CERT") { Patterns = ["*.nsp", "*.cert"] }]
        });
        var reference = files.FirstOrDefault()?.TryGetLocalPath();
        if (reference == null) cancellation.Cancel();
        return reference;
    });

    private async Task RunBatchStandardNsp(BatchRow[] rows, bool rebuild)
    {
        if (!_preferences.SharedSettings.EnableStandardNsp || _workspaceJobs.Count > 0 || _batchCancellation != null || _mtpCancellation != null) return;
        if (_keysPath is not { } keys)
        {
            StatusText.Text = StandardNspText("StandardNSP benötigt prod.keys.", "StandardNSP requires prod.keys.");
            return;
        }

        using var job = LockWorkspace(BatchTab);
        using var cancellation = new CancellationTokenSource();
        _batchCancellation = cancellation;
        SetBatchBusy(true);
        BatchProgress.IsIndeterminate = false;
        BatchProgress.Maximum = rows.Length;
        try
        {
            foreach (var row in rows)
            {
                cancellation.Token.ThrowIfCancellationRequested();
                StatusText.Text = $"StandardNSP · {row.FileName}";
                string summary;
                try
                {
                    var output = rebuild ? await PickStandardNspOutput(row.FileName) : null;
                    if (rebuild && output == null) cancellation.Cancel();
                    cancellation.Token.ThrowIfCancellationRequested();

                    var result = await Task.Run(() => StandardNsp.Run(
                        MaterializeBatchSource(row.Path, cancellation.Token), keys, output, cancellation.Token,
                        selectReference: signed => PickStandardNspReference(signed, cancellation)));
                    if (_closed) return;
                    summary = result.Differences.Count == 0
                        ? StandardNspText("Konform", "Compliant")
                        : StandardNspText("Normalisierbare Abweichungen", "Normalizable differences");
                    StatusText.Text = result.OutputHash == null
                        ? $"{row.FileName} · StandardNSP · {summary}"
                        : $"{StandardNspText("StandardNSP gespeichert", "StandardNSP saved")} · SHA-256 {result.OutputHash}";
                    LogFileSection(row.DisplayPath, new[] { ("INFO", StatusText.Text) }
                        .Concat(result.Differences.Select(message => ("WARN", message)))
                        .Concat(output == null ? [] : new[] { ("INFO", output) }));
                }
                catch (Exception error) when (IsContentError(error) || error is OverflowException)
                {
                    if (_closed) return;
                    summary = error is MissingKeyException
                        ? StandardNspText("Unvollständig geprüft", "Check incomplete")
                        : StandardNspText("Prüfung fehlgeschlagen", "Check failed");
                    StatusText.Text = $"StandardNSP · {row.FileName} · {error.Message}";
                    LogFileSection(row.DisplayPath, [("ERROR", StatusText.Text)]);
                    if (rebuild)
                    {
                        BatchProgress.Value++;
                        continue;
                    }
                }

                for (var index = 0; index < _batchRows.Count; index++)
                {
                    var current = _batchRows[index];
                    if (current.Path == row.Path) _batchRows[index] = current with { StandardNspStatus = summary };
                }
                RefreshBatchFilter();
                BatchProgress.Value++;
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            if (!_closed) StatusText.Text = _text.Log_NcasIntegrityCanceled;
        }
        finally
        {
            _batchCancellation = null;
            ClearBatchExtraction();
            if (_closed) ResetBatchWorkingFiles();
            else SetBatchBusy(false);
        }
    }

}
