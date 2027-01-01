using System.IO;
using System.Windows;

namespace SalesManagement_SysDev;

internal delegate (string Path, bool Overwrite)? InventoryReportFilePicker(Window owner, string title, string filename, OrderExportFormat format, string? directory);

public partial class InventoryManagementView
{
    internal InventoryReportFilePicker PickReportFile { get; set; } = ManagementExportFiles.ChooseFile;
    private OrderExportDialog? reportDialog;
    private CancellationTokenSource? reportCancellation;
    private string? reportDirectory;
    internal Func<InventoryFilters, IReadOnlyCollection<int>, InventoryReportActor, CancellationToken, Task<InventoryReportData>> ReadReports { get; set; } = InventoryReports.ReadAsync;

    private void Export_Click(object sender, RoutedEventArgs e) => OpenReportSettings(false);
    private void Print_Click(object sender, RoutedEventArgs e) => OpenReportSettings(true);
    internal async void OpenReportSettings(bool print)
    {
        if (!ViewModel.CanOpenReports || reportDialog != null || ViewModel.ExportFilters is not { } filters) return;
        CloseMenu(); ViewModel.SetExportNotice();
        InventoryReportActor actor;
        try { actor = InventoryReportActor.Capture(); }
        catch (Exception error) { ViewModel.SetExportNotice(error: error.Message); return; }
        var selected = ViewModel.SelectedRows.Select(x => x.ProductId).ToArray();
        var settings = new InventoryExportSettings(print);
        var dialog = new OrderExportDialog(settings);
        reportDialog = dialog;
        var cancellation = new CancellationTokenSource(); reportCancellation = cancellation;
        dialog.DismissRequested += () => CloseReportSettings();
        dialog.SaveRequested += () => SaveReportAsync(dialog, settings, filters, selected, actor, print, cancellation);
        InventoryBody.IsEnabled = false;
        System.Windows.Controls.Panel.SetZIndex(dialog, 30); InventorySurface.Children.Add(dialog);
        try
        {
            var data = await ReadReports(filters, selected, actor, cancellation.Token);
            if (reportDialog == dialog) settings.SetData(data);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error) { if (reportDialog == dialog) settings.Error = ReportError(error); }
        finally
        {
            if (reportDialog != dialog && !ViewModel.IsExporting)
            {
                if (ReferenceEquals(reportCancellation, cancellation)) reportCancellation = null;
                cancellation.Dispose();
            }
        }
    }

    private void CloseReportSettings(bool cancel = true)
    {
        if (reportDialog == null) return;
        if (cancel) reportCancellation?.Cancel();
        InventorySurface.Children.Remove(reportDialog); reportDialog = null;
        InventoryBody.IsEnabled = true; InventoryFileButton.Focus();
    }

    private async void SaveReportAsync(OrderExportDialog dialog, InventoryExportSettings settings, InventoryFilters filters,
        int[] selected, InventoryReportActor actor, bool print, CancellationTokenSource cancellation)
    {
        if (reportDialog != dialog || !settings.CanSave || ViewModel.IsExporting) return;
        settings.IsChoosingFile = true; settings.Error = null;
        try
        {
            var rows = settings.Rows;
            if (rows.Count == 0) return;
            var kind = settings.Report; var format = settings.Format; var created = DateTime.Now;
            if (!InventoryReports.Supports(kind, format)) throw new OrderExportException("対応するファイル形式を選んでください。");
            var owner = Window.GetWindow(this);
            if (owner == null) return;
            var definition = InventoryReports.Definition(kind, rows.Select(x => InventoryReports.Cells(x, kind)).ToArray(), created, settings.ScopeText);
            if (print)
            {
                var current = await ReadReports(filters, selected, actor, cancellation.Token);
                if (reportDialog != dialog || cancellation.IsCancellationRequested) return;
                settings.SetData(current); rows = settings.Rows;
                if (rows.Count == 0) return;
                definition = InventoryReports.Definition(kind, rows.Select(x => InventoryReports.Cells(x, kind)).ToArray(), created, settings.ScopeText);
                actor.Verify(); ViewModel.IsExporting = true; CloseReportSettings(false);
                var preview = new OrderListPrintPreviewWindow(area => ManagementTableReport.Create(definition, area, cancellation.Token), definition.Title, rows.Count)
                    { Owner = owner, BeforePrint = actor.Verify };
                preview.ShowDialog();
                return;
            }
            var choice = PickReportFile(owner, definition.Title + "を保存",
                $"{definition.Title}_{created:yyyyMMdd_HHmmss}{ManagementExportFiles.Extension(format)}", format, reportDirectory);
            if (choice == null || reportDialog != dialog || cancellation.IsCancellationRequested) return;
            var latest = await ReadReports(filters, selected, actor, cancellation.Token);
            if (reportDialog != dialog || cancellation.IsCancellationRequested) return;
            settings.SetData(latest); rows = settings.Rows;
            if (rows.Count == 0) return;
            actor.EnsureCurrent(); ViewModel.IsExporting = true; CloseReportSettings(false);
            var (path, overwrite) = choice.Value;
            var job = Task.Run(() => ManagementExportFiles.WriteAtomicallyAsync(path, overwrite,
                stream => InventoryReports.WriteAsync(stream, kind, format, rows, created, settings.ScopeText, cancellation.Token),
                actor.Verify, cancellation.Token), cancellation.Token);
            if (await Task.WhenAny(job, Task.Delay(300, cancellation.Token)) != job && !cancellation.IsCancellationRequested)
                ViewModel.ShowExportProgress = true;
            await job;
            reportDirectory = Path.GetDirectoryName(path);
            if (IsLoaded) ViewModel.SetExportNotice(path);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception error)
        {
            if (reportDialog == dialog) settings.Error = ReportError(error);
            else if (IsLoaded) ViewModel.SetExportNotice(error: ReportError(error));
        }
        finally
        {
            settings.IsChoosingFile = false; ViewModel.IsExporting = false; ViewModel.ShowExportProgress = false;
            if (reportDialog != dialog) { if (ReferenceEquals(reportCancellation, cancellation)) reportCancellation = null; cancellation.Dispose(); }
        }
    }
    private static string ReportError(Exception error) => error is UnauthorizedAccessException ? error.Message
        : ManagementExportFiles.ErrorMessage(error, "在庫データ");
    private void OpenReportPath(string? path)
    {
        if (path == null) return;
        try { ManagementExportFiles.OpenPath(path); }
        catch (Exception) { ViewModel.SetExportNotice(error: "保存済みのファイルまたは保存場所を開けませんでした。"); }
    }
}
