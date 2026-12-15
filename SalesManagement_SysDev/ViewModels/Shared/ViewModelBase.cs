using System.ComponentModel;
using System.Collections.ObjectModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;

namespace SalesManagement_SysDev;

public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    private ManagementSearchState? searchUi;
    private int searchEditDepth;
    private Action? deferredSearch;

    public ManagementSearchState SearchUi => searchUi ??= CreateSearchUi();
    public ObservableCollection<SearchFilterChip> ActiveFilterChips => SearchUi.Chips;
    public int ActiveSearchChipCount => SearchUi.AdvancedCount;

    protected virtual ManagementSearchState CreateSearchUi() => new(() => "", () => { }, BatchSearchUpdates);

    internal void BatchSearchUpdates(Action edit)
    {
        searchEditDepth++;
        try { edit(); }
        finally
        {
            if (--searchEditDepth == 0)
            {
                var refresh = deferredSearch;
                deferredSearch = null;
                refresh?.Invoke();
                searchUi?.Refresh();
                PropertyChanged?.Invoke(this, new(nameof(ActiveSearchChipCount)));
            }
        }
    }

    protected bool DeferSearch(Action refresh)
    {
        if (searchEditDepth == 0) return false;
        deferredSearch = refresh;
        return true;
    }

    protected void Notify([CallerMemberName] string? name = null)
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        if (searchUi == null) return;
        searchUi.Refresh();
        PropertyChanged?.Invoke(this, new(nameof(ActiveSearchChipCount)));
    }
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value)) return false;
        field = value;
        Notify(name);
        return true;
    }
}

public sealed class RelayCommand(Action<object?> execute, Func<object?, bool>? canExecute = null) : ICommand
{
    public RelayCommand(Action execute, Func<bool>? canExecute = null)
        : this(_ => execute(), _ => canExecute?.Invoke() ?? true) { }
    public bool CanExecute(object? parameter) => canExecute?.Invoke(parameter) ?? true;
    public void Execute(object? parameter) { if (CanExecute(parameter)) execute(parameter); }
    public event EventHandler? CanExecuteChanged;
    public void Refresh() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
