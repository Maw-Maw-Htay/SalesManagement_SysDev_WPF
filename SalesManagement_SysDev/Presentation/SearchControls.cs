using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;

namespace SalesManagement_SysDev;

public sealed class SearchBarControl : TextBox
{
    public static readonly DependencyProperty PlaceholderProperty = DependencyProperty.Register(nameof(Placeholder), typeof(string),
        typeof(SearchBarControl), new PropertyMetadata(""));
    public string Placeholder { get => (string)GetValue(PlaceholderProperty); set => SetValue(PlaceholderProperty, value); }
    public override void OnApplyTemplate()
    {
        if (GetTemplateChild("PART_Clear") is Button old) old.Click -= ClearKeyword;
        base.OnApplyTemplate();
        if (GetTemplateChild("PART_Clear") is Button button) button.Click += ClearKeyword;
    }
    private void ClearKeyword(object sender, RoutedEventArgs e)
    {
        SetCurrentValue(TextProperty, "");
        GetBindingExpression(TextProperty)?.UpdateSource();
        Focus();
    }
}

public sealed class AdvancedFilterPanel : HeaderedContentControl
{
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(ManagementSearchState), typeof(AdvancedFilterPanel));
    public ManagementSearchState? State { get => (ManagementSearchState?)GetValue(StateProperty); set => SetValue(StateProperty, value); }
    public static readonly DependencyProperty ClearActionProperty = DependencyProperty.Register(nameof(ClearAction), typeof(object), typeof(AdvancedFilterPanel));
    public object? ClearAction { get => GetValue(ClearActionProperty); set => SetValue(ClearActionProperty, value); }
}

/// <summary>Uses the screen's fields in reading order with a configurable column limit.</summary>
public sealed class ResponsiveFilterGrid : Grid
{
    public static readonly DependencyProperty MaximumColumnsProperty = DependencyProperty.Register(nameof(MaximumColumns), typeof(int),
        typeof(ResponsiveFilterGrid), new FrameworkPropertyMetadata(4, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is int count && count > 0);
    public int MaximumColumns
    {
        get => (int)GetValue(MaximumColumnsProperty);
        set => SetValue(MaximumColumnsProperty, value);
    }
    public static readonly DependencyProperty MinimumColumnWidthProperty = DependencyProperty.Register(nameof(MinimumColumnWidth), typeof(double),
        typeof(ResponsiveFilterGrid), new FrameworkPropertyMetadata(215d, FrameworkPropertyMetadataOptions.AffectsMeasure),
        value => value is double width && double.IsFinite(width) && width > 0);
    public double MinimumColumnWidth
    {
        get => (double)GetValue(MinimumColumnWidthProperty);
        set => SetValue(MinimumColumnWidthProperty, value);
    }

    public static readonly DependencyProperty FieldSpanProperty = DependencyProperty.RegisterAttached("FieldSpan", typeof(int),
        typeof(ResponsiveFilterGrid), new FrameworkPropertyMetadata(1, FrameworkPropertyMetadataOptions.AffectsParentMeasure));
    public static int GetFieldSpan(DependencyObject element) => (int)element.GetValue(FieldSpanProperty);
    public static void SetFieldSpan(DependencyObject element, int value) => element.SetValue(FieldSpanProperty, value);
    protected override Size MeasureOverride(Size constraint)
    {
        var columns = double.IsFinite(constraint.Width) ? (int)Math.Clamp(constraint.Width / MinimumColumnWidth, 1, MaximumColumns) : MaximumColumns;
        // With five fields, avoid leaving the final clear action alone below four fields.
        if (MaximumColumns == 5 && Children.Count == 5 && columns == 4) columns = 3;
        if (ColumnDefinitions.Count != columns)
        {
            ColumnDefinitions.Clear();
            for (var i = 0; i < columns; i++) ColumnDefinitions.Add(new ColumnDefinition());
        }
        var row = 0; var column = 0;
        foreach (UIElement field in Children)
        {
            if (field.Visibility == Visibility.Collapsed) continue;
            var span = Math.Min(columns, Math.Max(1, GetFieldSpan(field)));
            if (column + span > columns) { row++; column = 0; }
            SetRow(field, row); SetColumn(field, column); SetColumnSpan(field, span);
            column += span;
            if (column == columns) { row++; column = 0; }
        }
        var count = row + (column > 0 ? 1 : 0);
        if (RowDefinitions.Count != count)
        {
            RowDefinitions.Clear();
            for (var i = 0; i < count; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        }
        return base.MeasureOverride(constraint);
    }
}

public class ResponsiveToolbarGrid : Grid
{
    public ResponsiveToolbarGrid()
    {
        ColumnDefinitions.Add(new ColumnDefinition());
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (var i = 0; i < 3; i++) RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
    }

    protected virtual double GetLeadingWidth(UIElement leading)
    {
        leading.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return leading.DesiredSize.Width;
    }

    protected override Size MeasureOverride(Size constraint)
    {
        if (Children.Count >= 2)
        {
            Children[1].Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            var actions = Children[1] as FrameworkElement;
            var actionWidth = Children[1].DesiredSize.Width - (actions?.Margin.Left ?? 0) - (actions?.Margin.Right ?? 0);
            var wrap = constraint.Width < GetLeadingWidth(Children[0]) + Math.Max(0, actionWidth) + 8;
            SetRow(Children[0], 0); SetColumn(Children[0], 0); SetColumnSpan(Children[0], wrap ? 2 : 1);
            SetRow(Children[1], wrap ? 1 : 0); SetColumn(Children[1], wrap ? 0 : 1); SetColumnSpan(Children[1], wrap ? 2 : 1);
            if (actions != null) actions.Margin = wrap ? new Thickness(0, 6, 0, 0) : new Thickness(8, 0, 0, 0);
            if (Children.Count > 2) { SetRow(Children[2], 2); SetColumnSpan(Children[2], 2); }
        }
        return base.MeasureOverride(constraint);
    }
}

public sealed class SearchToolbarGrid : ResponsiveToolbarGrid
{
    protected override double GetLeadingWidth(UIElement leading) => 260;
}

public sealed class DateRangeFilterControl : HeaderedContentControl
{
    private DatePicker? from, to;
    private bool invalidFrom, invalidTo;
    private ManagementSearchState? subscribedState;
    public static readonly DependencyProperty StateProperty = DependencyProperty.Register(nameof(State), typeof(ManagementSearchState),
        typeof(DateRangeFilterControl), new PropertyMetadata(null, (_, _) => { }));
    public ManagementSearchState? State { get => (ManagementSearchState?)GetValue(StateProperty); set => SetValue(StateProperty, value); }
    public static readonly DependencyProperty ErrorProperty = DependencyProperty.Register(nameof(Error), typeof(string), typeof(DateRangeFilterControl), new PropertyMetadata(""));
    public string Error { get => (string)GetValue(ErrorProperty); private set => SetValue(ErrorProperty, value); }
    public static readonly DependencyProperty ShowQuickRangesProperty = DependencyProperty.Register(nameof(ShowQuickRanges),
        typeof(bool), typeof(DateRangeFilterControl), new PropertyMetadata(true));
    public bool ShowQuickRanges { get => (bool)GetValue(ShowQuickRangesProperty); set => SetValue(ShowQuickRangesProperty, value); }
    public static readonly DependencyProperty QuickRangeProperty = DependencyProperty.Register(nameof(QuickRange), typeof(string), typeof(DateRangeFilterControl), new PropertyMetadata("All"));
    public string QuickRange { get => (string)GetValue(QuickRangeProperty); private set => SetValue(QuickRangeProperty, value); }
    public RelayCommand QuickCommand { get; }
    public DateRangeFilterControl()
    {
        QuickCommand = new RelayCommand(value => SetRange(value as string ?? "All"),
            _ => from?.IsEnabled == true && to?.IsEnabled == true);
        Loaded += (_, _) => Attach();
        Unloaded += (_, _) => Detach();
    }
    private void Attach()
    {
        Detach();
        var pickers = LogicalDescendants(this).OfType<DatePicker>().ToArray();
        if (pickers.Length < 2) return;
        from = pickers[0]; to = pickers[1];
        from.Tag = "開始日"; to.Tag = "終了日";
        from.SelectedDateChanged += Changed; to.SelectedDateChanged += Changed;
        from.DateValidationError += Invalid; to.DateValidationError += Invalid;
        from.LostKeyboardFocus += DateLostFocus; to.LostKeyboardFocus += DateLostFocus;
        from.IsEnabledChanged += DatesEnabledChanged; to.IsEnabledChanged += DatesEnabledChanged;
        subscribedState = State;
        if (subscribedState != null) subscribedState.Cleared += ClearInvalidText;
        UpdateState();
    }
    private static IEnumerable<DependencyObject> LogicalDescendants(DependencyObject root)
    {
        foreach (var child in LogicalTreeHelper.GetChildren(root).OfType<DependencyObject>())
        {
            yield return child;
            foreach (var descendant in LogicalDescendants(child)) yield return descendant;
        }
    }
    private void Detach()
    {
        if (subscribedState != null) subscribedState.Cleared -= ClearInvalidText;
        subscribedState = null;
        foreach (var picker in new[] { from, to }.OfType<DatePicker>())
        {
            picker.SelectedDateChanged -= Changed; picker.DateValidationError -= Invalid; picker.LostKeyboardFocus -= DateLostFocus;
            picker.IsEnabledChanged -= DatesEnabledChanged;
        }
    }
    private void ClearInvalidText()
    {
        invalidFrom = invalidTo = false;
        foreach (var picker in new[] { from, to }.OfType<DatePicker>())
            picker.SetCurrentValue(DatePicker.TextProperty, picker.SelectedDate?.ToString("yyyy/MM/dd") ?? "");
        UpdateState();
    }
    private void Changed(object? sender, SelectionChangedEventArgs e)
    {
        if (ReferenceEquals(sender, from)) invalidFrom = false; else invalidTo = false;
        UpdateState();
    }
    private void Invalid(object? sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        if (ReferenceEquals(sender, from)) invalidFrom = true; else invalidTo = true;
        UpdateState();
    }
    private void DateLostFocus(object sender, System.Windows.Input.KeyboardFocusChangedEventArgs e)
    {
        var picker = (DatePicker)sender;
        if (string.IsNullOrWhiteSpace(picker.Text) || DateTime.TryParse(picker.Text, out _))
        {
            if (ReferenceEquals(picker, from)) invalidFrom = false; else invalidTo = false;
            UpdateState();
        }
    }
    private void UpdateState()
    {
        var first = from?.SelectedDate?.Date; var last = to?.SelectedDate?.Date;
        Error = invalidFrom || invalidTo ? "日付を正しい形式で入力してください。"
            : first > last ? "開始日は終了日以前を指定してください。" : "";
        State?.SetInvalidDate(this, Error.Length > 0);
        var today = DateTime.Today;
        QuickRange = Error.Length > 0 ? "" : first == null && last == null ? "All"
            : first == today && last == today ? "Today"
            : first == today.AddDays(-6) && last == today ? "SevenDays"
            : first == new DateTime(today.Year, today.Month, 1) && last == today ? "Month" : "";
        QuickCommand.Refresh();
    }
    private void DatesEnabledChanged(object sender, DependencyPropertyChangedEventArgs e) => QuickCommand.Refresh();
    private void SetRange(string preset)
    {
        if (from == null || to == null || !from.IsEnabled || !to.IsEnabled) return;
        void Change()
        {
            QuickRange = "";
            var today = DateTime.Today;
            DateTime? first = preset switch { "Today" => today, "SevenDays" => today.AddDays(-6), "Month" => new(today.Year, today.Month, 1), _ => null };
            from.SetCurrentValue(DatePicker.SelectedDateProperty, first);
            to.SetCurrentValue(DatePicker.SelectedDateProperty, preset == "All" ? null : today);
            from.GetBindingExpression(DatePicker.SelectedDateProperty)?.UpdateSource();
            to.GetBindingExpression(DatePicker.SelectedDateProperty)?.UpdateSource();
            ClearInvalidText();
        }
        if (State != null) State.Edit(Change); else Change();
    }
}

public sealed class QuickDateSelectedConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => Equals(value, parameter);
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
