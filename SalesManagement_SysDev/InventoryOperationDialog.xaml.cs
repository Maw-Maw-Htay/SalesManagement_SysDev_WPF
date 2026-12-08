using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SalesManagement_SysDev;

public partial class InventoryOperationDialog : Window
{
    private readonly InventoryDialogModel model;
    private readonly HashSet<DatePicker> invalidDates = [];
    private bool saved;
    internal string ResultMessage { get; private set; } = "";

    internal static void ShowHistory(Window owner) => new InventoryOperationDialog(new InventoryHistoryDialogModel(), owner).ShowDialog();

    internal InventoryOperationDialog(InventoryDialogModel model, Window? owner)
    {
        this.model = model;
        InitializeComponent();
        DataContext = model;
        Owner = owner;
        if (owner == null) WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (model is InventoryHistoryDialogModel history)
        {
            SaveAction.Visibility = Visibility.Collapsed;
            CloseButton.Content = "閉じる";
            Loaded += async (_, _) => await history.LoadAsync();
        }
        Closing += ConfirmClosing;
    }

    private async void Save_Click(object sender, RoutedEventArgs e)
    {
        if (!model.CanSave) return;
        var password = ApprovalPassword.Password;
        model.IsBusy = true;
        model.Feedback = "";
        try
        {
            var result = await model.SaveAsync(password);
            if (result.Succeeded)
            {
                saved = true;
                ResultMessage = result.Message;
            }
            else model.Feedback = result.Message;
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            model.Feedback = "変更を保存できませんでした。";
        }
        finally
        {
            ApprovalPassword.Clear();
            model.IsBusy = false;
        }
        if (saved) DialogResult = true;
    }

    private void ApprovalPassword_Changed(object sender, RoutedEventArgs e)
    {
        if (model is InventoryAdjustmentDialogModel adjustment)
            adjustment.HasPassword = ApprovalPassword.SecurePassword.Length > 0;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void ConfirmClosing(object? sender, CancelEventArgs e)
    {
        if (saved || model.IsReadOnly) return;
        e.Cancel = model.IsBusy || model.HasEdits && !F_OrderNotice.Confirm(this, "未保存の変更があります",
            "入力した内容を破棄して閉じますか？", "破棄する", "入力に戻る", destructive: true);
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.Handled || e.Key != Key.Escape) return;
        e.Handled = true;
        Close();
    }

    private async void SearchHistory_Click(object sender, RoutedEventArgs e) => await LoadHistoryAsync(0);
    private async void PreviousHistory_Click(object sender, RoutedEventArgs e) => await LoadHistoryAsync(-1);
    private async void NextHistory_Click(object sender, RoutedEventArgs e) => await LoadHistoryAsync(1);
    private Task LoadHistoryAsync(int direction) => model is InventoryHistoryDialogModel history
        ? history.LoadAsync(direction) : Task.CompletedTask;

    private void Date_Invalid(object sender, DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        SetDateError(sender, true);
    }

    private void Date_Changed(object sender, SelectionChangedEventArgs e) => SetDateError(sender, false);
    private void Date_Editing(object sender, TextCompositionEventArgs e) => SetDateError(sender, false);

    private void SetDateError(object sender, bool invalid)
    {
        if (sender is not DatePicker picker) return;
        if (invalid) invalidDates.Add(picker);
        else invalidDates.Remove(picker);
        if (model is InventoryReorderDialogModel policy) policy.DateError = invalidDates.Count != 0;
        if (model is InventoryHistoryDialogModel history) history.DateError = invalidDates.Count != 0;
    }
}
