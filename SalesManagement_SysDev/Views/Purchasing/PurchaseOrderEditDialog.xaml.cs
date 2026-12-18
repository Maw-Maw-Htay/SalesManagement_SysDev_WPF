using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public sealed class PurchaseOrderEditLine
{
    public int ProductId { get; set; }
    public int Quantity { get; set; }
}

public partial class PurchaseOrderEditDialog : Window
{
    private readonly IReadOnlyList<PurchaseProductOption> products;
    public IReadOnlyList<PurchaseLineInput> EditedLines { get; private set; } = [];
    public int MakerId => (int)(MakerInput.SelectedValue ?? 0);
    public DateTime? EditedOrderDate => OrderDateInput.SelectedDate;
    public DateTime? EditedReceiptDate => ReceiptDateInput.SelectedDate;

    public PurchaseOrderEditDialog(PurchaseOrderDetail detail, PurchaseCatalog catalog)
    {
        InitializeComponent();
        products = catalog.Products;
        MakerInput.ItemsSource = catalog.Makers;
        MakerInput.SelectedValue = detail.Order.MakerId;
        OrderDateInput.SelectedDate = detail.Order.OrderDate;
        ReceiptDateInput.SelectedDate = detail.RequestedReceiptDate;
        ((DataGridComboBoxColumn)LinesGrid.Columns[0]).ItemsSource = products;
        LinesGrid.ItemsSource = new ObservableCollection<PurchaseOrderEditLine>(detail.Lines
            .Select(x => new PurchaseOrderEditLine { ProductId = x.ProductId, Quantity = x.OrderedQuantity }));
    }

    private ObservableCollection<PurchaseOrderEditLine> Lines => (ObservableCollection<PurchaseOrderEditLine>)LinesGrid.ItemsSource;

    private void AddLine_Click(object sender, RoutedEventArgs e)
    {
        var makerId = MakerId;
        var product = products.FirstOrDefault(x => x.MakerId == makerId && Lines.All(line => line.ProductId != x.Id));
        if (product == null) { ErrorText.Text = "追加できる商品がありません。仕入先を確認してください。"; return; }
        Lines.Add(new PurchaseOrderEditLine { ProductId = product.Id, Quantity = 1 });
        ErrorText.Text = "";
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { DataContext: PurchaseOrderEditLine line }) Lines.Remove(line);
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        LinesGrid.CommitEdit(DataGridEditingUnit.Cell, true);
        LinesGrid.CommitEdit(DataGridEditingUnit.Row, true);
        if (MakerId <= 0) { ErrorText.Text = "仕入先を選択してください。"; return; }
        if (EditedOrderDate == null) { ErrorText.Text = "発注日を入力してください。"; return; }
        if (Lines.Count == 0) { ErrorText.Text = "発注明細を1件以上追加してください。"; return; }
        if (Lines.Any(x => x.ProductId <= 0 || x.Quantity <= 0)) { ErrorText.Text = "商品と1以上の発注数量を確認してください。"; return; }
        if (Lines.Select(x => x.ProductId).Distinct().Count() != Lines.Count) { ErrorText.Text = "同じ商品を重複して明細に追加できません。"; return; }
        if (Lines.Any(x => products.FirstOrDefault(p => p.Id == x.ProductId)?.MakerId != MakerId))
        { ErrorText.Text = "仕入先と商品が一致しません。"; return; }
        EditedLines = Lines.Select(x => new PurchaseLineInput(x.ProductId, x.Quantity)).ToArray();
        DialogResult = true;
    }
}
