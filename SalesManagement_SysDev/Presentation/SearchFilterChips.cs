using System.Collections.ObjectModel;
using System.ComponentModel;

namespace SalesManagement_SysDev;

public sealed class SearchFilterChip(string text, Action remove)
{
    public string Text { get; } = text;
    public RelayCommand RemoveCommand { get; } = new(remove);
}

/// <summary>Display and clear behavior only. Each screen supplies its own conditions and query callbacks.</summary>
public sealed class SearchCondition(string label, Func<string?> displayValue, Action clear)
{
    public string Label { get; } = label;
    public Func<string?> DisplayValue { get; } = displayValue;
    public Action Clear { get; } = clear;

    public static SearchCondition Text(string label, Func<string> read, Action clear) =>
        new(label, () => string.IsNullOrWhiteSpace(read()) ? null : read().Trim(), clear);

    public static SearchCondition Choice(string label, Func<bool> active, Func<string?> readLabel, Action clear) =>
        new(label, () => active() ? readLabel() ?? "選択値を確認してください" : null, clear);

    public static SearchCondition Dates(string label, Func<DateTime?> from, Func<DateTime?> to, Action clear,
        Func<bool>? unset = null) => new(label, () => unset?.Invoke() == true ? "未設定のみ"
            : from().HasValue || to().HasValue ? DateRangeText(from(), to()) : null, clear);

    public static string DateRangeText(DateTime? from, DateTime? to) =>
        $"{from?.ToString("yyyy/MM/dd") ?? "開始日なし"} ～ {to?.ToString("yyyy/MM/dd") ?? "終了日なし"}";
}

public sealed class ManagementSearchState : INotifyPropertyChanged
{
    private readonly Func<string> keyword;
    private readonly Action<Action> edit;
    private readonly IReadOnlyList<SearchCondition> conditions;
    private readonly HashSet<object> invalidRanges = [];
    public ObservableCollection<SearchFilterChip> Chips { get; } = [];
    public int AdvancedCount => Chips.Count;
    public string Caption => AdvancedCount == 0 ? "詳細条件" : $"詳細条件 ({AdvancedCount})";
    public bool HasConditions => AdvancedCount > 0 || !string.IsNullOrWhiteSpace(keyword()) || invalidRanges.Count > 0;
    public bool HasInvalidDates => invalidRanges.Count > 0;
    public RelayCommand ClearCommand { get; }
    public event PropertyChangedEventHandler? PropertyChanged;
    public event Action? Cleared;

    public ManagementSearchState(Func<string> keyword, Action clear, Action<Action> edit, params SearchCondition[] conditions)
    {
        this.keyword = keyword;
        this.edit = edit;
        this.conditions = conditions;
        ClearCommand = new RelayCommand(() => Edit(() =>
        {
            invalidRanges.Clear();
            clear();
            Cleared?.Invoke();
        }));
        Refresh();
    }

    public void Edit(Action change)
    {
        edit(change);
        Refresh();
    }

    public void SetInvalidDate(object range, bool invalid)
    {
        if (invalid) invalidRanges.Add(range); else invalidRanges.Remove(range);
        Refresh();
    }

    public void ClearInvalidDates()
    {
        invalidRanges.Clear();
        Refresh();
    }

    public void Refresh()
    {
        var next = conditions.Select(condition => (Condition: condition, Value: condition.DisplayValue()))
            .Where(item => item.Value != null).ToArray();
        if (!Chips.Select(chip => chip.Text).SequenceEqual(next.Select(item => $"{item.Condition.Label}：{item.Value}")))
        {
            Chips.Clear();
            foreach (var item in next)
            {
                var condition = item.Condition;
                Chips.Add(new SearchFilterChip($"{condition.Label}：{item.Value}", () => Edit(condition.Clear)));
            }
            PropertyChanged?.Invoke(this, new(nameof(Chips)));
            PropertyChanged?.Invoke(this, new(nameof(AdvancedCount)));
            PropertyChanged?.Invoke(this, new(nameof(Caption)));
        }
        PropertyChanged?.Invoke(this, new(nameof(HasConditions)));
        PropertyChanged?.Invoke(this, new(nameof(HasInvalidDates)));
    }
}
