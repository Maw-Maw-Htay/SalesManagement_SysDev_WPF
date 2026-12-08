using System.Globalization;
using System.Windows;

namespace SalesManagement_SysDev;

public partial class OperationHistoryDetailWindow : Window
{
    private readonly int? employeeId;

    internal OperationHistoryDetailWindow(Window owner, HistoryEventRow row, bool canOpenTarget)
    {
        InitializeComponent();
        Owner = owner;
        Width = Math.Min(680, SystemParameters.WorkArea.Width * 0.92);
        MaxHeight = SystemParameters.WorkArea.Height * 0.88;
        employeeId = row.EmployeeId;
        DataContext = new OperationHistoryDetail(row);
        OpenTarget.Visibility = canOpenTarget && employeeId.HasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private async void OpenTarget_Click(object sender, RoutedEventArgs e)
    {
        if (!OpenTarget.IsEnabled || employeeId is not int id) return;
        OpenTarget.IsEnabled = false;
        var actor = AppSession.Employee;
        try
        {
            var detail = await Task.Run(() => EmployeeService.GetDetail(id, visibleOnly: true));
            if (!IsVisible || !ReferenceEquals(actor, AppSession.Employee)) return;
            if (detail != null) new EmployeeDetailDialog(detail, canManage: false, this).ShowDialog();
            else F_OrderNotice.Show(this, "社員詳細", "対象の社員を参照できません。", OrderNoticeKind.Information);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            if (IsVisible) F_OrderNotice.Show(this, "社員詳細", "対象の社員を参照できません。", OrderNoticeKind.Warning);
        }
        finally { OpenTarget.IsEnabled = true; }
    }
}

internal sealed record HistoryDetailField(string Name, string Value);

internal sealed class OperationHistoryDetail
{
    internal OperationHistoryDetail(HistoryEventRow row)
    {
        var fields = new List<HistoryDetailField>
        {
            new("操作日時", row.Timestamp), new("対象管理", row.Module), new("操作種別", row.OperationLabel),
            new("対象番号", row.TargetNumber), new("対象名称", row.TargetName), new("実行担当者", row.ActorName)
        };
        var comparisons = new List<OrderHistoryComparison>();
        var reason = row.VisibilityEntry?.Reason;
        Notes = row.VisibilityEntry?.Comment ?? "";
        if (row.EmployeeEntry is { } assignment)
        {
            AddChange("営業所", assignment.BeforeOfficeName, assignment.AfterOfficeName);
            AddChange("役割", assignment.BeforeRoleName, assignment.AfterRoleName);
        }
        if (row.InventoryEntry is { } stock)
        {
            if (stock.Kind is InventoryActivityKind.Receipt or InventoryActivityKind.OrderConfirmation) Notes = stock.Reason;
            else reason = stock.Reason;
            AddChange("現在庫数", stock.Before?.ToString("N0", CultureInfo.CurrentCulture), stock.After?.ToString("N0", CultureInfo.CurrentCulture));
            if (stock.Before is int before && stock.After is int after && before != after)
                comparisons.Add(new("増減", "—", ((long)after - before).ToString("+#,0;-#,0;0", CultureInfo.CurrentCulture), true));
        }
        if (!string.IsNullOrWhiteSpace(reason)) fields.Add(new("操作理由", reason));
        Fields = fields;
        Comparisons = comparisons;

        void AddChange(string label, string? before, string? after)
        {
            if (before == after || string.IsNullOrWhiteSpace(after)) return;
            comparisons.Add(new(label, string.IsNullOrWhiteSpace(before) ? "未記録" : before, after, true));
        }
    }

    public IReadOnlyList<HistoryDetailField> Fields { get; }
    public IReadOnlyList<OrderHistoryComparison> Comparisons { get; }
    public string Notes { get; }
    public bool HasNotes => !string.IsNullOrWhiteSpace(Notes);
    public bool ShowComparisons => Comparisons.Count > 0;
    public bool ShowMissingComparison => !ShowComparisons;
}
