using System.Windows;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

/// <summary>Reusable result surface for management actions; navigation is performed by the caller after closing.</summary>
public partial class ManagementCompletionDialog : Window
{
    private readonly DispatcherTimer autoClose = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTime lastInteraction = DateTime.UtcNow;

    public ManagementCompletionDialog(int successCount, int failureCount, string failureDetails = "")
    {
        InitializeComponent();
        if (failureCount > 0)
        {
            TitleText.Text = successCount == 0 ? "受注を非表示にできませんでした" : "受注の非表示結果";
            MessageText.Text = "失敗した受注の内容を確認してください。成功分は履歴管理の「非表示データ」で確認できます。";
        }
        SuccessText.Text = $"成功：{successCount:N0}件";
        FailureText.Text = $"失敗：{failureCount:N0}件";
        if (failureCount > 0)
        {
            FailureDetailsText.Text = failureDetails;
            FailureDetailsText.Visibility = Visibility.Visible;
        }
        autoClose.Tick += (_, _) =>
        {
            if (DateTime.UtcNow - lastInteraction >= TimeSpan.FromSeconds(5)) Close();
        };
        PreviewMouseMove += (_, _) => lastInteraction = DateTime.UtcNow;
        PreviewKeyDown += (_, _) => lastInteraction = DateTime.UtcNow;
        PreviewTouchDown += (_, _) => lastInteraction = DateTime.UtcNow;
        Loaded += (_, _) =>
        {
            lastInteraction = DateTime.UtcNow;
            if (failureCount == 0) autoClose.Start();
        };
        Closed += (_, _) => autoClose.Stop();
    }

    private void CloseClick(object sender, RoutedEventArgs e) => Close();
}
