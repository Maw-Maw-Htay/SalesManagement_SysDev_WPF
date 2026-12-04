using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public partial class SalesAnalyticsWindow : UserControl
{
    public event EventHandler? BackRequested;

    public SalesAnalyticsWindow()
    {
        InitializeComponent();
        AnalyticsView.BackRequested += (_, _) => BackRequested?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateSalesSnapshot(IReadOnlyList<SalesRecord> sales) =>
        AnalyticsView.UpdateSalesSnapshot(sales);
}
