using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public partial class SalesAnalyticsView : UserControl
{
    public event EventHandler? BackRequested;

    public SalesAnalyticsView()
    {
        InitializeComponent();
        DataContext = new SalesAnalyticsViewModel([]);
    }

    public void UpdateSalesSnapshot(IReadOnlyList<SalesRecord> sales) =>
        ((SalesAnalyticsViewModel)DataContext).UpdateSalesSnapshot(sales);

    private void Back_Click(object sender, RoutedEventArgs e) => BackRequested?.Invoke(this, EventArgs.Empty);
}
