using System.Windows;
using System.Globalization;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace SalesManagement_SysDev;

public partial class F_HattyuRegister : UserControl, IDisposable
{
    private readonly PurchaseOrderRegisterViewModel viewModel;
    private readonly Action returnToList;
    private readonly Func<int, bool, Task> registered;
    private bool isDisposed;

    public F_HattyuRegister() : this(new PurchaseOrderRegisterViewModel(), () => { }, (_, _) => Task.CompletedTask) { }

    internal F_HattyuRegister(PurchaseOrderRegisterViewModel viewModel, Action returnToList, Func<int, bool, Task> registered)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.returnToList = returnToList;
        this.registered = registered;
        DataContext = viewModel;
    }

    public UIElement DetachView() => this;
    public void Dispose() { if (isDisposed) return; isDisposed = true; }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanCancel) return;
        if (!TryApproveNavigation()) return;
        returnToList();
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanRegister) return;
        if (!DateTextMatchesSelection(OrderDateInput, viewModel.OrderDate))
        {
            viewModel.HasDateInputError = true;
            return;
        }
        if (viewModel.SupportsRequestedReceiptDate
            && !DateTextMatchesSelection(RequestedReceiptDateInput, viewModel.RequestedReceiptDate))
        {
            viewModel.HasRequestedReceiptDateInputError = true;
            return;
        }
        var result = await viewModel.RegisterAsync();
        if (!result.Succeeded)
        {
        F_OrderNotice.Show(Window.GetWindow(this), "発注を登録できませんでした", result.Message, OrderNoticeKind.Error);
            return;
        }

        var completion = new F_OrderNotice("発注登録完了", result.Message, OrderNoticeKind.Success,
            "発注詳細を表示", "一覧に戻る", showCancel: true) { Owner = Window.GetWindow(this) };
        var openDetail = completion.ShowDialog() == true;
        await registered(result.OrderId!.Value, openDetail);
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (viewModel.CanCancel) Cancel_Click(sender, new RoutedEventArgs());
    }

    public bool TryApproveNavigation()
    {
        if (viewModel.IsSaving) return false;
        var orderDateText = OrderDateInput.IsLoaded ? OrderDateInput.Text : null;
        var pendingOrderDate = OrderDateInput.IsLoaded
            && !DateTextMatchesSelection(OrderDateInput, viewModel.OrderDate);
        var requestedDateText = RequestedReceiptDateInput.IsLoaded ? RequestedReceiptDateInput.Text : null;
        var pendingRequestedDate = RequestedReceiptDateInput.IsLoaded && viewModel.SupportsRequestedReceiptDate
            && !DateTextMatchesSelection(RequestedReceiptDateInput, viewModel.RequestedReceiptDate);
        if (!viewModel.HasUnsavedChanges && !pendingOrderDate && !pendingRequestedDate) return true;

        var canLeave = F_OrderNotice.Confirm(Window.GetWindow(this), "未保存の発注",
            "登録前の発注の入力内容を破棄して画面を離れますか？", "破棄して離れる", "入力に戻る", destructive: true);
        if (!canLeave)
            Dispatcher.InvokeAsync(() =>
            {
                if (orderDateText != null) RestoreDateText(OrderDateInput, orderDateText);
                if (requestedDateText != null) RestoreDateText(RequestedReceiptDateInput, requestedDateText);
            }, DispatcherPriority.Input);
        return canLeave;
    }

    private static bool DateTextMatchesSelection(DatePicker picker, DateTime? selectedDate)
    {
        var text = picker.Text;
        if (string.IsNullOrWhiteSpace(text)) return selectedDate == null;
        return DateTime.TryParse(text, CultureInfo.GetCultureInfo("ja-JP"), DateTimeStyles.None, out var date)
            && date.Date == selectedDate;
    }

    private static void RestoreDateText(DatePicker picker, string text)
    {
        picker.ApplyTemplate();
        if (picker.Template.FindName("PART_TextBox", picker) is DatePickerTextBox input)
            input.SetCurrentValue(TextBox.TextProperty, text);
    }

    private void QuantityUp_Click(object sender, RoutedEventArgs e) => StepQuantity(1);
    private void QuantityDown_Click(object sender, RoutedEventArgs e) => StepQuantity(-1);
    private void StepQuantity(int change)
    {
        if (!int.TryParse(viewModel.QuantityText, out var value)) value = 1;
        viewModel.QuantityText = Math.Clamp((long)value + change, 1, int.MaxValue).ToString();
    }

    private void Quantity_PreviewTextInput(object sender, TextCompositionEventArgs e) =>
        e.Handled = e.Text.Any(c => !char.IsAsciiDigit(c));

    private void Date_Invalid(object sender, System.Windows.Controls.DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        SetDateInputError(sender, true);
    }
    private void Date_Changed(object sender, System.Windows.Controls.SelectionChangedEventArgs e) => SetDateInputError(sender, false);
    private void Date_Editing(object sender, TextCompositionEventArgs e) => SetDateInputError(sender, false);

    private void SetDateInputError(object sender, bool invalid)
    {
        if (ReferenceEquals(sender, RequestedReceiptDateInput)) viewModel.HasRequestedReceiptDateInputError = invalid;
        else viewModel.HasDateInputError = invalid;
    }

    private void Product_Click(object sender, RoutedEventArgs e)
    {
        if (viewModel.SelectedProduct is not { } product) return;
        F_OrderNotice.Show(Window.GetWindow(this), "商品詳細",
            $"{product.DisplayCode}　{product.Name}\n仕入先　{product.MakerName}\n{viewModel.InventoryReferenceText}");
    }
}
