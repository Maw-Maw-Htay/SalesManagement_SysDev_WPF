using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SalesManagement_SysDev;

public partial class F_HattyuRegister : UserControl
{
    private readonly PurchaseOrderRegisterViewModel viewModel;
    private readonly Action returnToList;
    private readonly Func<int?, Task> completeRegistration;

    public F_HattyuRegister() : this(new PurchaseOrderRegisterViewModel(), () => { }, _ => Task.CompletedTask) { }

    internal F_HattyuRegister(PurchaseOrderRegisterViewModel viewModel, Action returnToList, Func<int?, Task> completeRegistration)
    {
        this.viewModel = viewModel;
        this.returnToList = returnToList;
        this.completeRegistration = completeRegistration;
        InitializeComponent();
        DataContext = viewModel;
    }

    internal void Leave() => viewModel.Leave();

    internal bool TryApproveNavigation()
    {
        if (!viewModel.CanCancel) return false;
        var pendingDate = DateInput.IsLoaded && !DateTextMatchesSelection(DateInput, viewModel.OrderDate)
            || RequestedReceiptDateInput.IsLoaded && viewModel.CanSetRequestedReceiptDate
                && !DateTextMatchesSelection(RequestedReceiptDateInput, viewModel.RequestedReceiptDate);
        return !viewModel.HasUnsavedChanges && !pendingDate
            || F_OrderNotice.Confirm(Window.GetWindow(this), "未保存の発注",
                "登録前の発注情報と発注明細を破棄しますか？", "破棄する", "入力に戻る", destructive: true);
    }

    private static bool DateTextMatchesSelection(DatePicker picker, DateTime? selectedDate)
    {
        var text = picker.Text;
        if (string.IsNullOrWhiteSpace(text)) return selectedDate == null;
        return DateTime.TryParse(text, CultureInfo.GetCultureInfo("ja-JP"), DateTimeStyles.None, out var date)
            && date.Date == selectedDate;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (TryApproveNavigation()) returnToList();
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanRegister) return;
        if (!DateTextMatchesSelection(DateInput, viewModel.OrderDate))
        {
            viewModel.HasDateInputError = true;
            return;
        }
        if (viewModel.CanSetRequestedReceiptDate
            && !DateTextMatchesSelection(RequestedReceiptDateInput, viewModel.RequestedReceiptDate))
        {
            viewModel.HasRequestedReceiptDateInputError = true;
            return;
        }
        var result = await viewModel.RegisterAsync();
        var owner = Window.GetWindow(this);
        if (!result.Succeeded)
        {
            F_OrderNotice.Show(owner, "発注を登録できませんでした", result.Message, OrderNoticeKind.Error);
            return;
        }

        var completion = new F_OrderNotice("発注登録完了", result.Message, OrderNoticeKind.Success,
            "発注詳細を表示", "一覧に戻る", showCancel: true) { Owner = owner };
        var detailId = completion.ShowDialog() == true ? result.OrderId : null;
        await completeRegistration(detailId);
    }

    private void Page_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (TryApproveNavigation()) returnToList();
    }

    private void ClearLines_Click(object sender, RoutedEventArgs e)
    {
        if (viewModel.CanClearLines && F_OrderNotice.Confirm(Window.GetWindow(this), "すべての商品を削除しますか？",
            "発注明細のすべての商品を削除します。発注情報は削除されません。", "すべて削除", destructive: true))
            viewModel.ClearLines();
    }

    private void Date_Invalid(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        SetDateInputError(sender, true);
    }

    private void Date_Changed(object sender, SelectionChangedEventArgs e) => SetDateInputError(sender, false);
    private void Date_Editing(object sender, TextCompositionEventArgs e) => SetDateInputError(sender, false);

    private void SetDateInputError(object picker, bool invalid)
    {
        if (ReferenceEquals(picker, RequestedReceiptDateInput)) viewModel.HasRequestedReceiptDateInputError = invalid;
        else viewModel.HasDateInputError = invalid;
    }

    private void Product_Click(object sender, RoutedEventArgs e)
    {
        if (viewModel.SelectedProduct is not { } product) return;
        F_OrderNotice.Show(Window.GetWindow(this), "商品詳細",
            $"{product.DisplayCode}　{product.Name}\n仕入先　{product.MakerName}\n{viewModel.InventoryReferenceText}");
    }
}
