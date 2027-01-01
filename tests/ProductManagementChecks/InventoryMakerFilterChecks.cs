using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckInventoryMakerFilter(Window host)
    {
        var normalize = typeof(InventoryService).GetMethod("NormalizeMakerNames", BindingFlags.Static | BindingFlags.NonPublic)!;
        var names = (IReadOnlyList<string>)normalize.Invoke(null, [new string?[] { "メーカーB", null, "", "  ", "メーカーA", "メーカーA", " メーカーB " }])!;
        Check(names.SequenceEqual(new[] { "メーカーA", "メーカーB" }), "manufacturer names exclude null, blank and duplicate values and sort ascending");
        var calls = new List<InventoryFilters>();
        var makerReads = 0;
        IReadOnlyList<string> currentNames = names;
        Task<InventoryPage> Load(InventoryFilters filter, int page, int size, bool summary, CancellationToken token)
        {
            calls.Add(filter);
            return Task.FromResult(new InventoryPage([], 0, 1, new InventorySummary(0, 0, 0, 0, 0)));
        }
        var vm = (InventoryManagementViewModel)Create(typeof(InventoryManagementViewModel),
            (Func<InventoryFilters, int, int, bool, CancellationToken, Task<InventoryPage>>)Load,
            (Func<CancellationToken, Task<IReadOnlyList<string>>>)(_ => { makerReads++; return Task.FromResult(currentNames); }));
        var view = (InventoryManagementView)Create(typeof(InventoryManagementView), vm);
        host.Width = 1280; host.Height = 720; host.Content = view;
        WaitFor(() => calls.Count > 0, "inventory loads manufacturer options before displaying the initial filters");
        vm.IsFiltersExpanded = true; host.UpdateLayout();
        var combo = (ComboBox)view.FindName("MakerSelector");
        Check(!combo.IsEditable && combo.Style == view.FindResource("FilterCombo") && combo.Height == 34 && combo.FontSize == 13,
            "manufacturer selector reuses the shared dropdown style and existing input dimensions");
        Check(vm.MakerOptions.Select(x => x.Name).SequenceEqual(new[] { "すべてのメーカー", "メーカーA", "メーカーB" })
            && ((ManagementSearchOption)combo.SelectedItem).Id == 0 && vm.MakerFilter == "",
            "manufacturer dropdown defaults to all manufacturers and displays the dynamic options");
        Check(((ResponsiveFilterGrid)view.FindName("AdvancedFilters")).MaximumColumns == 3,
            "manufacturer dropdown keeps the three-column advanced filter layout");
        vm.QuickSearch = "ノート"; vm.CodeFilter = "P-001"; vm.NameFilter = "商品";
        vm.ClassificationFilter = "電子機器"; vm.MinQuantity = "2"; vm.MaxQuantity = "9";
        vm.SelectConditionAsync(InventoryCondition.Low).GetAwaiter().GetResult();
        var before = calls.Count;
        combo.SelectedIndex = 1;
        Check(calls.Count == before + 1 && calls[^1].Maker == "メーカーA",
            "manufacturer selection starts filtering immediately without the text-search debounce");
        var selected = calls[^1];
        Check(selected.QuickSearch == "ノート" && selected.Code == "P-001" && selected.Name == "商品"
            && selected.Category == "電子機器" && selected.Minimum == 2 && selected.Maximum == 9 && selected.Condition == InventoryCondition.Low,
            "manufacturer selection preserves text, code, category, quantity and stock-status conditions");
        Check(makerReads == 1 && combo.Items.Count == 3, "search and status changes retain the full manufacturer choices");
        vm.LoadAsync().GetAwaiter().GetResult(); host.UpdateLayout();
        Check(vm.MakerFilter == "メーカーA" && ((ManagementSearchOption)combo.SelectedItem).Name == "メーカーA",
            "reloading dynamic manufacturer choices preserves a valid selection");
        var clear = Descendants(view).OfType<Button>().Single(button => Equals(button.Content, "条件クリア"));
        clear.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); host.UpdateLayout();
        Check(((ManagementSearchOption)combo.SelectedItem).Id == 0 && vm.MakerFilter == "" && !vm.HasConditions
            && calls[^1].Maker == "" && calls[^1].Condition == InventoryCondition.Low,
            "clear conditions restores all manufacturers while retaining the existing status-tab behavior");
        combo.SelectedIndex = 2;
        currentNames = ["メーカーA"];
        vm.LoadAsync().GetAwaiter().GetResult(); host.UpdateLayout();
        Check(vm.MakerFilter == "" && ((ManagementSearchOption)combo.SelectedItem).Id == 0,
            "a manufacturer removed from the catalog resets to all on reload");
        vm.StopRequests();
    }
}
