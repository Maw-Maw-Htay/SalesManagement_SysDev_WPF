using System.IO;
using System.IO.Compression;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static InventoryReportRow[] InventoryReportFixture(int count) => Enumerable.Range(1, count).Select(id =>
        new InventoryReportRow(new InventoryRowData(id, id, "", id == 1 ? "=検証商品,改行\n商品" : $"検証商品 {id}", "検証メーカー", "電子機器 / 検証",
            $"MODEL-{id}", "白", DateTime.Today, id % 3 == 0 ? 0 : id % 3 == 1 ? 5 : 20, 10, 0) { OutstandingPurchaseQuantity = id % 5 },
            id % 2 == 0 ? InventoryReorderMode.FixedQuantity : InventoryReorderMode.Periodic, id % 2 == 0 ? 30 : null)).ToArray();

    private static void CheckInventoryExport()
    {
        SetRole("管理者");
        var all = InventoryReportFixture(130); var search = all.Take(43).ToArray();
        var data = new InventoryReportData(search, all, [search[0], search[40]], true);
        var settings = new InventoryExportSettings(); settings.SetData(data);
        Check(settings.Scope == OrderExportScope.SearchResults && settings.Report == InventoryReportKind.List
            && settings.Format == OrderExportFormat.Excel && settings.Rows.Count == 43,
            "inventory defaults to search results, list report and Excel even when rows are selected");
        Check(settings.SelectedLabel.Contains("2件") && settings.AllScopeLabel.Contains("130件") && settings.CanSave,
            "all scope counts use actual complete datasets across pages");
        settings.IsChoosingFile = true;
        Check(!settings.CanSave && !settings.CanChooseOptions, "inventory configuration is locked while preparing or choosing an output file");
        settings.IsChoosingFile = false;
        settings.Scope = OrderExportScope.Selected;
        Check(settings.Rows.Select(x => x.Stock.ProductId).SequenceEqual(new[] { 1, 41 }), "selected inventory output preserves cross-page selection and ordering");
        settings.SetData(data with { Selected = [] });
        Check(settings.Scope == OrderExportScope.Selected && !settings.CanSave,
            "selection disappearing never silently broadens the requested export scope");
        settings.SetData(data);
        settings.Content = OrderExportContent.Details;
        Check(settings.Format == OrderExportFormat.Pdf && !settings.CanExcel && !settings.CanCsv && settings.ShowFormatHint,
            "count sheets force PDF and disable unsupported formats with a handwriting hint");
        settings.Format = OrderExportFormat.Csv;
        Check(settings.Format == OrderExportFormat.Pdf, "unsupported count-sheet format changes are rejected");
        settings.Content = OrderExportContent.Combined;
        settings.Scope = OrderExportScope.AllOrders;
        Check(settings.Rows.Count == all.Count(x => x.Stock.Condition is InventoryCondition.Low or InventoryCondition.Empty)
            && settings.CanExcel && settings.CanCsv && settings.Preview.Contains(settings.Rows.Count.ToString()),
            "shortage preview applies scope first and counts only low or zero inventory");
        var empty = new InventoryExportSettings(); empty.SetData(new([], all, [], false)); empty.Content = OrderExportContent.Combined;
        Check(!empty.CanSave && !empty.CanSelectSelected && empty.Preview.Contains("別の対象範囲") && empty.TabHint != null,
            "empty shortages disable saving but allow changing scope and report missing settings");
        empty.Scope = OrderExportScope.AllOrders;
        Check(empty.CanSave, "all inventory remains available when current search results are empty");
        Check(InventoryReports.Cells(all[0] with { SettingsAvailable = false }, InventoryReportKind.List)[7].Text.StartsWith("取得不可")
            && InventoryReports.Cells(all[0] with { SettingsAvailable = false }, InventoryReportKind.Shortage)[7].Number == null,
            "missing settings are reported as unavailable instead of invented order methods or replenishment values");
        var countCells = InventoryReports.Cells(all[0], InventoryReportKind.CountSheet);
        Check(countCells.Skip(4).All(x => x.Text == "" && x.Number == null), "physical count, difference and notes are truly blank");
        var lowCells = InventoryReports.Cells(all[0], InventoryReportKind.Shortage);
        Check(lowCells[5].Number == 5 && lowCells[7].Text == "未設定", "shortage is calculated independently without inventing periodic replenishment");
        var zeroCells = InventoryReports.Cells(all[2], InventoryReportKind.Shortage);
        Check(zeroCells[5].Number == 10 && InventoryReports.Cells(all[1], InventoryReportKind.List)[7].Text == "定量発注",
            "zero stock shortage and existing reorder-method labels are preserved");
        foreach (var kind in Enum.GetValues<InventoryReportKind>())
        foreach (var format in Enum.GetValues<OrderExportFormat>())
        {
            if (!InventoryReports.Supports(kind, format))
            {
                ExpectExportFailure<OrderExportException>(() => Wait(InventoryReports.WriteAsync(new MemoryStream(), kind, format, all, DateTime.Now, "全件", default)),
                    $"unsupported {kind}/{format} output is blocked at the writer boundary");
                continue;
            }
            var rows = kind == InventoryReportKind.Shortage ? all.Where(x => x.Stock.Condition != InventoryCondition.Normal).ToArray() : all;
            using var stream = new MemoryStream();
            Wait(InventoryReports.WriteAsync(stream, kind, format, rows, DateTime.Now, "全件", default));
            var bytes = stream.ToArray();
            if (format == OrderExportFormat.Excel)
            {
                stream.Position = 0; using var zip = new ZipArchive(stream, ZipArchiveMode.Read, true);
                using var xml = zip.GetEntry("xl/worksheets/sheet1.xml")!.Open(); var sheet = XDocument.Load(xml);
                Check(sheet.Descendants().Count(x => x.Name.LocalName == "row") == rows.Length + 1
                    && sheet.Descendants().Where(x => x.Name.LocalName == "f").Count() == 0,
                    $"{kind} Excel contains every row with inert text and shared workbook styles");
            }
            else if (format == OrderExportFormat.Pdf)
            {
                var pdf = Encoding.Latin1.GetString(bytes);
                Check(pdf.StartsWith("%PDF-1.7") && pdf.Contains("/FontFile2") && pdf.Contains("/ToUnicode") && !pdf.Contains("/Count 1 "),
                    $"{kind} PDF is multipage A4 with embedded Japanese fonts");
            }
            else Check(bytes.Take(3).SequenceEqual(new byte[] { 239, 187, 191 }) && Encoding.UTF8.GetString(bytes).Contains("'=検証商品"),
                $"{kind} CSV has UTF-8 BOM and shared formula-injection escaping");
        }
        ExpectExportFailure<OrderExportException>(() => Wait(InventoryReports.WriteAsync(new MemoryStream(), InventoryReportKind.List,
            OrderExportFormat.Excel, [], DateTime.Now, "全件", default)), "empty inventory cannot be saved as a misleading success");
        var definition = InventoryReports.Definition(InventoryReportKind.CountSheet, all.Select(x => InventoryReports.Cells(x, InventoryReportKind.CountSheet)).ToArray(), DateTime.Now, "全件");
        var document = ManagementTableReport.Create(definition, OrderListReport.DefaultArea);
        Check(document.Pages.Count > 1 && document.Pages.All(page => Descendants<TextBlock>(page.Child).Any(x => x.Text == "実地棚卸表")
            && Descendants<TextBlock>(page.Child).Any(x => x.Text.Contains("棚卸日：")) && Descendants<TextBlock>(page.Child).Any(x => x.Text == "実在庫数")),
            "the shared PDF/print layout repeats count-sheet titles, handwriting fields and column headers on every page");
        Check(document.Pages.SelectMany(page => Descendants<TextBlock>(page.Child)).Where(x => x.Text.StartsWith("P-"))
            .Select(x => x.Text).SequenceEqual(all.Select(x => x.Stock.DisplayCode)), "physical count pages contain each product exactly once without row splitting");
        var preview = new OrderListPrintPreviewWindow(area => ManagementTableReport.Create(definition, area), definition.Title, all.Length);
        preview.Show(); FlushBindings();
        WaitUntil(() => Descendants<FixedPage>(preview).Any(page => page.ActualWidth > 0));
        var firstPage = document.DocumentPaginator.GetPage(0).Visual as FixedPage;
        firstPage!.Measure(OrderListReport.Paper); firstPage.Arrange(new Rect(OrderListReport.Paper)); firstPage.UpdateLayout();
        Render(firstPage, "inventory-count-page");
        Check(Descendants<DocumentViewer>(preview).Single().Document.DocumentPaginator.PageCount > 1,
            "inventory reuses the existing print preview viewer with every page");
        Render(preview, "inventory-count-print-preview"); preview.Close();
        CheckInventoryExportUi(data);
        CheckAtomicOrderExport(Path.Combine(output, "atomic"));
        var protectedPath = Path.Combine(output, "atomic", "permission.csv"); File.WriteAllText(protectedPath, "existing");
        ExpectExportFailure<UnauthorizedAccessException>(() => Wait(ManagementExportFiles.WriteAtomicallyAsync(protectedPath, true,
            stream => stream.WriteAsync("replacement"u8.ToArray()).AsTask(), () => throw new UnauthorizedAccessException("revoked"), default)),
            "authorization is rechecked before atomic output commit");
        Check(File.ReadAllText(protectedPath) == "existing", "revoked permission preserves the existing destination file");
    }

    private static void CheckInventoryExportUi(InventoryReportData data)
    {
        Directory.CreateDirectory(Path.Combine(output, "atomic"));
        Task<InventoryPage> Page(InventoryFilters filter, int page, int size, bool summary, CancellationToken token) =>
            Task.FromResult(new InventoryPage(data.Search.Select(x => x.Stock).Skip((page - 1) * size).Take(size).ToArray(), data.Search.Count, page,
                new InventorySummary(data.Search.Count, data.Search.Count(x => x.Stock.Condition == InventoryCondition.Normal),
                    data.Search.Count(x => x.Stock.Condition == InventoryCondition.Low), data.Search.Count(x => x.Stock.Condition == InventoryCondition.Empty),
                    data.Search.Sum(x => x.Stock.Quantity ?? 0))));
        var vm = new InventoryManagementViewModel(Page);
        var view = new InventoryManagementView(vm) { ReadReports = (_, _, _, _) => Task.FromResult(data) };
        var host = new Window { Content = view, Width = 1280, Height = 820, Title = "在庫出力テスト" };
        host.Show(); WaitUntil(() => vm.CanOpenReports); FlushBindings();
        vm.Rows[0].IsMarked = true; Wait(vm.GoToPageAsync(3)); vm.Rows[0].IsMarked = true; Wait(vm.GoToPageAsync(1));
        Check(vm.SelectedRows.Count == 0, "inventory report selection clears on actual page navigation like orders");
        vm.Rows[0].IsMarked = true;
        Check(vm.SelectedRows.Single().ProductId == 1, "selected inventory reports use the current page selection only");
        var file = (Button)view.FindName("InventoryFileButton");
        foreach (var notice in new[] { false, true })
        {
            vm.SetExportNotice(notice ? Path.Combine(output, "sample.xlsx") : null); FlushBindings();
            var location = file.TranslatePoint(new Point(file.ActualWidth / 2, file.ActualHeight / 2), host);
            DependencyObject? hit = host.InputHitTest(location) as DependencyObject;
            while (hit != null && !ReferenceEquals(hit, file)) hit = hit is System.Windows.Media.Visual
                ? System.Windows.Media.VisualTreeHelper.GetParent(hit) : LogicalTreeHelper.GetParent(hit);
            Check(ReferenceEquals(hit, file), $"shared feedback leaves inventory file-button hit testing intact (notice={notice})");
        }
        vm.SetExportNotice(); file.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
        Check(file.ContextMenu!.Items.OfType<MenuItem>().Select(x => x.Header.ToString()).SequenceEqual(new[] { "保存（Excel・PDF・CSV）", "印刷" }),
            "inventory file menu reuses shared styles with only export and print, without import or separate reports");
        Render(file.ContextMenu, "inventory-file-menu"); file.ContextMenu.IsOpen = false;
        view.OpenReportSettings(false); FlushBindings();
        var dialog = ((Grid)view.FindName("InventorySurface")).Children.OfType<OrderExportDialog>().Single();
        var settings = (InventoryExportSettings)dialog.DataContext;
        Check(settings.Scope == OrderExportScope.SearchResults && dialog.ActualWidth > 0
            && Descendants<RadioButton>(dialog).Count() == 9, "inventory uses the original scope, format and report selection cards");
        Render(host, "inventory-export-dialog");
        settings.Content = OrderExportContent.Details; FlushBindings(); Render(host, "inventory-count-dialog");
        Check(Descendants<RadioButton>(dialog).Single(x => Equals(x.GetValue(System.Windows.Automation.AutomationProperties.NameProperty), "Excel (.xlsx)")).IsEnabled == false,
            "PDF-only restrictions are applied to the actual shared format cards");
        Descendants<Button>(dialog).Single(x => Equals(x.Content, "キャンセル")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(((Grid)view.FindName("InventorySurface")).Children.OfType<OrderExportDialog>().Count() == 0 && !vm.ShowExportNotice && host.IsVisible,
            "cancelling settings leaves inventory open with no success notification");
        view.OpenReportSettings(true); FlushBindings();
        dialog = ((Grid)view.FindName("InventorySurface")).Children.OfType<OrderExportDialog>().Single();
        Check(((InventoryExportSettings)dialog.DataContext).ActionLabel == "プレビュー"
            && !Descendants<RadioButton>(dialog).Single(x => x.Name == "excelFormatChoice").IsVisible,
            "print settings reuse the same dialog with scope and reports and no file-format cards");
        Descendants<Button>(dialog).Single(x => Equals(x.Content, "キャンセル")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        view.PickReportFile = (_, _, _, _, _) => null;
        view.OpenReportSettings(false); FlushBindings();
        dialog = ((Grid)view.FindName("InventorySurface")).Children.OfType<OrderExportDialog>().Single();
        ((Button)dialog.FindName("commitExportButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
        Check(((Grid)view.FindName("InventorySurface")).Children.Contains(dialog) && ((InventoryExportSettings)dialog.DataContext).CanSave
            && !vm.ShowExportNotice && !vm.IsExporting, "cancelling the shared save-file picker produces no success and keeps settings usable");
        Descendants<Button>(dialog).Single(x => Equals(x.Content, "キャンセル")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        view.ReadReports = async (_, _, _, token) => { await Task.Delay(10000, token); return data; };
        view.OpenReportSettings(false); FlushBindings();
        dialog = ((Grid)view.FindName("InventorySurface")).Children.OfType<OrderExportDialog>().Single();
        Check(!((InventoryExportSettings)dialog.DataContext).CanSave, "saving is disabled until authorized report data is loaded");
        Descendants<Button>(dialog).Single(x => Equals(x.Content, "キャンセル")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
        Check(!vm.ShowExportNotice && ((Grid)view.FindName("InventoryBody")).IsEnabled, "cancelling pending data acquisition restores the screen without success feedback");
        view.ReadReports = (_, _, _, _) => Task.FromException<InventoryReportData>(new InvalidOperationException("test failure"));
        view.OpenReportSettings(false); FlushBindings();
        dialog = ((Grid)view.FindName("InventorySurface")).Children.OfType<OrderExportDialog>().Single();
        Check(((InventoryExportSettings)dialog.DataContext).HasError && !((InventoryExportSettings)dialog.DataContext).CanSave && !vm.ShowExportNotice
            && ((InventoryExportSettings)dialog.DataContext).Preview.Contains("取得できません"),
            "report acquisition failure displays an error and cannot create a successful export");
        Descendants<Button>(dialog).Single(x => Equals(x.Content, "キャンセル")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        var zero = new InventoryManagementViewModel((_, _, _, _, _) => Task.FromResult(new InventoryPage([], 0, 1, new InventorySummary(0, 0, 0, 0, 0))));
        Wait(zero.LoadAsync());
        Check(zero.CanOpenReports && !zero.CanExport, "an empty current result can still open scope selection for all inventory");
        host.Close();
    }

    private static void CheckSharedOrderExportFeedback()
    {
        var model = new OrderManagementViewModel(() => { }, () => { }, () => { }, _ => { }, _ => { }, false,
            () => { }, () => { }, _ => { }, () => { }, () => true);
        var status = new ManagementExportStatus { DataContext = model };
        var host = new Window { Content = status, Width = 720, Height = 360 };
        host.Show(); model.IsExporting = true; model.ShowExportProgress = true; FlushBindings();
        Check(!model.SaveCommand.CanExecute(null) && Descendants<Border>(status).Single(x => x.Name == "orderExportProgress").IsVisible,
            "shared feedback preserves order export progress and duplicate-save prevention");
        model.ShowExportProgress = false; model.IsExporting = false;
        model.SetExportNotice(Path.Combine(output, "受注一覧.csv")); FlushBindings();
        var toast = Descendants<Border>(status).Single(x => x.Name == "orderExportNotice");
        Check(model.SaveCommand.CanExecute(null) && toast.IsVisible && Descendants<Button>(toast).Count(x => x.IsVisible) == 3
            && model.ExportHeading == "ファイルを保存しました", "shared order completion toast retains file, folder and dismissal controls");
        status.DismissRequested += () => model.SetExportNotice();
        Descendants<Button>(toast).Single(x => x.ToolTip as string == "閉じる").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
        Check(!model.ShowExportNotice, "shared completion dismissal clears order export feedback");
        host.Close();
    }

    private static void CheckInventoryPrintDriver()
    {
        using var server = new System.Printing.LocalPrintServer();
        using var queue = server.GetPrintQueue("Microsoft Print to PDF");
        var (ticket, area) = OrderListReport.ReadPrinter(queue, queue.UserPrintTicket);
        var all = InventoryReportFixture(43);
        foreach (var kind in Enum.GetValues<InventoryReportKind>())
        {
            var rows = kind == InventoryReportKind.Shortage ? all.Where(x => x.Stock.Condition != InventoryCondition.Normal).ToArray() : all;
            var definition = InventoryReports.Definition(kind, rows.Select(x => InventoryReports.Cells(x, kind)).ToArray(), DateTime.Now, "全件");
            var document = ManagementTableReport.Create(definition, area);
            var path = Path.Combine(output, $"{InventoryReports.Title(kind)}_driver.pdf");
            PdfDriverCheck.Print(document.DocumentPaginator, ticket, path);
            Check(new FileInfo(path).Length > 0, $"{kind} prints through the real Windows PDF driver using the shared report pages");
        }
    }

    private static void CheckInventoryExportLiveUi()
    {
        var folder = Path.GetFullPath(Path.Combine(output, "ui-flow")); Directory.CreateDirectory(folder);
        var model = new InventoryManagementViewModel();
        var view = new InventoryManagementView(model)
        {
            PickReportFile = (_, _, filename, _, _) => (Path.Combine(folder, filename), false)
        };
        var host = new Window { Content = view, Width = 1280, Height = 820 };
        host.Show(); WaitUntil(() => model.CanOpenReports); FlushBindings();
        var file = (Button)view.FindName("InventoryFileButton"); file.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); FlushBindings();
        Render(file.ContextMenu!, "inventory-live-file-menu"); file.ContextMenu!.IsOpen = false;
        view.OpenReportSettings(false);
        var surface = (Grid)view.FindName("InventorySurface");
        WaitUntil(() => surface.Children.OfType<OrderExportDialog>().Any(dialog => ((InventoryExportSettings)dialog.DataContext).CanSave));
        var dialog = surface.Children.OfType<OrderExportDialog>().Single();
        var settings = (InventoryExportSettings)dialog.DataContext;
        Check(!settings.CanSelectSelected && settings.Scope == OrderExportScope.SearchResults, "live inventory dialog defaults to current results and disables empty selection");
        FlushBindings(); Render(host, "inventory-live-export-dialog");
        settings.Content = OrderExportContent.Details; FlushBindings(); Render(host, "inventory-live-count-dialog");
        settings.Content = OrderExportContent.Combined; settings.Format = OrderExportFormat.Csv;
        FlushBindings(); Render(host, "inventory-live-shortage-dialog");
        settings.Content = OrderExportContent.List; settings.Format = OrderExportFormat.Excel;
        ((Button)dialog.FindName("commitExportButton")).RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        WaitUntil(() => model.ExportSucceeded || settings.HasError);
        Check(model.ExportSucceeded && model.ExportedPath != null && File.Exists(model.ExportedPath) && host.IsVisible,
            "live inventory save command reloads authorized rows, writes the file and keeps inventory open");
        FlushBindings(); Render(host, "inventory-live-export-success");
        var toast = Descendants<Border>(view).Single(x => x.Name == "orderExportNotice");
        Check(toast.IsVisible && Descendants<Button>(toast).Count(button => button.IsVisible) == 3,
            "live inventory uses the original completion toast with folder, file and close actions");
        Descendants<Button>(toast).Single(button => button.ToolTip as string == "閉じる").RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
        Check(!model.ShowExportNotice, "live inventory completion notification dismisses without closing inventory");
        host.Close();
    }

    private static void CheckInventoryExportLive(bool uiOnly = false)
    {
        using var db = new SalesManagementContext();
        AppSession.Employee = db.MEmployees.AsNoTracking().Include(x => x.Po).Include(x => x.So)
            .First(x => x.EmFlag == 0 && x.Po.PoFlag == 0 && x.Po.PoName == "管理者");
        var filters = new InventoryFilters("", "", "", "", "", null, null, null, InventorySort.Code, false);
        var data = WaitFor(InventoryReports.ReadAsync(filters, [], InventoryReportActor.Capture(), default));
        Check(data.All.Count > 0 && data.All.All(x => x.Stock.StockState == InventoryStockState.Available),
            "live inventory report uses registered trusted balances from the existing query service");
        if (uiOnly) { CheckInventoryExportLiveUi(); return; }
        var created = DateTime.Now; var directory = Path.Combine(output, "reports"); Directory.CreateDirectory(directory);
        foreach (var kind in Enum.GetValues<InventoryReportKind>())
        foreach (var format in Enum.GetValues<OrderExportFormat>().Where(format => InventoryReports.Supports(kind, format)))
        {
            var rows = data.Rows(OrderExportScope.AllOrders, kind);
            var path = Path.Combine(directory, $"{InventoryReports.Title(kind)}_{created:yyyyMMdd_HHmmss}{OrderExportService.Extension(format)}");
            Wait(ManagementExportFiles.WriteAtomicallyAsync(path, false,
                stream => InventoryReports.WriteAsync(stream, kind, format, rows, created, "すべての在庫", default), InventoryReportActor.Capture().Verify, default));
            Check(new FileInfo(path).Length > 0, $"live sample {kind}/{format}: {rows.Count} rows");
        }
        Console.WriteLine($"READ ONLY database; artifacts: {directory}; settings available: {data.SettingsAvailable}");
    }
}
