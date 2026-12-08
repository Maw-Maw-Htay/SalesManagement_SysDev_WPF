using System.Windows;

namespace SalesManagement_SysDev;

public partial class RestoreConfirmationWindow : Window
{
    internal RestoreConfirmationWindow(IReadOnlyList<HiddenDataRow> rows)
    {
        InitializeComponent();
        Width = Math.Min(650, SystemParameters.WorkArea.Width * 0.92);
        MaxHeight = SystemParameters.WorkArea.Height * 0.88;
        if (rows.Count == 1)
        {
            var row = rows[0];
            var fields = new List<HistoryDetailField> { new("対象管理", row.Module), new("対象番号", row.Code), new("名称", row.Name) };
            if (!string.IsNullOrWhiteSpace(row.Reason)) fields.Add(new("非表示理由", row.Reason));
            if (row.HiddenAt.HasValue) fields.Add(new("非表示日時", new HiddenDataSelection(row, () => { }).HiddenTime));
            if (!string.IsNullOrWhiteSpace(row.Actor)) fields.Add(new("実行担当者", row.Actor));
            if (!string.IsNullOrWhiteSpace(row.Comment)) fields.Add(new("詳細コメント", row.Comment));
            TargetFields.ItemsSource = fields;
        }
        else
        {
            Prompt.Text = $"選択した{rows.Count:N0}件のデータを通常表示に戻します。よろしいですか？";
            SingleTarget.Visibility = Visibility.Collapsed;
            Targets.ItemsSource = rows.Select(row => new HiddenDataSelection(row, () => { })).ToArray();
            Targets.Visibility = Visibility.Visible;
        }
        ReasonPanel.Visibility = rows.Any(row => row.CanRecordRestore) ? Visibility.Visible : Visibility.Collapsed;
        AuditNotice.Visibility = rows.Any(row => !row.CanRecordRestore) ? Visibility.Visible : Visibility.Collapsed;
    }

    public string Reason => ReasonInput.Text.Trim();

    private void Restore_Click(object sender, RoutedEventArgs e) => DialogResult = true;
}
