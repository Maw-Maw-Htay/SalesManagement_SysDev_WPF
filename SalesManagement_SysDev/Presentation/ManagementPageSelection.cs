namespace SalesManagement_SysDev;

/// <summary>Current-page checkbox selection, extracted from 注文管理. Business eligibility stays with the caller.</summary>
public sealed class ManagementPageSelection<T>(Func<IEnumerable<T>> rows, Func<T, object> recordId, Func<T, bool> canSelect,
    Func<T, bool> isSelected, Action<T, bool> setSelected, Action changed) where T : class
{
    public bool IsUpdating { get; private set; }
    public IReadOnlyList<T> SelectedRows => rows().Where(isSelected).ToArray();
    public int Count => rows().Count(isSelected);
    public bool HasSelection => Count > 0;
    public string Text => $"{Count:N0}件選択中";
    public bool CanSelectAll => rows().Any(canSelect);
    public bool? State => !rows().Any(isSelected) ? false
        : rows().All(row => !canSelect(row) || isSelected(row)) ? true : null;

    public void Apply(IEnumerable<T> selectedRows)
    {
        var selected = selectedRows.Select(recordId).ToHashSet();
        IsUpdating = true;
        try
        {
            foreach (var row in rows()) setSelected(row, canSelect(row) && selected.Contains(recordId(row)));
        }
        finally { IsUpdating = false; }
        changed();
    }

    public void SelectAll(bool selected) => Apply(selected ? rows() : []);
    public void Clear() => Apply([]);
}
