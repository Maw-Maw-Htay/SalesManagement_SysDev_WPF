using System.Windows;
using System.ComponentModel;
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
    private readonly Action returnAfterRegistration;
    private bool isDisposed;
    private bool isDeleteConfirmationOpen;
    private bool restoreDraftDate;

    public F_HattyuRegister() : this(new PurchaseOrderRegisterViewModel(), () => { }) { }

    internal F_HattyuRegister(PurchaseOrderRegisterViewModel viewModel, Action returnToList)
        : this(viewModel, returnToList, returnToList) { }

    internal F_HattyuRegister(PurchaseOrderRegisterViewModel viewModel, Action returnToList, Action returnAfterRegistration)
    {
        InitializeComponent();
        this.viewModel = viewModel;
        this.returnToList = returnToList;
        this.returnAfterRegistration = returnAfterRegistration;
        restoreDraftDate = viewModel.Draft != null;
        DataContext = viewModel;
        viewModel.PropertyChanged += RegistrationStateChanged;
        Loaded += (_, _) => RestoreDraftDateWhenReady();
    }

    public UIElement DetachView() => this;
    public void Dispose()
    {
        if (isDisposed) return;
        isDisposed = true;
        viewModel.PropertyChanged -= RegistrationStateChanged;
    }

    private void AddProduct_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanCancel) return;

        var supplierError = viewModel.SupplierSelectionError;
        var productError = supplierError.Length == 0 ? viewModel.ProductSelectionError : "";
        var quantityError = supplierError.Length == 0 && productError.Length == 0 ? viewModel.AddQuantityError : "";
        SetInputError(SupplierInput, Selector.SelectedItemProperty, SupplierAddError, supplierError);
        SetInputError(ProductInput, Selector.SelectedItemProperty, ProductAddError, productError);
        SetInputError(AddQuantityInput, QuantityUpDown.TextProperty, QuantityAddError, quantityError);

        if (supplierError.Length > 0)
            SupplierInput.Focus();
        else if (productError.Length > 0)
            FocusInput(ProductInput, "PART_EditableTextBox");
        else if (quantityError.Length > 0)
            FocusInput(AddQuantityInput, "PART_Input");
        else if (viewModel.CanAddLine)
        {
            viewModel.AddSelectedLine();
            ProductInput.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
        }
    }

    private void RegistrationStateChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(PurchaseOrderRegisterViewModel.IsLoading)) RestoreDraftDateWhenReady();
        if (e.PropertyName != nameof(PurchaseOrderRegisterViewModel.AddLineGuidance)) return;

        if (SupplierAddError.Text.Length > 0)
            SetInputError(SupplierInput, Selector.SelectedItemProperty, SupplierAddError, viewModel.SupplierSelectionError);
        if (ProductAddError.Text.Length > 0)
            SetInputError(ProductInput, Selector.SelectedItemProperty, ProductAddError, viewModel.ProductSelectionError);
        if (QuantityAddError.Text.Length > 0)
            SetInputError(AddQuantityInput, QuantityUpDown.TextProperty, QuantityAddError, viewModel.AddQuantityError);
    }

    private void RestoreDraftDateWhenReady()
    {
        if (!restoreDraftDate || !IsLoaded || viewModel.IsLoading || viewModel.Draft is not { } draft) return;
        restoreDraftDate = false;
        Dispatcher.InvokeAsync(() =>
        {
            if (!isDisposed) RestoreDateText(OrderDateInput, draft.Form.DateText);
        }, DispatcherPriority.Loaded);
    }

    private static void SetInputError(Control input, DependencyProperty property, TextBlock message, string error)
    {
        message.Text = error;
        if (input.GetBindingExpression(property) is not { } binding) return;
        if (error.Length == 0)
            Validation.ClearInvalid(binding);
        else
            Validation.MarkInvalid(binding, new ValidationError(new ExceptionValidationRule(), binding, error, null));
    }

    private static void FocusInput(Control input, string partName)
    {
        input.ApplyTemplate();
        if (input.Template.FindName(partName, input) is TextBox editor)
            editor.Focus();
        else
            input.Focus();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanCancel) return;
        if (!TryApproveNavigation()) return;
        returnToList();
    }

    private async void SaveDraft_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanSaveDraft) return;
        var owner = Window.GetWindow(this);
        try
        {
            await viewModel.SaveDraftAsync(GetDateEntryText());
            F_OrderNotice.Show(owner, "下書き保存完了", "発注の下書きをこの端末に保存しました。発注管理の「下書き」から再開できます。",
                OrderNoticeKind.Success);
        }
        catch (PurchaseDraftException ex)
        {
            F_OrderNotice.Show(owner, "下書きを保存できませんでした", ex.Message, OrderNoticeKind.Warning);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            F_OrderNotice.Show(owner, "下書きを保存できませんでした", "入力は保持されています。保存先を確認してからもう一度お試しください。",
                OrderNoticeKind.Error);
        }
    }

    private async void Register_Click(object sender, RoutedEventArgs e)
    {
        if (!viewModel.CanStartRegistration) return;
        if (!DateTextMatchesSelection(OrderDateInput, viewModel.OrderDate))
        {
            viewModel.HasDateInputError = true;
            return;
        }
        var owner = Window.GetWindow(this);
        if (viewModel.GetRegistrationError() is { } validation)
        {
            F_OrderNotice.Show(owner, "発注を登録できませんでした", validation, OrderNoticeKind.Warning);
            return;
        }

        var dateText = GetDateEntryText();
        var summary = new PurchaseRegistrationSummary(viewModel.SelectedMaker!.Name, viewModel.OrderDate!.Value,
            viewModel.EmployeeName, viewModel.OfficeName, viewModel.TotalLineCount, viewModel.TotalQuantity);
        viewModel.IsRegistrationFlowActive = true;
        try
        {
            if (new PurchaseRegistrationDialog(owner, summary).ShowDialog() != true) return;

            var result = await viewModel.RegisterAsync(dateText);
            if (!result.Succeeded || result.OrderId is not { } orderId)
            {
                F_OrderNotice.Show(owner, "発注を登録できませんでした", result.Message, OrderNoticeKind.Error);
                return;
            }

            if (viewModel.Draft?.RegistrationPending == true)
                F_OrderNotice.Show(owner, "下書きの削除を完了できませんでした",
                    $"発注 {PurchaseOrderService.FormatCode(orderId)} は登録済みです。二重登録を防ぐため、この下書きは再送信できません。", OrderNoticeKind.Warning);
            var continueRegistration = new PurchaseRegistrationDialog(owner, summary, orderId).ShowDialog() == true;
            viewModel.ResetAfterRegistration();
            ProductInput.SetCurrentValue(ComboBox.IsDropDownOpenProperty, false);
            if (!continueRegistration) returnAfterRegistration();
        }
        finally
        {
            viewModel.IsRegistrationFlowActive = false;
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (viewModel.CanCancel) Cancel_Click(sender, new RoutedEventArgs());
    }

    public bool TryApproveNavigation()
    {
        if (!viewModel.CanCancel) return false;
        var orderDateText = OrderDateInput.IsLoaded ? GetDateEntryText() : null;
        var pendingOrderDate = OrderDateInput.IsLoaded
            && !DateTextMatchesSelection(OrderDateInput, viewModel.OrderDate);
        var dateChanged = viewModel.Draft is { } draft
            ? !draft.RegistrationPending && orderDateText != null && orderDateText != draft.Form.DateText
            : pendingOrderDate;
        if (!viewModel.HasUnsavedChanges && !dateChanged) return true;

        var canLeave = F_OrderNotice.Confirm(Window.GetWindow(this), "未保存の発注",
            "登録前の発注の入力内容を破棄して画面を離れますか？", "破棄して離れる", "入力に戻る", destructive: true);
        if (!canLeave && orderDateText != null)
            Dispatcher.InvokeAsync(() => RestoreDateText(OrderDateInput, orderDateText), DispatcherPriority.Input);
        return canLeave;
    }

    private string GetDateEntryText() => GetDateEntryText(OrderDateInput);

    private static string GetDateEntryText(DatePicker picker)
    {
        picker.ApplyTemplate();
        return picker.Template.FindName("PART_TextBox", picker) is DatePickerTextBox input
            ? input.Text : picker.Text;
    }

    private static bool DateTextMatchesSelection(DatePicker picker, DateTime? selectedDate)
    {
        var text = GetDateEntryText(picker);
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
        viewModel.HasDateInputError = invalid;
    }

    private void RemoveLine_Click(object sender, RoutedEventArgs e)
    {
        if (isDeleteConfirmationOpen || sender is not Button { DataContext: PurchaseOrderDraftLine line }
            || !viewModel.Lines.Contains(line) || !viewModel.RemoveLineCommand.CanExecute(line)) return;

        isDeleteConfirmationOpen = true;
        try
        {
            var message = $"この商品を発注明細から削除しますか？\n\n商品名：{line.Name}\n商品コード：{line.Code}\n数量：{line.QuantityText}個"
                + "\n\n削除後も「元に戻す」で復元できます。";
            if (F_OrderNotice.ConfirmPurchaseDeletion(Window.GetWindow(this), "明細の削除確認", message, "削除する")
                && viewModel.Lines.Contains(line) && viewModel.RemoveLineCommand.CanExecute(line))
                viewModel.RemoveLineCommand.Execute(line);
        }
        finally { isDeleteConfirmationOpen = false; }
    }

    private void RemoveAllLines_Click(object sender, RoutedEventArgs e)
    {
        if (isDeleteConfirmationOpen || !viewModel.CanRemoveAllLines) return;

        isDeleteConfirmationOpen = true;
        try
        {
            var message = $"発注明細をすべて削除しますか？\n\n削除対象：{viewModel.TotalLineCount}品目 / 合計数量 {viewModel.TotalQuantity:N0}個"
                + "\n\n削除後も「元に戻す」で復元できます。";
            if (F_OrderNotice.ConfirmPurchaseDeletion(Window.GetWindow(this), "すべて削除の確認", message, "すべて削除する")
                && viewModel.RemoveAllLinesCommand.CanExecute(null))
                viewModel.RemoveAllLinesCommand.Execute(null);
        }
        finally { isDeleteConfirmationOpen = false; }
    }

    private void Product_Click(object sender, RoutedEventArgs e)
    {
        if (viewModel.SelectedProduct is not { } product) return;
        F_OrderNotice.Show(Window.GetWindow(this), "商品詳細",
            $"{product.DisplayCode}　{product.Name}\n仕入先　{product.MakerName}\n{viewModel.InventoryReferenceText}");
    }
}
