using System.Windows;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;

namespace SalesManagement_SysDev;

public enum OrderNoticeKind { Information, Success, Warning, Error, Confirmation, Danger }

public sealed partial class F_OrderNotice : Window
{
    private bool discardSelected;

    public F_OrderNotice(string title, string message, OrderNoticeKind kind, string confirmLabel = "閉じる",
        string cancelLabel = "キャンセル", bool showCancel = false)
        : this(title, message, kind, confirmLabel, cancelLabel, showCancel, false)
    {
    }

    private F_OrderNotice(string title, string message, OrderNoticeKind kind, string confirmLabel,
        string cancelLabel, bool showCancel, bool allowDiscard, bool showConfirm = true, bool isDeletePrompt = false)
    {
        InitializeComponent();
        DataContext = new OrderNoticeViewModel(title, message, kind, confirmLabel, cancelLabel, showCancel,
            result => { if (result.HasValue) DialogResult = result; else Close(); },
            allowDiscard ? () => { discardSelected = true; DialogResult = false; } : null, showConfirm, isDeletePrompt);
        MaxWidth = Math.Max(320, SystemParameters.WorkArea.Width * .9);
        MaxHeight = Math.Max(220, SystemParameters.WorkArea.Height * .85);
        Width = Math.Min(allowDiscard ? 628 : 460, MaxWidth);
        if (allowDiscard) Title = title;
    }

    public static void Show(Window? owner, string title, string message, OrderNoticeKind kind = OrderNoticeKind.Information)
    {
        var dialog = new F_OrderNotice(title, message, kind);
        AttachOwner(dialog, owner);
        dialog.ShowDialog();
    }

    public static bool Confirm(Window? owner, string title, string message, string confirmLabel = "確定",
        string cancelLabel = "キャンセル", bool destructive = false)
    {
        var dialog = new F_OrderNotice(title, message, destructive ? OrderNoticeKind.Danger : OrderNoticeKind.Confirmation,
            confirmLabel, cancelLabel, showCancel: true);
        AttachOwner(dialog, owner);
        return dialog.ShowDialog() == true;
    }

    internal static bool ConfirmDraftDeletion(Window owner, string message)
    {
        var dialog = new F_OrderNotice("下書きの削除", message, OrderNoticeKind.Danger, "削除する", showCancel: true);
        dialog.noticeActions.Children.Remove(dialog.cancelAction);
        dialog.noticeActions.Children.Add(dialog.cancelAction);
        var margin = dialog.cancelAction.Margin;
        dialog.cancelAction.Margin = new Thickness(margin.Right, margin.Top, margin.Left, margin.Bottom);
        AttachOwner(dialog, owner);
        return dialog.ShowDialog() == true;
    }

    public static OrderDraftNavigationChoice ConfirmDraftNavigation(Window? owner) => ConfirmOrderNavigation(owner, canSaveDraft: true);

    public static bool ConfirmDeleteAll(Window? owner) =>
        ConfirmDetailDeletion(owner, "すべての商品を削除しますか？",
            "受注明細のすべての商品を削除します。受注情報や備考は削除されません。", "すべて削除");

    public static bool ConfirmDeleteLine(Window? owner, string productName, string productCode, int lineNumber)
    {
        var reference = lineNumber > 0 ? $"No. {lineNumber}　" : "";
        if (!string.IsNullOrWhiteSpace(productCode)) reference += $"商品コード：{productCode}";
        var product = string.IsNullOrWhiteSpace(reference) ? productName : $"{productName}\n{reference.TrimEnd()}";
        return ConfirmDetailDeletion(owner, "この明細を削除しますか？",
            $"{product}\n\nこの行だけを削除します。\n削除直後は「元に戻す」で復元できます。", "削除する");
    }

    private static bool ConfirmDetailDeletion(Window? owner, string title, string message, string confirmLabel)
    {
        var dialog = new F_OrderNotice(title, message, OrderNoticeKind.Danger, confirmLabel, "キャンセル",
            showCancel: true, allowDiscard: false, isDeletePrompt: true);
        AttachOwner(dialog, owner);
        if (owner == null) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dialog.ShowDialog() == true;
    }

    public static bool ConfirmUpdateNavigation(Window? owner) =>
        ConfirmOrderNavigation(owner, canSaveDraft: false) == OrderDraftNavigationChoice.DiscardAndLeave;

    private static OrderDraftNavigationChoice ConfirmOrderNavigation(Window? owner, bool canSaveDraft)
    {
        var dialog = new F_OrderNotice("未保存の変更があります", "受注の入力内容がまだ保存されていません。",
            OrderNoticeKind.Confirmation, "一時保存して移動", "入力を続ける", showCancel: true, allowDiscard: true, showConfirm: canSaveDraft);
        AttachOwner(dialog, owner);
        if (owner == null) dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var previousFocus = owner == null ? null : FocusManager.GetFocusedElement(owner);
        AdornerLayer? layer = null;
        DraftNavigationShade? shade = null;
        if (owner?.Content is UIElement content && AdornerLayer.GetAdornerLayer(content) is { } ownerLayer)
        {
            layer = ownerLayer;
            shade = new DraftNavigationShade(content);
            layer.Add(shade);
        }

        var choice = OrderDraftNavigationChoice.ContinueEditing;
        try
        {
            if (dialog.ShowDialog() == true) choice = OrderDraftNavigationChoice.SaveAndLeave;
            else if (dialog.discardSelected) choice = OrderDraftNavigationChoice.DiscardAndLeave;
            return choice;
        }
        finally
        {
            if (shade != null) layer!.Remove(shade);
            if (choice == OrderDraftNavigationChoice.ContinueEditing
                && previousFocus is UIElement { IsVisible: true, IsEnabled: true } editor
                && Window.GetWindow(editor) == owner)
                Keyboard.Focus(editor);
        }
    }

    private sealed class DraftNavigationShade : Adorner
    {
        private readonly Brush tint = new SolidColorBrush(Color.FromArgb(0x59, 0x08, 0x1C, 0x3D));

        public DraftNavigationShade(UIElement content) : base(content) => IsHitTestVisible = false;

        protected override void OnRender(DrawingContext drawingContext) =>
            drawingContext.DrawRectangle(tint, null, new Rect(AdornedElement.RenderSize));
    }

    private static void AttachOwner(F_OrderNotice dialog, Window? owner)
    {
        if (owner == null) return;
        dialog.Owner = owner;
        var workWidth = owner.ActualWidth > 0 ? owner.ActualWidth : owner.Width;
        var workHeight = owner.ActualHeight > 0 ? owner.ActualHeight : owner.Height;
        if (double.IsFinite(workWidth) && workWidth > 0)
        {
            dialog.MaxWidth = Math.Min(dialog.MaxWidth, Math.Max(320, workWidth * .92));
            dialog.Width = Math.Min(dialog.Width, dialog.MaxWidth);
        }
        if (double.IsFinite(workHeight) && workHeight > 0)
            dialog.MaxHeight = Math.Min(dialog.MaxHeight, Math.Max(220, workHeight * .85));
    }
}

public sealed class OrderNoticeViewModel
{
    public OrderNoticeViewModel(string title, string message, OrderNoticeKind kind, string confirmLabel,
        string cancelLabel, bool showCancel, Action<bool?> complete, Action? discard = null, bool showConfirm = true,
        bool isDeletePrompt = false)
    {
        Title = title;
        Message = message;
        ConfirmLabel = confirmLabel;
        CancelLabel = cancelLabel;
        CancelVisibility = showCancel ? Visibility.Visible : Visibility.Collapsed;
        HasDiscardAction = discard != null;
        HasConfirmAction = showConfirm;
        IsDeletePrompt = isDeletePrompt;
        Glyph = kind switch
        {
            OrderNoticeKind.Success => "✓",
            OrderNoticeKind.Warning or OrderNoticeKind.Danger => "!",
            OrderNoticeKind.Error => "×",
            OrderNoticeKind.Confirmation => "?",
            _ => "i"
        };
        AccentBrush = kind switch
        {
            OrderNoticeKind.Success => AppTheme.Success,
            OrderNoticeKind.Warning => AppTheme.Warning,
            OrderNoticeKind.Error or OrderNoticeKind.Danger => AppTheme.Danger,
            OrderNoticeKind.Confirmation => AppTheme.Accent,
            _ => AppTheme.Secondary
        };
        ConfirmBackground = kind == OrderNoticeKind.Danger ? AppTheme.Danger : AppTheme.Primary;
        ConfirmCommand = new RelayCommand(() => complete(true), () => HasConfirmAction);
        CancelCommand = new RelayCommand(() => { CancelWasClicked = true; complete(false); });
        DiscardCommand = new RelayCommand(() => discard?.Invoke(), () => HasDiscardAction);
        CloseCommand = new RelayCommand(() => complete(null));
    }

    public string Title { get; }
    public string Message { get; }
    public string Glyph { get; }
    public string ConfirmLabel { get; }
    public string CancelLabel { get; }
    public Visibility CancelVisibility { get; }
    public bool HasDiscardAction { get; }
    public bool HasConfirmAction { get; }
    public bool IsDeletePrompt { get; }
    public bool ConfirmIsDefault => !HasDiscardAction && !IsDeletePrompt;
    public Brush AccentBrush { get; }
    public Brush ConfirmBackground { get; }
    public RelayCommand ConfirmCommand { get; }
    public RelayCommand CancelCommand { get; }
    public RelayCommand DiscardCommand { get; }
    public RelayCommand CloseCommand { get; }
    public bool CancelWasClicked { get; private set; }
}
