using System.Collections.Specialized;
using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;

namespace SalesManagement_SysDev;

public static class ManagementSelection
{
    public static readonly DependencyProperty ContextProperty = DependencyProperty.RegisterAttached(
        "Context", typeof(object), typeof(ManagementSelection), new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.Inherits));
    public static readonly DependencyProperty IsCheckedProperty = DependencyProperty.RegisterAttached(
        "IsChecked", typeof(bool), typeof(ManagementSelection), new FrameworkPropertyMetadata(false, CheckedChanged));
    public static object? GetContext(DependencyObject target) => target.GetValue(ContextProperty);
    internal static void SetContext(DependencyObject target, object value) => target.SetValue(ContextProperty, value);
    public static bool GetIsChecked(DependencyObject target) => (bool)target.GetValue(IsCheckedProperty);
    public static void SetIsChecked(DependencyObject target, bool value) => target.SetValue(IsCheckedProperty, value);
    private static void CheckedChanged(DependencyObject target, DependencyPropertyChangedEventArgs e)
    {
        if (target is DataGridRow row && GetContext(row) is IManagementSelectionContext context
            && context.IsChecked(row.Item) != (bool)e.NewValue) context.SetChecked(row.Item, (bool)e.NewValue);
    }
}

internal interface IManagementSelectionContext
{
    bool IsChecked(object record);
    void SetChecked(object record, bool selected);
}

/// <summary>Connects the common page/grid selection to each list's existing state and commands.</summary>
internal sealed class ManagementSelectionPresenter<T> : ViewModelBase, IManagementSelectionContext where T : class
{
    private readonly DataGrid grid;
    private readonly Func<IReadOnlyList<T>> rows;
    private readonly Func<T, object> id;
    private readonly Func<T, bool> eligible;
    private readonly Func<T, bool> selectedFlag;
    private readonly Func<bool> canInteract;
    private readonly Func<int>? totalCount;
    private readonly Action? clearModule;
    private readonly Action<IReadOnlyList<T>>? changed;
    private readonly Func<string?, IEnumerable<T>?>? externalSelection;
    private readonly bool ownsFlags;
    private readonly HashSet<object> checkedIds = [];
    private readonly HashSet<INotifyPropertyChanged> watched = new(ReferenceEqualityComparer.Instance);
    private readonly ManagementPageSelection<T> page;
    private readonly ManagementGridSelection<T> behavior;
    private INotifyCollectionChanged? collection;
    private object? sourceIdentity;
    private bool updating;

    public ManagementSelectionPresenter(DataGrid grid, INotifyPropertyChanged? owner, Func<IReadOnlyList<T>> rows,
        Func<T, object> id, Func<T, bool> eligible, Func<T, Task> openDetails,
        Func<T, bool>? selected = null, Action<T, bool>? setSelected = null,
        Action? clear = null, Func<int>? totalCount = null, Func<bool>? canInteract = null,
        bool hasSelectionColumn = true, string noun = "データ",
        Action<IReadOnlyList<T>>? changed = null, Func<string?, IEnumerable<T>?>? externalSelection = null)
    {
        this.grid = grid; this.rows = rows; this.id = id; this.eligible = eligible;
        this.totalCount = totalCount; this.canInteract = canInteract ?? (() => true);
        clearModule = clear; this.changed = changed; this.externalSelection = externalSelection;
        ownsFlags = selected == null;
        selectedFlag = selected ?? (row => checkedIds.Contains(id(row)));
        page = new(rows, id, eligible, selectedFlag,
            setSelected ?? ((row, value) => { if (value) checkedIds.Add(id(row)); else checkedIds.Remove(id(row)); }),
            SelectionChanged);
        ClearSelectionCommand = new(Clear, () => CanInteract && HasSelection);
        TogglePageSelectionCommand = new(() => Apply(PageSelectionState == true ? [] : rows()), () => CanSelectAll);
        grid.Resources.MergedDictionaries.Add(new ResourceDictionary
        { Source = new Uri("/SalesManagement_SysDev;component/Resources/ManagementSelection.xaml", UriKind.Relative) });
        grid.SelectionMode = DataGridSelectionMode.Extended;
        grid.SelectionUnit = DataGridSelectionUnit.FullRow;
        grid.IsSynchronizedWithCurrentItem = false;
        grid.RowStyle = (Style)grid.FindResource("ManagementNativeSelectionRow");
        InstallColumn(hasSelectionColumn, noun);
        ManagementSelection.SetContext(grid, this);
        behavior = new(grid, rows, id, () => page.SelectedRows, Apply, eligible,
            selectedFlag,
            (row, value) => Apply(value ? page.SelectedRows.Append(row) : page.SelectedRows.Where(item => !Equals(id(item), id(row)))),
            () => CanInteract, openDetails, () => CanSelectAll, Clear);
        grid.LoadingRow += (_, e) => UpdateToggle(e.Row);
        sourceIdentity = grid.ItemsSource;
        ((INotifyCollectionChanged)grid.Items).CollectionChanged += GridItemsChanged;
        if (owner != null) owner.PropertyChanged += OwnerChanged;
        WatchRows();
        Refresh();
    }

    public bool CanInteract => canInteract();
    public int SelectedCount => totalCount?.Invoke() ?? page.Count;
    public bool HasSelection => SelectedCount > 0;
    public bool HasSingleSelection => page.Count == 1;
    internal IReadOnlyList<T> SelectedRows => page.SelectedRows;
    public string SelectionText => $"{SelectedCount:N0}件選択中";
    public bool CanSelectAll => CanInteract && page.CanSelectAll;
    public bool? PageSelectionState
    {
        get => page.State;
        set
        {
            if (value == page.State) return;
            Apply(page.State == true ? [] : rows());
            _ = grid.Dispatcher.InvokeAsync(Refresh, System.Windows.Threading.DispatcherPriority.DataBind);
        }
    }
    public RelayCommand ClearSelectionCommand { get; }
    public RelayCommand TogglePageSelectionCommand { get; }
    bool IManagementSelectionContext.IsChecked(object record) => record is T row && selectedFlag(row);
    void IManagementSelectionContext.SetChecked(object record, bool selected)
    {
        if (record is T row && eligible(row))
            Apply(selected ? page.SelectedRows.Append(row) : page.SelectedRows.Where(item => !Equals(id(item), id(row))));
    }

    private void UpdateToggle(DataGridRow container)
    {
        if (container.Item is not T row) return;
        ManagementSelection.SetContext(container, this);
        container.SetCurrentValue(ManagementSelection.IsCheckedProperty, selectedFlag(row));
    }

    private void Apply(IEnumerable<T> selected)
    {
        if (!CanInteract || updating) return;
        updating = true;
        try { page.Apply(selected); changed?.Invoke(page.SelectedRows); }
        finally { updating = false; }
        Refresh();
    }

    private void Clear()
    {
        updating = true;
        try { clearModule?.Invoke(); page.Clear(); changed?.Invoke([]); }
        finally { updating = false; }
        Refresh();
    }

    private void SelectionChanged() { if (!updating) Refresh(); }

    private void OwnerChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (updating) return;
        if (externalSelection?.Invoke(e.PropertyName) is { } selected) { Apply(selected); return; }
        if (e.PropertyName == "Rows")
        {
            if (ownsFlags) checkedIds.Clear();
            behavior.EndDrag();
        }
        WatchRows();
        Refresh();
    }

    private void WatchRows()
    {
        var next = rows() as INotifyCollectionChanged;
        if (!ReferenceEquals(next, collection))
        {
            if (collection != null) collection.CollectionChanged -= RowsChanged;
            collection = next;
            if (collection != null) collection.CollectionChanged += RowsChanged;
        }
        var present = rows().OfType<INotifyPropertyChanged>().ToHashSet(ReferenceEqualityComparer.Instance);
        foreach (var old in watched.Where(item => !present.Contains(item)).ToArray())
        { old.PropertyChanged -= RowChanged; watched.Remove(old); }
        foreach (var item in rows().OfType<INotifyPropertyChanged>())
            if (watched.Add(item)) item.PropertyChanged += RowChanged;
    }

    private void RowsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (updating) return;
        if (ownsFlags && e.Action == NotifyCollectionChangedAction.Reset) checkedIds.Clear();
        behavior.EndDrag();
        WatchRows();
        Refresh();
    }

    private void GridItemsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (updating) return;
        if (ownsFlags)
        {
            if (!ReferenceEquals(sourceIdentity, grid.ItemsSource)) checkedIds.Clear();
            else checkedIds.IntersectWith(rows().Select(id));
        }
        sourceIdentity = grid.ItemsSource;
        behavior.EndDrag(); WatchRows(); Refresh();
    }

    private void RowChanged(object? sender, PropertyChangedEventArgs e)
    { if (!updating) Refresh(); }

    internal void Refresh()
    {
        if (updating) return;
        foreach (var name in new[] { nameof(SelectedCount), nameof(HasSelection), nameof(HasSingleSelection), nameof(SelectionText),
                     nameof(CanInteract), nameof(CanSelectAll), nameof(PageSelectionState) }) Notify(name);
        ClearSelectionCommand.Refresh(); TogglePageSelectionCommand.Refresh();
        behavior.Synchronize();
        foreach (var row in rows())
            if (grid.ItemContainerGenerator.ContainerFromItem(row) is DataGridRow container) UpdateToggle(container);
    }

    private void InstallColumn(bool exists, string noun)
    {
        var column = exists ? (DataGridTemplateColumn)grid.Columns[0] : new DataGridTemplateColumn();
        column.Width = new DataGridLength(40); column.MinWidth = column.MaxWidth = 40;
        column.CanUserResize = column.CanUserSort = false; column.IsReadOnly = false;
        column.HeaderStyle = (Style)grid.FindResource("OrderTableCenterHeader");
        var header = new StackPanel();
        header.Children.Add(new TextBlock { Text = "選択", FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center });
        var all = new CheckBox { IsThreeState = true, HorizontalAlignment = HorizontalAlignment.Center,
            ToolTip = $"表示中の{noun}をすべて選択／解除" };
        System.Windows.Automation.AutomationProperties.SetName(all, $"表示中の{noun}をすべて選択／解除");
        all.SetBinding(CheckBox.IsCheckedProperty, new Binding(nameof(PageSelectionState))
        { Source = this, Mode = BindingMode.TwoWay, UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
        all.SetBinding(UIElement.IsEnabledProperty, new Binding(nameof(CanSelectAll)) { Source = this });
        header.Children.Add(all); column.Header = header; column.HeaderTemplate = null;
        var check = new FrameworkElementFactory(typeof(CheckBox));
        check.SetValue(FrameworkElement.HorizontalAlignmentProperty, HorizontalAlignment.Center);
        check.SetValue(FrameworkElement.VerticalAlignmentProperty, VerticalAlignment.Center);
        check.SetBinding(CheckBox.IsCheckedProperty, new Binding
        { Path = new PropertyPath("(0)", ManagementSelection.IsCheckedProperty),
            RelativeSource = new RelativeSource(RelativeSourceMode.FindAncestor, typeof(DataGridRow), 1), Mode = BindingMode.TwoWay });
        var enabled = new MultiBinding { Converter = new EligibilityConverter(this) };
        enabled.Bindings.Add(new Binding()); enabled.Bindings.Add(new Binding(nameof(CanInteract)) { Source = this });
        check.SetBinding(UIElement.IsEnabledProperty, enabled);
        column.CellTemplate = new DataTemplate { VisualTree = check };
        if (!exists) grid.Columns.Insert(0, column);
    }

    private sealed class EligibilityConverter(ManagementSelectionPresenter<T> owner) : IMultiValueConverter
    {
        public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture) =>
            values.Length > 1 && values[1] is true && values[0] is T row && owner.eligible(row);
        public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
            throw new NotSupportedException();
    }
}
