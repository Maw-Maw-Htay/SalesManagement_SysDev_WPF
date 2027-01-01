using System.Diagnostics;
using System.IO;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Data.SqlClient;
using Microsoft.Win32;

namespace SalesManagement_SysDev;

public sealed partial class F_OrderManagement
{
    private const string ExportSettingsKey = @"HKEY_CURRENT_USER\Software\SalesManagement_SysDev";
    private const string ExportDirectoryValue = "OrderExportDirectory";
    private OrderExportDialog? orderExportDialog;
    private Action? removeExportOverlay;
    private CancellationTokenSource? exportCountsCancellation;
    private CancellationTokenSource? orderExportCancellation;
    private string? lastExportDirectory;

    private async void SaveOrders()
    {
        if (!viewModel.SaveCommand.CanExecute(null) || appliedOrderRequest is not { } currentList || orderExportDialog != null) return;
        viewModel.SetExportNotice();
        OrderExportActor actor;
        try { actor = OrderExportActor.Capture(); }
        catch (OrderExportException exception)
        {
            viewModel.SetExportNotice(error: exception.Message);
            return;
        }

        orderFileButton.ContextMenu.IsOpen = false;
        CloseRowMenu();
        customerSuggestionPopup.IsOpen = false;
        employeeSuggestionPopup.IsOpen = false;
        var owner = Window.GetWindow(orderRoot) ?? NavigationOwner ?? this;
        var selectedOrderIds = viewModel.SelectedOrderIds.ToArray();
        var selectedDraftIds = viewModel.SelectedDraftIds.ToArray();
        var selectedCount = currentList.Tab == OrderStatusTab.Draft ? selectedDraftIds.Length : selectedOrderIds.Length;
        var scope = selectedCount > 0 ? OrderExportScope.Selected : OrderExportScope.SearchResults;
        var request = new OrderExportRequest(currentList, scope, selectedOrderIds, selectedDraftIds, actor);
        var dialog = new OrderExportDialog(new OrderExportSettingsViewModel(currentList.Tab, selectedCount, request.Scope));
        orderExportDialog = dialog;
        dialog.DismissRequested += () => CloseOrderExportSettings();
        dialog.SaveRequested += () => SaveOrderFile(dialog, request, owner);
        if (orderRoot.Parent is Grid surface)
        {
            removeExportOverlay = () => { surface.Children.Remove(dialog); orderRoot.IsEnabled = true; };
            orderRoot.IsEnabled = false;
            surface.Children.Add(dialog);
        }
        else
        {
            orderExportDialog = null;
            viewModel.SetExportNotice(error: "保存設定を表示できません。受注一覧を開き直してください。");
            return;
        }
        viewModel.SaveCommand.Refresh();

        using var cancellation = new CancellationTokenSource();
        exportCountsCancellation = cancellation;
        try
        {
            var counts = await OrderExportService.ReadCountsAsync(currentList, actor, cancellation.Token);
            if (orderExportDialog == dialog) dialog.Settings.SetCounts(counts);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            Trace.TraceError("保存対象の取得に失敗しました: {0}", exception);
            if (orderExportDialog == dialog) dialog.Settings.SetCountError(ExportErrorMessage(exception));
        }
        finally
        {
            if (exportCountsCancellation == cancellation) exportCountsCancellation = null;
        }
    }

    private void CloseOrderExportSettings(bool restoreFocus = true)
    {
        if (orderExportDialog == null) return;
        orderExportDialog = null;
        exportCountsCancellation?.Cancel();
        exportCountsCancellation = null;
        removeExportOverlay?.Invoke();
        removeExportOverlay = null;
        viewModel.SaveCommand.Refresh();
        if (restoreFocus) orderFileButton.Focus();
    }

    private async void SaveOrderFile(OrderExportDialog dialog, OrderExportRequest request, Window owner)
    {
        var settings = dialog.Settings;
        if (orderExportDialog != dialog || !settings.CanSave || viewModel.IsExporting) return;
        settings.IsChoosingFile = true;
        settings.Error = null;
        try
        {
            if (isHistoryView || appliedOrderRequest != request.List)
                throw new OrderExportException("受注一覧が更新されました。表示中の一覧から保存し直してください。");
            var format = settings.Format;
            var content = settings.Content;
            var exportRequest = request with { Scope = settings.Scope };
            OrderExportService.ValidateSettings(exportRequest, format, content);
            request.Actor.EnsureCurrent();
            var exportDate = DateTime.Now;
            var extension = OrderExportService.Extension(format);
            var choice = ManagementExportFiles.ChooseFile(owner, "受注データを保存",
                $"受注データ_{exportDate:yyyyMMdd}{extension}", format, lastExportDirectory ?? ReadExportDirectory());
            if (choice == null || orderExportDialog != dialog) return;
            var (destination, allowOverwrite) = choice.Value;

            viewModel.IsExporting = true;
            CloseOrderExportSettings();
            await ExportFileAsync(exportRequest, destination, format, content, allowOverwrite, exportDate);
        }
        catch (Exception exception)
        {
            Trace.TraceError("受注データの保存を開始できませんでした: {0}", exception);
            if (orderExportDialog == dialog) settings.Error = ExportErrorMessage(exception);
        }
        finally { settings.IsChoosingFile = false; }
    }

    private async Task ExportFileAsync(OrderExportRequest request, string destination, OrderExportFormat format,
        OrderExportContent content, bool allowOverwrite, DateTime exportDate)
    {
        using var cancellation = new CancellationTokenSource();
        orderExportCancellation = cancellation;
        try
        {
            var job = Task.Run(async () =>
            {
                await OrderExportService.SaveAsync(request, destination, format, allowOverwrite, exportDate, cancellation.Token, content).ConfigureAwait(false);
                RememberExportDirectory(Path.GetDirectoryName(destination)!);
            }, cancellation.Token);
            if (await Task.WhenAny(job, Task.Delay(300, cancellation.Token)) != job && !cancellation.IsCancellationRequested)
                viewModel.ShowExportProgress = true;
            await job;

            lastExportDirectory = Path.GetDirectoryName(destination);
            if (orderRoot.IsLoaded) viewModel.SetExportNotice(destination);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (Exception exception)
        {
            Trace.TraceError("受注データの出力に失敗しました: {0}", exception);
            if (orderRoot.IsLoaded) viewModel.SetExportNotice(error: ExportErrorMessage(exception));
        }
        finally
        {
            viewModel.ShowExportProgress = false;
            viewModel.IsExporting = false;
            orderExportCancellation = null;
        }
    }

    private static string ExportErrorMessage(Exception error) => ManagementExportFiles.ErrorMessage(error);

    private static string? ReadExportDirectory()
    {
        try { return Registry.GetValue(ExportSettingsKey, ExportDirectoryValue, null) as string; }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException) { return null; }
    }

    private static void RememberExportDirectory(string path)
    {
        try { Registry.SetValue(ExportSettingsKey, ExportDirectoryValue, path); }
        catch (Exception ex) when (ex is SecurityException or UnauthorizedAccessException or IOException)
        { Trace.TraceWarning("前回の保存先を記録できませんでした: {0}", ex); }
    }

    private void CancelOrderExport(object sender, RoutedEventArgs e) => orderExportCancellation?.Cancel();
    private void DismissOrderExportNotice(object sender, RoutedEventArgs e) => viewModel.SetExportNotice();
    private void OpenExportFolder(object sender, RoutedEventArgs e) => OpenExportPath(Path.GetDirectoryName(viewModel.ExportedPath));
    private void OpenExportFile(object sender, RoutedEventArgs e) => OpenExportPath(viewModel.ExportedPath);

    private void OpenExportPath(string? path)
    {
        if (path == null) return;
        try { ManagementExportFiles.OpenPath(path); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("保存先を開けませんでした: {0}", ex);
            viewModel.SetExportNotice(error: "保存済みのファイルまたは保存場所を開けませんでした。移動や削除がないか確認してください。");
        }
    }
}
