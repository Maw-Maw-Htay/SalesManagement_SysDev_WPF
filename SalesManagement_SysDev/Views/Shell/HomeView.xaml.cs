using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

public partial class HomeView : UserControl
{
    public static readonly DependencyProperty KpiColumnsProperty = DependencyProperty.Register(nameof(KpiColumns),
        typeof(int), typeof(HomeView), new PropertyMetadata(4));
    public static readonly DependencyProperty ShortcutColumnsProperty = DependencyProperty.Register(nameof(ShortcutColumns),
        typeof(int), typeof(HomeView), new PropertyMetadata(3));
    public int KpiColumns { get => (int)GetValue(KpiColumnsProperty); private set => SetValue(KpiColumnsProperty, value); }
    public int ShortcutColumns { get => (int)GetValue(ShortcutColumnsProperty); private set => SetValue(ShortcutColumnsProperty, value); }
    public static readonly DependencyProperty IsWideProperty = DependencyProperty.Register(nameof(IsWide), typeof(bool), typeof(HomeView), new PropertyMetadata(false));
    public bool IsWide { get => (bool)GetValue(IsWideProperty); private set => SetValue(IsWideProperty, value); }
    public HomeView() => InitializeComponent();
    private void Home_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        var compact = ActualWidth < 760;
        IsWide = ActualWidth >= 1050;
        KpiColumns = compact ? 2 : 4;
        ShortcutColumns = compact ? 1 : 3;
        Dashboard.MinHeight = Math.Max(0, ActualHeight - 48);
        Dashboard.RowDefinitions[2].Height = new GridLength(compact ? 224 : 120);
        Dashboard.RowDefinitions[4].MinHeight = compact ? 440 : 200;
        Dashboard.RowDefinitions[7].Height = new GridLength(compact
            ? Math.Max(1, (DataContext as HomeViewModel)?.Groups.Count ?? 3) * 128 : 112);
        MiddleGrid.ColumnDefinitions[1].Width = new GridLength(compact ? 0 : 16);
        MiddleGrid.ColumnDefinitions[2].Width = compact ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        MiddleGrid.RowDefinitions[1].Height = new GridLength(compact ? 16 : 0);
        MiddleGrid.RowDefinitions[2].Height = compact ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        Grid.SetRow(SalesPanel, compact ? 2 : 0);
        Grid.SetColumn(SalesPanel, compact ? 0 : 2);
    }
    private async void Home_Loaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is HomeViewModel model) await model.RefreshAsync();
    }
    private void Home_Unloaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is HomeViewModel model) model.StopLoading();
    }
}
