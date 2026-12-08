using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.VisualBasic.FileIO;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static readonly DateTime ExportFixtureDate = new(2026, 11, 27, 13, 10, 0);

    private static string ExportDirectory()
    {
        var directory = Path.Combine(output, "order-export");
        Directory.CreateDirectory(directory);
        return directory;
    }

    private static void CheckOrderWorkspaceExport(SalesManagementContext db, FrameworkElement root, OrderManagementViewModel model,
        TOrder[] orders, (OrderDraftToken Token, OrderDraftForm Form)[] drafts)
    {
        var admin = AppSession.Employee;
        var visible = orders.Where(order => order.OrFlag == 0).OrderByDescending(order => order.OrDate).ThenByDescending(order => order.OrId).ToArray();
        var request = new OrderListRequest(new OrderSearchCriteria { QuickSearch = OrderListFixture }, OrderStatusTab.All,
            model.SortColumn, model.SortDirection);
        var file = Descendants<Button>(root).Single(button => button.Name == "orderFileButton");
        var menu = file.ContextMenu;
        file.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        var items = menu.Items.OfType<MenuItem>().ToArray();
        Check(menu.IsOpen && menu.PlacementTarget == file && !menu.StaysOpen
            && items.Select(item => item.Header).SequenceEqual(new[] { "CSV取込", "保存（Excel・PDF・CSV）", "印刷" })
            && items.Select(item => item.Command).SequenceEqual([model.ImportCsvCommand, model.SaveCommand, model.PrintCommand]),
            "File opens one anchored menu wired to CSV import, export settings and print");
        Render(menu, "order-file-menu");
        menu.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(menu)!, 0, Key.Escape)
        { RoutedEvent = Keyboard.KeyDownEvent });
        FlushBindings();
        Check(!menu.IsOpen, "Escape closes the File menu");
        file.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        var save = items[1];
        var invokeItem = typeof(MenuItem).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!;
        invokeItem.Invoke(save, null);
        var shell = (F_Main)Window.GetWindow(file);
        var overlay = (ContentControl)shell.FindName("orderExportOverlayHost");
        WaitUntil(() => overlay.Content is OrderExportDialog { Settings.CanSave: true });
        var settings = ((OrderExportDialog)overlay.Content).Settings;
        Check(!menu.IsOpen && !root.IsEnabled && !((FrameworkElement)shell.FindName("mainSidebar")).IsEnabled
            && ((FrameworkElement)shell.FindName("mainHeader")).IsEnabled
            && settings.Scope == OrderExportScope.SearchResults && settings.SearchLabel.Contains($"{visible.Length}件"),
            "menu Save shows a counted modal, blocks workspace navigation and leaves the title bar active");
        Render((FrameworkElement)shell.Content, "order-export-modal");
        var cancel = Descendants<Button>(overlay).Single(button => Equals(button.Content, "キャンセル"));
        cancel.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(overlay.Content == null && root.IsEnabled && !model.IsExporting, "cancelling settings restores the workspace without starting export");
        model.IsExporting = true;
        model.ShowExportProgress = true;
        FlushBindings();
        Check(!model.SaveCommand.CanExecute(null) && Descendants<Border>(root).Single(border => border.Name == "orderExportProgress").IsVisible,
            "long saves show inline progress and disable another save");
        model.ShowExportProgress = false;
        model.IsExporting = false;
        model.SetExportNotice(Path.Combine(ExportDirectory(), "受注一覧_20261127.csv"));
        FlushBindings();
        var toast = Descendants<Border>(root).Single(border => border.Name == "orderExportNotice");
        Check(toast.IsVisible && Descendants<Button>(toast).Count(button => button.IsVisible) == 3,
            "the success toast offers folder, file and dismissal actions");
        model.SetExportNotice();
        var before = (db.TOrders.Count(), db.OrderDrafts.Count(), db.OrderOperationHistories.Count(), db.TStocks.Sum(stock => stock.StQuantity));

        var allRows = ExportCsv(request, expectedQueries: 2);
        Check(Ids(allRows).SequenceEqual(visible.Select(order => order.OrId)), "export without selection includes all matching pages in list order");
        var sample = visible[0];
        var row = allRows[1];
        var subtotal = sample.TOrderDetails.Sum(detail => detail.OrTotalPrice);
        Check(row[1] == sample.OrDate.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture)
            && row[3] == CustomerInput.FormatCode(sample.ClId) && int.Parse(row[5], CultureInfo.InvariantCulture) == sample.TOrderDetails.Count - 1
            && decimal.Parse(row[8], CultureInfo.InvariantCulture) == subtotal + OrderTax.Calculate(subtotal)
            && row[6] == model.Rows[0].EmployeeName && row[7] == model.Rows[0].OfficeName,
            "exported columns match the customer ID, active line count, assigned employee, branch and tax");

        var first = model.Rows[0];
        var second = model.Rows[1];
        first.IsChecked = true;
        second.IsChecked = true;
        model.NextPageCommand.Execute(null);
        WaitUntil(() => !model.IsLoading);
        var last = model.Rows[^1];
        last.IsChecked = true;
        var selected = model.SelectedOrderIds;
        Check(selected.Count == 3 && Ids(ExportCsv(request, selected, expectedQueries: 2)).SequenceEqual([first.OrderId, second.OrderId, last.OrderId]),
            "three checked orders on two pages export together in list order");
        var reverse = request with { Sort = OrderListSort.OrderId, Direction = ListSortDirection.Ascending };
        Check(Ids(ExportCsv(reverse, selected)).SequenceEqual(selected.Order()), "selected rows use the requested ascending sort, independent of check order");
        var workbookPath = Path.Combine(ExportDirectory(), "selected-across-pages.xlsx");
        using (var observer = new ExportCommands())
        {
            SaveExport(request, workbookPath, OrderExportFormat.Excel, OrderExportContent.Combined, OrderExportScope.Selected, selected);
            Check(observer.Count == 2, "combined export uses one data query for both sections plus authorization");
        }
        using (var workbook = ZipFile.OpenRead(workbookPath))
        {
            var summary = WorkbookRows(workbook, 1);
            var lines = WorkbookRows(workbook, 2);
            var expected = visible.Where(order => selected.Contains(order.OrId)).ToArray();
            Check(Ids(summary).SequenceEqual(expected.Select(order => order.OrId))
                && lines.Skip(1).Select(line => (line[0], line[5], line[7])).SequenceEqual(expected.SelectMany(order => order.TOrderDetails
                    .Where(line => line.OrQuantity != 0 || line.OrTotalPrice != 0)
                    .OrderBy(line => line.OrDetailId)
                    .Select(line => ($"ORD-{order.OrId:000000}", line.OrQuantity.ToString(CultureInfo.InvariantCulture),
                        line.OrTotalPrice.ToString(CultureInfo.InvariantCulture))))),
                "both worksheets use the same three orders with one row per active stored detail and no cancelled lines");
        }
        var byNumber = request with { Criteria = new OrderSearchCriteria { QuickSearch = first.OrderNumber } };
        var byNumberDetails = ExportCsv(byNumber, expectedQueries: 2, content: OrderExportContent.Details);
        Check(byNumberDetails.Length == first.LineCount + 1 && byNumberDetails.Skip(1).All(line => line[0] == first.OrderNumber),
            "order-number search and its SQL union retain the correct parent key for every detail row");
        var clearSelection = Descendants<Button>(root).Single(button => Equals(button.Content, "解除"));
        var selectionCount = Descendants<TextBlock>(root).Single(text => text.Name == "selectionCount");
        Check(selectionCount.IsVisible && selectionCount.Text == "3件選択中" && clearSelection.IsEnabled,
            "the heading shows the combined count for checked orders on both pages");
        typeof(Button).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(clearSelection, null);
        FlushBindings();
        Check(model.SelectedOrderIds.Count == 0 && model.Rows.All(row => !row.IsChecked)
            && selectionCount.Visibility == Visibility.Collapsed && clearSelection.Visibility == Visibility.Collapsed,
            "clicking the compact clear button clears the current and cached pages and collapses both controls");
        model.GoToPageCommand.Execute(new OrderPageLink(1, false));
        WaitUntil(() => !model.IsLoading);
        Check(model.Rows.All(row => !row.IsChecked), "checks stay cleared when returning to the previously selected page");

        InteractWithModal(shell, () =>
        {
            file.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            FlushBindings();
            invokeItem.Invoke(items[2], null);
        }, modal =>
        {
            var printRows = (OrderPrintRow[])typeof(OrderListPrintPreviewWindow)
                .GetField("rows", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(modal)!;
            Check(!menu.IsOpen && printRows.Select(row => row.OrderId).SequenceEqual(visible.Select(order => order.OrId)),
                "File → Print opens the existing preview with every filtered order");
            modal.Close();
        });
        WaitUntil(() => !model.IsBusy);

        foreach (var (tab, matches) in new (OrderStatusTab, IEnumerable<TOrder>)[]
        {
            (OrderStatusTab.Pending, visible.Where(order => (order.OrStateFlag ?? 0) == 0)),
            (OrderStatusTab.Confirmed, visible.Where(order => order.OrStateFlag == 1)),
            (OrderStatusTab.Hidden, orders.Where(order => order.OrFlag == 2).OrderByDescending(order => order.OrDate).ThenByDescending(order => order.OrId))
        })
            Check(Ids(ExportCsv(request with { Tab = tab })).SequenceEqual(matches.Select(order => order.OrId)), $"{tab} export respects the status tab");

        var draftRequest = request with { Tab = OrderStatusTab.Draft, Direction = ListSortDirection.Ascending };
        var draftRows = ExportCsv(draftRequest, expectedQueries: 3);
        Check(draftRows.Skip(1).All(entry => entry[0].StartsWith("未採番", StringComparison.Ordinal) && entry[9] == "下書き")
            && draftRows.Skip(1).Select(entry => entry[1]).SequenceEqual(drafts.Select(draft => draft.Form.Header.OrderDate.Value!.Value.ToString("yyyy/MM/dd"))),
            "draft export is owner-scoped and sorted without registered orders");
        var twoDrafts = ExportCsv(draftRequest, drafts: [drafts[^1].Token.Id, drafts[0].Token.Id]);
        Check(twoDrafts.Length == 3 && twoDrafts[1][1] == draftRows[1][1] && twoDrafts[2][1] == draftRows[^1][1],
            "selected drafts use their IDs even when every row is unnumbered");
        ExpectExportFailure<OrderExportException>(() => ExportCsv(draftRequest, drafts: [Guid.NewGuid()]),
            "a selected draft that no longer matches does not publish an empty file or fall back to other drafts");
        var draftWithLines = drafts.First(draft => draft.Form.Lines.Count > 0);
        var draftDetails = ExportCsv(draftRequest, drafts: [draftWithLines.Token.Id], content: OrderExportContent.Details);
        Check(draftDetails.Skip(1).Select(line => (line[0], line[3])).SequenceEqual(draftWithLines.Form.Lines
                .Select(line => ($"未採番（{draftWithLines.Token.Id:D}）", line.ProductCode))),
            "draft rows keep the real draft ID and the stored product details");

        try
        {
            var sales = ReadEmployee(3);
            AppSession.Employee = sales;
            Check(Ids(ExportCsv(request, visible.Select(order => order.OrId).ToArray())).SequenceEqual(visible.Where(order => order.SoId == sales.SoId).Select(order => order.OrId)),
                "a cross-office selection cannot bypass sales office authorization");
            Check(Ids(ExportCsv(request with { Tab = OrderStatusTab.Hidden })).SequenceEqual(orders
                .Where(order => order.OrFlag == 2 && order.SoId == sales.SoId).OrderByDescending(order => order.OrDate)
                .ThenByDescending(order => order.OrId).Select(order => order.OrId)),
                "the explicit hidden tab retains the salesperson's office scope");
            var scopedAll = db.TOrders.AsNoTracking().Where(order => order.SoId == sales.SoId && order.OrFlag != 2
                && ((order.OrStateFlag ?? 0) == 0 || order.OrStateFlag == 1)).OrderByDescending(order => order.OrDate)
                .ThenByDescending(order => order.OrId).Select(order => order.OrId).ToArray();
            var differentFilter = request with { Tab = OrderStatusTab.Hidden, Criteria = new OrderSearchCriteria { QuickSearch = "存在しない検索値" } };
            var counts = WaitFor(OrderExportService.ReadCountsAsync(differentFilter, OrderExportActor.Capture(), default));
            Check(counts.SearchResults == 0 && counts.All == scopedAll.Length && Ids(ExportCsv(differentFilter, scope: OrderExportScope.All)).SequenceEqual(scopedAll),
                "export-all bypasses current filters and tab, but applies the salesperson's office and excludes hidden orders");
            sales.SoId = admin!.SoId;
            ExpectExportFailure<OrderExportException>(() => ExportCsv(request), "export rejects a session whose office differs from the database");
        }
        finally { AppSession.Employee = admin; }

        Check(before == (db.TOrders.Count(), db.OrderDrafts.Count(), db.OrderOperationHistories.Count(), db.TStocks.Sum(stock => stock.StQuantity)),
            "export does not change orders, drafts, stock or audit records");
        model.SelectTab(OrderStatusTab.History);
        Check(!model.SaveCommand.CanExecute(null), "receipt history cannot be exported by the order-list command");
        model.SelectTab(OrderStatusTab.All);
    }

    private static int[] Ids(string[][] rows) => rows.Skip(1).Select(row => int.Parse(row[0].AsSpan(4), CultureInfo.InvariantCulture)).ToArray();

    private static string[][] ExportCsv(OrderListRequest list, IReadOnlyList<int>? orders = null, IReadOnlyList<Guid>? drafts = null,
        int? expectedQueries = null, OrderExportScope? scope = null, OrderExportContent content = OrderExportContent.List)
    {
        var path = Path.Combine(ExportDirectory(), "query-result.csv");
        using var observer = new ExportCommands();
        SaveExport(list, path, OrderExportFormat.Csv, content,
            scope ?? (orders == null && drafts == null ? OrderExportScope.SearchResults : OrderExportScope.Selected), orders, drafts);
        if (expectedQueries is int count)
            Check(observer.Count == count, $"{list.Tab} export uses {count} SQL reads including authorization");
        return ReadExportCsv(path);
    }

    private static void SaveExport(OrderListRequest list, string path, OrderExportFormat format, OrderExportContent content,
        OrderExportScope scope, IReadOnlyList<int>? orders = null, IReadOnlyList<Guid>? drafts = null)
    {
        var request = new OrderExportRequest(list, scope, orders ?? [], drafts ?? [], OrderExportActor.Capture());
        Wait(Task.Run(() => OrderExportService.SaveAsync(request, path, format, overwrite: true, ExportFixtureDate, default, content)));
    }

    private static readonly XNamespace SpreadsheetNs = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";

    private static string[][] WorkbookRows(ZipArchive workbook, int index)
    {
        using var worksheet = workbook.GetEntry($"xl/worksheets/sheet{index}.xml")!.Open();
        return XDocument.Load(worksheet).Descendants(SpreadsheetNs + "row")
            .Select(row => row.Elements(SpreadsheetNs + "c").Select(cell => cell.Value).ToArray()).ToArray();
    }

    private static string[][] ReadExportCsv(string path)
    {
        using var parser = new TextFieldParser(path, Encoding.UTF8) { TrimWhiteSpace = false, HasFieldsEnclosedInQuotes = true };
        parser.SetDelimiters(",");
        var rows = new List<string[]>();
        while (!parser.EndOfData) rows.Add(parser.ReadFields()!);
        return rows.ToArray();
    }

    private static void CheckOrderExportFiles(bool benchmark)
    {
        CheckExportSettingsLayout();
        CheckExportSql();
        var directory = ExportDirectory();
        foreach (var (format, extension) in new[] { (OrderExportFormat.Csv, ".csv"), (OrderExportFormat.Excel, ".xlsx"), (OrderExportFormat.Pdf, ".pdf") })
        {
            var path = Path.Combine(directory, "受注一覧_検証" + extension);
            Wait(Task.Run(async () =>
            {
                await using var stream = File.Create(path);
                await OrderExportService.WriteAsync(stream, format, ExportFixtureRows(72), ExportFixtureDate, default);
            }));
            Check(new FileInfo(path).Length > 100, $"{format} writer completes a populated file");
            if (benchmark) MeasureExport(format, extension);
        }

        var csvPath = Path.Combine(directory, "受注一覧_検証.csv");
        var csv = ReadExportCsv(csvPath);
        Check(File.ReadAllBytes(csvPath).AsSpan(0, 3).SequenceEqual(new byte[] { 0xef, 0xbb, 0xbf })
            && csv.Length == 73 && csv[0].SequenceEqual(OrderExportService.Headers), "CSV has a UTF-8 BOM and the Japanese list headers");
        Check(csv[1][4] == "' ＝1+1,\"受注\"\r\n備考" && csv[2][4] == "髙﨑・𠮷田電機株式会社" && csv[1][8] == "1359",
            "CSV escapes quotes, commas and line breaks, protects formulas and preserves Japanese text and numeric yen");
        using (var workbook = ZipFile.OpenRead(Path.Combine(directory, "受注一覧_検証.xlsx")))
        using (var worksheet = workbook.GetEntry("xl/worksheets/sheet1.xml")!.Open())
        {
            var xml = XDocument.Load(worksheet);
            var rows = xml.Descendants(SpreadsheetNs + "row").ToArray();
            var cells = rows[1].Elements(SpreadsheetNs + "c").ToArray();
            Check(rows.Length == 73 && xml.Descendants(SpreadsheetNs + "autoFilter").Single().Attribute("ref")?.Value == "A1:J73"
                && xml.Descendants(SpreadsheetNs + "pane").Single().Attribute("state")?.Value == "frozen",
                "Excel workbook retains all rows, column filtering and the frozen header");
            Check(cells.Select(cell => cell.Attribute("r")?.Value).SequenceEqual("ABCDEFGHIJ".Select(column => $"{column}2"))
                && cells[1].Element(SpreadsheetNs + "v") != null && cells[5].Value == "1" && cells[8].Value == "1359"
                && cells[3].Value == "C-0001" && cells[0].Attribute("t")?.Value == "inlineStr"
                && cells[4].Attribute("t")?.Value == "inlineStr" && cells[4].Value == " ＝1+1,\"受注\"\r\n備考",
                "Excel uses typed dates, numeric values and text identifiers");
        }
        var pdf = Encoding.Latin1.GetString(File.ReadAllBytes(Path.Combine(directory, "受注一覧_検証.pdf")));
        Check(pdf.StartsWith("%PDF-1.7", StringComparison.Ordinal) && pdf.Contains("/MediaBox [0 0 841.89 595.28]")
            && pdf.Contains("/FontFile2") && pdf.Contains("/ToUnicode") && pdf.Contains("/Count 4"),
            "PDF is A4 landscape, spans pages and embeds a Unicode font");
        foreach (var (format, content) in new[]
        {
            (OrderExportFormat.Csv, OrderExportContent.Details), (OrderExportFormat.Excel, OrderExportContent.Details),
            (OrderExportFormat.Excel, OrderExportContent.Combined), (OrderExportFormat.Pdf, OrderExportContent.Details),
            (OrderExportFormat.Pdf, OrderExportContent.Combined)
        })
        {
            var path = Path.Combine(directory, $"{content}{OrderExportService.Extension(format)}");
            Wait(Task.Run(async () =>
            {
                await using var stream = File.Create(path);
                await OrderExportService.WriteAsync(stream, format, ExportFixtureRows(3, withDetails: true),
                    ExportFixtureDate, default, content, "選択した受注（すべて）");
            }));
            Check(new FileInfo(path).Length > 100, $"{format} saves {content} for multiple orders");
        }
        var details = ReadExportCsv(Path.Combine(directory, "Details.csv"));
        Check(details.Length == 49 && details[0].SequenceEqual(OrderExportService.DetailHeaders)
            && details[1][3] == "0000456" && details[1][4] == "'@商品,\"日本語\"" && details[1][5] == "2"
            && details[^1][0] == "ORD-000003", "flat detail CSV preserves order identifiers, zero-prefixed codes, escaping and quantities");
        using (var workbook = ZipFile.OpenRead(Path.Combine(directory, "Combined.xlsx")))
        {
            using var bookFile = workbook.GetEntry("xl/workbook.xml")!.Open();
            var names = XDocument.Load(bookFile).Descendants(SpreadsheetNs + "sheet").Select(sheet => (string?)sheet.Attribute("name"));
            Check(names.SequenceEqual(["受注一覧", "受注明細"]) && Ids(WorkbookRows(workbook, 1)).SequenceEqual([1, 2, 3])
                && WorkbookRows(workbook, 2).Length == 49 && WorkbookRows(workbook, 2)[1][3] == "0000456",
                "combined Excel uses two separate worksheets and the same order set in each");
        }
        CheckAtomicOrderExport(directory);
    }

    private static void CheckExportSettingsLayout()
    {
        var settings = new OrderExportSettingsViewModel(OrderStatusTab.Pending, 3);
        settings.SetCounts(new(85, 106));
        var dialog = new OrderExportDialog(settings);
        var window = new Window { Width = 760, Height = 485, Left = -30000, Top = -30000, Opacity = 0, ShowInTaskbar = false,
            ShowActivated = false, WindowStyle = WindowStyle.None, WindowStartupLocation = WindowStartupLocation.Manual, Content = dialog };
        try
        {
            window.Show();
            FlushBindings();
            var panel = Descendants<Border>(dialog).Single(border => border.Name == "exportPanel");
            var commit = Descendants<Button>(dialog).Single(button => button.Name == "commitExportButton");
            var preview = Descendants<TextBlock>(dialog).Single(text => text.Text == settings.Preview);
            Check(panel.ActualWidth is >= 400 and <= 440 && panel.TranslatePoint(new Point(), dialog).X > 250
                && commit.TranslatePoint(new Point(0, commit.ActualHeight), dialog).Y <= dialog.ActualHeight
                && preview.TranslatePoint(new Point(0, preview.ActualHeight), dialog).Y < commit.TranslatePoint(new Point(), dialog).Y,
                "the right-side panel keeps the preview and Save button visible in a small window");
            Check(commit.IsDefault && KeyboardNavigation.GetTabNavigation(dialog) == KeyboardNavigationMode.Cycle,
                "Save is the default action and Tab stays inside the overlay");
            Check(settings.Scope == OrderExportScope.Selected && settings.Format == OrderExportFormat.Excel
                && settings.Content == OrderExportContent.List && settings.SelectedLabel.Contains("3件"),
                "checked IDs default to selected scope, Excel and list output");
            var combined = Descendants<RadioButton>(dialog).Single(button => Equals(button.Content, settings.CombinedLabel));
            combined.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            FlushBindings();
            Check(settings.Content == OrderExportContent.Combined && settings.Preview.Contains("2シート"),
                "Excel combined selection updates the preview through the radio binding");
            Render(dialog, "order-export-settings");
            var csv = Descendants<RadioButton>(dialog).Single(button => System.Windows.Automation.AutomationProperties.GetName(button) == "CSV (.csv)");
            csv.SetCurrentValue(ToggleButton.IsCheckedProperty, true);
            FlushBindings();
            Check(settings.Format == OrderExportFormat.Csv && settings.Content == OrderExportContent.List && !combined.IsEnabled
                && settings.Preview.Contains("CSV") && Descendants<TextBlock>(dialog).Any(text => text.IsVisible && text.Text.StartsWith("CSVでは")),
                "CSV explains why combined output is disabled and reverts to the supported list option");
            settings.UpdateSelectionCount(0);
            FlushBindings();
            Check(settings.Scope == OrderExportScope.SearchResults && settings.Preview.Contains("85件") && !settings.CanSelectChecked,
                "clearing selection updates disabled state, default scope and preview count");
            settings.Scope = OrderExportScope.All;
            Check(settings.Preview.Contains("106件"), "the all-orders preview uses its independent count");
            settings.SetCounts(new(0, 0));
            FlushBindings();
            Check(!commit.IsEnabled, "an empty scope disables Save");
            var escaped = false;
            dialog.DismissRequested += () => escaped = true;
            dialog.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(dialog)!, 0, Key.Escape)
            { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Check(escaped, "Escape dismisses the settings overlay");
        }
        finally { window.Close(); }
    }

    private static void CheckExportSql()
    {
        using var db = new SalesManagementContext();
        var request = new OrderListRequest(new OrderSearchCriteria { OfficeId = 3, QuickSearch = "ORD-000257" },
            OrderStatusTab.Pending, OrderListSort.EmployeeName, ListSortDirection.Ascending);
        var scoped = OrderListQuery.FilterForExport(db, request, officeScope: 3, [248, 255, 257]);
        var sql = OrderListQuery.ExportRows(db, request, scoped, includeDetails: true, includeSummary: true).ToQueryString();
        Check(sql.Contains("OPENJSON") && sql.Contains("LEFT JOIN") && sql.Contains("OrDetailID")
            && sql.Contains("ORDER BY") && sql.Contains(OrderListQuery.JapaneseCollation) && sql.Contains("SoID"),
            "SQL translates office, status, keyword, selected IDs, sort and ordered details into one query");
        var actor = OrderExportActor.Capture();
        ExpectExportFailure<OrderExportException>(() => OrderExportService.ValidateSettings(
            new(request, OrderExportScope.Selected, [], [], actor), OrderExportFormat.Excel, OrderExportContent.List),
            "an empty selected-ID scope is rejected before file selection");
        ExpectExportFailure<OrderExportException>(() => OrderExportService.ValidateSettings(
            new(request, OrderExportScope.All, [], [], actor), OrderExportFormat.Csv, OrderExportContent.Combined),
            "unsupported CSV combined output is rejected in the service");
    }

    private static async IAsyncEnumerable<OrderExportRow> ExportFixtureRows(int count, Action? sampleMemory = null, bool withDetails = false)
    {
        await Task.CompletedTask;
        for (var id = 1; id <= count; id++)
        {
            if (id % 512 == 0) sampleMemory?.Invoke();
            yield return new OrderExportRow(id, ExportFixtureDate.Date, id % 2 == 0 ? null : ExportFixtureDate.AddDays(7).Date,
                id == 1 ? " ＝1+1,\"受注\"\r\n備考" : id == 2 ? "髙﨑・𠮷田電機株式会社" : "北大阪サンプル電機株式会社",
                id, "生田徳次郎", "北大阪営業所", 1235, id % 2 == 0 ? "確定" : "未確定")
            {
                CustomerId = id,
                Lines = withDetails ? Enumerable.Range(1, id == 1 ? 44 : 2).Select(line => new OrderExportLine(
                    $"{455 + line:0000000}", id == 1 && line == 1 ? "@商品,\"日本語\"" : $"業務用ワイヤレスキーボード（明細{line}）", line + 1, 200 + line, null)).ToArray() : []
            };
        }
    }

    private static void MeasureExport(OrderExportFormat format, string extension)
    {
        const int count = 30_000;
        var path = Path.Combine(ExportDirectory(), "benchmark" + extension);
        var baseBytes = GC.GetTotalMemory(forceFullCollection: true);
        var peakBytes = baseBytes;
        var ticks = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        timer.Tick += (_, _) => ticks++;
        timer.Start();
        var stopwatch = Stopwatch.StartNew();
        try
        {
            Wait(Task.Run(async () =>
            {
                await using var stream = File.Create(path);
                await OrderExportService.WriteAsync(stream, format, ExportFixtureRows(count,
                    () => peakBytes = Math.Max(peakBytes, GC.GetTotalMemory(false))), ExportFixtureDate, default);
            }));
        }
        finally { timer.Stop(); }
        Console.WriteLine(FormattableString.Invariant($"BENCHMARK {format}: {count} rows, {stopwatch.Elapsed.TotalMilliseconds:F0} ms, {new FileInfo(path).Length:N0} bytes, sampled managed heap delta {(peakBytes - baseBytes) / 1048576d:F1} MiB, Dispatcher ticks {ticks}"));
    }

    private static void CheckAtomicOrderExport(string directory)
    {
        var path = Path.Combine(directory, "replace-check.csv");
        File.WriteAllText(path, "original");
        using var cancellation = new CancellationTokenSource();
        ExpectExportFailure<OperationCanceledException>(() => Wait(OrderExportService.WriteAtomicallyAsync(path, true, async stream =>
        {
            await stream.WriteAsync("partial"u8.ToArray());
            cancellation.Cancel();
        }, () => { }, cancellation.Token)), "cancellation during writing leaves the prior file in place");
        Check(File.ReadAllText(path) == "original" && !Directory.EnumerateFiles(directory, ".*.tmp").Any(), "cancelled export removes the temporary file");
        ExpectExportFailure<IOException>(() => Wait(OrderExportService.WriteAtomicallyAsync(path, false,
            stream => stream.WriteAsync("new"u8.ToArray()).AsTask(), () => { }, default)), "a file that appears without overwrite consent is preserved");
        using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            var blocked = false;
            try
            {
                Wait(OrderExportService.WriteAtomicallyAsync(path, true,
                    stream => stream.WriteAsync("new"u8.ToArray()).AsTask(), () => { }, default));
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException) { blocked = true; }
            Check(blocked, "a locked file cannot be overwritten");
        }
        Check(File.ReadAllText(path) == "original", "collision and lock failures preserve existing contents");
        Wait(OrderExportService.WriteAtomicallyAsync(path, true, stream => stream.WriteAsync("complete"u8.ToArray()).AsTask(), () => { }, default));
        Check(File.ReadAllText(path) == "complete" && !Directory.EnumerateFiles(directory, ".*.tmp").Any(), "authorized overwrite replaces the file only after successful output");
        ExpectExportFailure<OrderExportException>(() => OrderExportService.ValidatePath(path, OrderExportFormat.Pdf), "a mismatched extension is rejected");
        ExpectExportFailure<OrderExportException>(() => OrderExportService.ValidatePath("relative.csv", OrderExportFormat.Csv), "a relative path is rejected");
    }

    private static void ExpectExportFailure<T>(Action export, string message) where T : Exception
    {
        try { export(); }
        catch (T) { Check(true, message); return; }
        Check(false, message);
    }

    private sealed class ExportCommands : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>, IDisposable
    {
        private readonly IDisposable all;
        private IDisposable? subscription;
        private int count;
        public int Count => count;
        public ExportCommands() => all = DiagnosticListener.AllListeners.Subscribe(this);
        public void OnNext(DiagnosticListener listener)
        {
            if (listener.Name == "Microsoft.EntityFrameworkCore") subscription = listener.Subscribe(this);
        }
        public void OnNext(KeyValuePair<string, object?> entry)
        {
            if (entry.Key == RelationalEventId.CommandExecuted.Name) Interlocked.Increment(ref count);
        }
        public void OnError(Exception error) { }
        public void OnCompleted() { }
        public void Dispose() { subscription?.Dispose(); all.Dispose(); }
    }
}
