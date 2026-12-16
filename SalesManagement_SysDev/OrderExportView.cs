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

        if (request.Scope == OrderExportScope.Selected)
        {
            dialog.Settings.SetCounts(new OrderExportCounts(0));
            return;
        }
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
            if (settings.Scope != request.Scope)
                throw new OrderExportException("保存対象が変更されました。受注一覧から保存し直してください。");
            OrderExportService.ValidateSettings(request, format, content);
            request.Actor.EnsureCurrent();
            var exportDate = DateTime.Now;
            var extension = OrderExportService.Extension(format);
            var picker = new SaveFileDialog
            {
                Title = "受注データを保存",
                FileName = $"受注データ_{exportDate:yyyyMMdd}{extension}",
                Filter = $"{OrderExportService.FormatName(format)} ファイル (*{extension})|*{extension}",
                DefaultExt = extension,
                AddExtension = true,
                CheckPathExists = true,
                OverwritePrompt = true,
                ValidateNames = true
            };
            var directory = lastExportDirectory ?? ReadExportDirectory();
            if (directory != null && Path.IsPathFullyQualified(directory)) picker.InitialDirectory = directory;
            var allowOverwrite = false;
            picker.FileOk += (_, _) => allowOverwrite = File.Exists(picker.FileName);
            if (picker.ShowDialog(owner) != true || orderExportDialog != dialog) return;
            var destination = OrderExportService.ValidatePath(picker.FileName, format);

            viewModel.IsExporting = true;
            CloseOrderExportSettings();
            await ExportFileAsync(request, destination, format, content, allowOverwrite, exportDate);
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

    private static string ExportErrorMessage(Exception error) => error switch
    {
        OrderExportException => error.Message,
        DirectoryNotFoundException => "保存先のフォルダーが見つかりません。別の保存先を指定してください。",
        PathTooLongException => "ファイル名または保存先のパスが長すぎます。短い名前を指定してください。",
        UnauthorizedAccessException or SecurityException => "保存先に書き込めません。既存のファイルを開いている場合は閉じ、保存先の権限を確認してください。",
        IOException io when (io.HResult & 0xffff) is 32 or 33 => "ファイルを別のアプリで使用しています。閉じてから保存し直してください。",
        IOException io when (io.HResult & 0xffff) is 39 or 112 => "保存先の空き容量が不足しています。空き容量を確認してください。",
        IOException io when (io.HResult & 0xffff) is 80 or 183 => "同じ名前のファイルが作成されました。名前を変更するか、保存し直してください。",
        IOException => "ファイルを書き込めませんでした。保存先とファイルの状態を確認してください。",
        SqlException => "受注データを取得できませんでした。データベースの接続を確認してください。",
        _ => "保存処理でエラーが発生しました。表示中の一覧から保存し直してください。"
    };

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
        try { using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning("保存先を開けませんでした: {0}", ex);
            viewModel.SetExportNotice(error: "保存済みのファイルまたは保存場所を開けませんでした。移動や削除がないか確認してください。");
        }
    }
}
