using System.Windows.Controls;

namespace SalesManagement_SysDev;

/// <summary>Uses the same removable condition chips as the order list.</summary>
internal static class HistorySearchConditions
{
    internal static ManagementSearchState Create(TextBox keyword, ComboBox module, ComboBox operation,
        TextBox actor, DatePicker from, DatePicker to, string operationLabel, string periodLabel,
        Action clearDates, Action<Action> edit)
    {
        string ChoiceText(ComboBox box) => box.SelectedItem is ComboBoxItem item
            ? item.Content?.ToString() ?? "" : box.SelectedItem?.ToString() ?? "";
        return new ManagementSearchState(() => keyword.Text, () => { }, edit,
            SearchCondition.Text("キーワード", () => keyword.Text, keyword.Clear),
            SearchCondition.Choice("管理名", () => module.SelectedIndex > 0,
                () => ChoiceText(module), () => module.SelectedIndex = 0),
            SearchCondition.Choice(operationLabel, () => operation.SelectedIndex > 0,
                () => ChoiceText(operation), () => operation.SelectedIndex = 0),
            SearchCondition.Text("操作担当者", () => actor.Text, actor.Clear),
            SearchCondition.Dates(periodLabel, () => from.SelectedDate, () => to.SelectedDate, clearDates));
    }
}
