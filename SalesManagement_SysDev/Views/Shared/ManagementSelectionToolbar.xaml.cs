using System.ComponentModel;
using System.Collections;
using System.Collections.Specialized;
using System.Windows;
using System.Windows.Controls;

namespace SalesManagement_SysDev;

/// <summary>Fixed-height, single-row list title, selection, validation and business actions.</summary>
public sealed class ManagementSelectionToolbar : Control
{
    public static readonly DependencyProperty TitleContentProperty = DependencyProperty.Register(nameof(TitleContent), typeof(object), typeof(ManagementSelectionToolbar), new PropertyMetadata(null, ContentChanged));
    public static readonly DependencyProperty SelectionContentProperty = DependencyProperty.Register(nameof(SelectionContent), typeof(object), typeof(ManagementSelectionToolbar), new PropertyMetadata(null, ContentChanged));
    public static readonly DependencyProperty ActionsContentProperty = DependencyProperty.Register(nameof(ActionsContent), typeof(object), typeof(ManagementSelectionToolbar), new PropertyMetadata(null, ContentChanged));
    public static readonly DependencyProperty ValidationTextProperty = DependencyProperty.Register(nameof(ValidationText), typeof(string), typeof(ManagementSelectionToolbar), new PropertyMetadata("", ValidationChanged));
    public static readonly DependencyProperty HasValidationProperty = DependencyProperty.Register(nameof(HasValidation), typeof(bool), typeof(ManagementSelectionToolbar), new PropertyMetadata(false));
    private bool confirming;
    private Action? refreshActions;
    public object? TitleContent { get => GetValue(TitleContentProperty); set => SetValue(TitleContentProperty, value); }
    public object? SelectionContent { get => GetValue(SelectionContentProperty); set => SetValue(SelectionContentProperty, value); }
    public object? ActionsContent { get => GetValue(ActionsContentProperty); set => SetValue(ActionsContentProperty, value); }
    public string ValidationText { get => (string)GetValue(ValidationTextProperty); set => SetValue(ValidationTextProperty, value); }
    public bool HasValidation => (bool)GetValue(HasValidationProperty);
    private static void ValidationChanged(DependencyObject target, DependencyPropertyChangedEventArgs args) =>
        target.SetValue(HasValidationProperty, !string.IsNullOrEmpty(args.NewValue as string));

    protected override IEnumerator LogicalChildren => new[] { TitleContent, SelectionContent, ActionsContent }.Where(value => value != null).GetEnumerator();
    private static void ContentChanged(DependencyObject target, DependencyPropertyChangedEventArgs args)
    {
        var toolbar = (ManagementSelectionToolbar)target;
        if (args.OldValue != null) toolbar.RemoveLogicalChild(args.OldValue);
        if (args.NewValue != null) toolbar.AddLogicalChild(args.NewValue);
        if (args.Property == ActionsContentProperty) toolbar.ArrangeActions();
    }

    public override void OnApplyTemplate()
    {
        base.OnApplyTemplate();
        ArrangeActions();
    }

    private void ArrangeActions()
    {
        if (ActionsContent is Panel panel)
        {
            var ordered = panel.Children.Cast<UIElement>().OrderBy(child => child is Button b
                ? Equals(b.Content, "選択を非表示") ? 0 : Equals(b.Content, "選択を確定") ? 2 : 1 : 1).ToArray();
            panel.Children.Clear();
            foreach (var child in ordered) panel.Children.Add(child);
        }
        var first = true;
        foreach (var button in ActionButtons(ActionsContent))
        {
            button.Height = 36;
            button.Margin = new Thickness(first ? 0 : 8, 0, 0, 0);
            first = false;
        }
    }

    public ManagementSelectionToolbar()
    {
        var resources = new ResourceDictionary { Source = new Uri("/SalesManagement_SysDev;component/Views/Shared/ManagementSelectionToolbar.xaml", UriKind.Relative) };
        Style = (Style)resources[typeof(ManagementSelectionToolbar)];
    }

    internal bool ValidateHide(string noun, int selectedCount, int eligibleCount, bool singleRecord = false)
        => Validate(false, noun, selectedCount, eligibleCount, singleRecord);

    internal bool ValidateConfirm(string noun, int selectedCount, int eligibleCount, bool singleRecord = false)
        => Validate(true, noun, selectedCount, eligibleCount, singleRecord);

    private bool Validate(bool confirm, string noun, int selectedCount, int eligibleCount, bool singleRecord)
    {
        confirming = confirm;
        var action = confirm ? "確定" : "非表示に";
        ValidationText = selectedCount == 0 ? $"{(confirm ? "確定する" : "非表示にする")}{noun}を選択してください。"
            : eligibleCount == 0 ? $"選択した{noun}は{action}できません。状態と操作権限を確認してください。"
            : singleRecord && selectedCount != 1 ? $"{noun}は1件ずつ{action}してください。"
            : !confirm && eligibleCount != selectedCount ? $"非表示にできない{noun}が含まれています。状態と操作権限を確認してください。" : "";
        return ValidationText.Length == 0;
    }

    internal void ObserveSelection(INotifyPropertyChanged selection, Func<bool> eligibleSelection, Func<bool>? canClick = null,
        Func<bool>? eligibleConfirm = null, Func<bool>? canConfirm = null, DataGrid? grid = null, INotifyPropertyChanged? context = null)
    {
        void Refresh(bool updateValidation = true)
        {
            if (updateValidation && ValidationText.Length > 0 && (confirming ? eligibleConfirm?.Invoke() == true : eligibleSelection())) ValidationText = "";
            if (canClick != null)
                foreach (var button in HideButtons(ActionsContent)) button.IsEnabled = canClick();
            if (canConfirm != null)
                foreach (var button in ActionButtons(ActionsContent).Where(button => Equals(button.Content, "選択を確定"))) button.IsEnabled = canConfirm();
            if (updateValidation && HasValidation && (confirming ? canConfirm?.Invoke() == false : canClick?.Invoke() == false)) ValidationText = "";
        }
        refreshActions = () => Refresh(false);
        selection.PropertyChanged += (_, _) => Refresh();
        if (context != null) context.PropertyChanged += (_, _) => ValidationText = "";
        if (grid != null)
        {
            ((INotifyCollectionChanged)grid.Items).CollectionChanged += (_, _) => ValidationText = "";
            grid.SelectionChanged += (_, e) => { if (ReferenceEquals(e.OriginalSource, grid)) ValidationText = ""; };
        }
        Refresh();
    }

    internal void RefreshActions() => refreshActions?.Invoke();

    private static IEnumerable<Button> HideButtons(object? content)
    {
        return ActionButtons(content).Where(button => Equals(button.Content, "選択を非表示"));
    }

    private static IEnumerable<Button> ActionButtons(object? content)
    {
        if (content is Button button) yield return button;
        if (content is Panel panel)
            foreach (var child in panel.Children.OfType<FrameworkElement>())
                foreach (var result in ActionButtons(child)) yield return result;
    }
}
