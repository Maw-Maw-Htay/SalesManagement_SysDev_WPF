using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.IO;
using System.Text;
using Microsoft.Win32;

namespace SalesManagement_SysDev;

public partial class SalesManagementView : UserControl
{
    private readonly ManagementSelectionPresenter<SalesRow> selection;

    private void BusinessHistory_Click(object sender, RoutedEventArgs e) => BusinessHistoryWindow.OpenFor(this, "売上管理");

    private SalesManagementViewModel ViewModel => (SalesManagementViewModel)DataContext;

    public SalesManagementView() : this(new SalesManagementViewModel()) { }

    internal SalesManagementView(SalesManagementViewModel model)
    {
        InitializeComponent();
        DataContext = model;
        selection = new(SalesGrid, ViewModel, () => ViewModel.Rows, row => row.Data.Id, row => row.IsSelectable,
            row => { OpenDetail(row); return Task.CompletedTask; }, selected: row => row.IsSelected, setSelected: (row, value) => row.IsSelected = value,
            clear: ViewModel.ClearSelection, totalCount: () => ViewModel.SelectedCount, canInteract: () => ViewModel.CanReload, noun: "売上");
        SelectionToolbar.ObserveSelection(selection, () => ViewModel.CanHideSelected, () => ViewModel.CanHideSales && ViewModel.CanReload, grid: SalesGrid, context: ViewModel);
        ViewModel.IsFiltersExpanded = false;
        SalesGrid.Columns[0].Visibility = ViewModel.CanHideSales ? Visibility.Visible : Visibility.Collapsed;
        AnalyticsScreen.BackRequested += (_, _) => ShowSalesList();
        Unloaded += (_, _) => ViewModel.Dispose();
    }

    private void ClearQuickSearch_Click(object sender, RoutedEventArgs e) { ViewModel.Keyword = ""; QuickSearch.Focus(); }
    private void ToggleFilters_Click(object sender, RoutedEventArgs e) => ViewModel.ToggleFilters();
    private void ClearConditions_Click(object sender, RoutedEventArgs e) => ViewModel.ClearConditions();
    private async void Reload_Click(object sender, RoutedEventArgs e) => await ViewModel.LoadAsync();
    private void ClearSelection_Click(object sender, RoutedEventArgs e) => ViewModel.ClearSelection();

    private void Analytics_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanOpenAnalytics) return;
        AnalyticsScreen.UpdateSalesSnapshot(ViewModel.GetAnalyticsSalesSnapshot());
        SalesListScreen.Visibility = Visibility.Collapsed;
        AnalyticsScreen.Visibility = Visibility.Visible;
    }

    private void ShowSalesList()
    {
        AnalyticsScreen.Visibility = Visibility.Collapsed;
        SalesListScreen.Visibility = Visibility.Visible;
    }

    private async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.TryGetExportCriteria(out var criteria, out var tab, out var error))
        {
            F_OrderNotice.Show(Window.GetWindow(this), "CSV出力", string.IsNullOrWhiteSpace(error)
                ? "売上情報を出力する権限がありません。" : error, OrderNoticeKind.Warning);
            return;
        }

        var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            DefaultExt = ".csv",
            AddExtension = true,
            FileName = $"Sales_{DateTime.Now.ToString("yyyyMMdd_HHmmss", System.Globalization.CultureInfo.InvariantCulture)}.csv"
        };
        if (dialog.ShowDialog(Window.GetWindow(this)) != true) return;

        var destination = dialog.FileName;
        var directory = Path.GetDirectoryName(Path.GetFullPath(destination))!;
        var temporary = Path.Combine(directory, $".{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                8192, FileOptions.Asynchronous))
            await using (var writer = new StreamWriter(stream, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true)))
            {
                await Task.Run(() => SalesService.WriteCsvAsync(criteria, tab, writer));
                await writer.FlushAsync();
            }
            File.Move(temporary, destination, overwrite: true);
            F_OrderNotice.Show(Window.GetWindow(this), "CSV出力完了", $"CSVを保存しました。\n{destination}", OrderNoticeKind.Success);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Sales CSV export failed: {ex}");
            F_OrderNotice.Show(Window.GetWindow(this), "CSV出力失敗",
                "CSVを保存できませんでした。保存先へのアクセス権を確認してください。", OrderNoticeKind.Error);
        }
        finally
        {
            try { File.Delete(temporary); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    private void OpenDetail_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is SalesRow row) OpenDetail(row);
    }

    private void SalesGrid_DoubleClick(object sender, MouseButtonEventArgs e)
    {
        if (IsInsideActionControl(e.OriginalSource as DependencyObject)) return;
        if (SalesGrid.SelectedItem is SalesRow row) OpenDetail(row);
    }

    private async void OpenDetail(SalesRow row)
    {
        SalesDetail? detail;
        try { detail = await Task.Run(() => SalesService.GetDetail(row.Data.Id)); }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Sales detail load failed: {ex}");
            F_OrderNotice.Show(Window.GetWindow(this), "売上詳細", "売上情報を取得できませんでした。データベースの接続状態を確認してください。", OrderNoticeKind.Warning);
            return;
        }
        if (detail == null)
        {
            F_OrderNotice.Show(Window.GetWindow(this), "売上詳細", "売上が存在しないか、参照できる営業所の範囲外です。", OrderNoticeKind.Warning);
            return;
        }

        var dialog = new F_SaleDetail(detail, ViewModel.CanHideSales, Window.GetWindow(this));
        dialog.ShowDialog();
        if (dialog.HideRequested) await HideRowAsync(row);
    }

    private async void HideSelected_Click(object sender, RoutedEventArgs e)
    {
        if (!ViewModel.CanHideSales || !ViewModel.CanReload) return;
        if (!SelectionToolbar.ValidateHide("売上", ViewModel.SelectedCount, ViewModel.Rows.Count(row => row.IsSelected && row.IsSelectable), singleRecord: true)) return;
        if (ViewModel.SelectedRow is { } row) await HideRowAsync(row);
    }

    private async Task HideRowAsync(SalesRow row)
    {
        if (!ViewModel.CanHideSales || !ViewModel.CanReload || !ViewModel.Rows.Contains(row) || row.Data.ManagementFlag != SalesService.ActiveFlag) return;
        ViewModel.SelectOnly(row);
        var attempted = ManagementVisibilityFlow.Show(Window.GetWindow(this), "売上", new Dictionary<int, string> { [row.Data.Id] = row.Code }, async (id, actor, reason) =>
        {
            var result = await Task.Run(() => SalesService.Hide(actor, id, reason));
            return new VisibilityChangeResult(id, result.Succeeded, result.Message);
        }, "売上を非表示にします。受注・出荷・在庫数量や確定状態を変更しません。履歴管理の「非表示データ」から確認できます。復元操作はありません。", 500);
        if (attempted) await ViewModel.LoadAsync();
    }

    private static bool IsInsideActionControl(DependencyObject? node)
    {
        while (node != null)
        {
            if (node is ButtonBase) return true;
            node = node switch
            {
                Visual or Visual3D => VisualTreeHelper.GetParent(node),
                ContentElement content => ContentOperations.GetParent(content) ?? LogicalTreeHelper.GetParent(content),
                _ => LogicalTreeHelper.GetParent(node)
            };
        }
        return false;
    }
}
