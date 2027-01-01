using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SalesManagement_SysDev;

/// <summary>Compact dialog chrome composed from the existing order detail resources.</summary>
[TemplatePart(Name = "PART_Header", Type = typeof(Border))]
public sealed class ManagementDialogFrame : ContentControl
{
    public static readonly DependencyProperty TitleProperty = DependencyProperty.Register(nameof(Title), typeof(string), typeof(ManagementDialogFrame), new PropertyMetadata(""));
    public static readonly DependencyProperty SubtitleProperty = DependencyProperty.Register(nameof(Subtitle), typeof(string), typeof(ManagementDialogFrame), new PropertyMetadata(""));
    public static readonly DependencyProperty BadgeProperty = DependencyProperty.Register(nameof(Badge), typeof(object), typeof(ManagementDialogFrame));
    public static readonly DependencyProperty FooterProperty = DependencyProperty.Register(nameof(Footer), typeof(object), typeof(ManagementDialogFrame));
    public static readonly DependencyProperty CloseCommandProperty = DependencyProperty.Register(nameof(CloseCommand), typeof(ICommand), typeof(ManagementDialogFrame));
    private Border? header;
    public string Title { get => (string)GetValue(TitleProperty); set => SetValue(TitleProperty, value); }
    public string Subtitle { get => (string)GetValue(SubtitleProperty); set => SetValue(SubtitleProperty, value); }
    public object? Badge { get => GetValue(BadgeProperty); set => SetValue(BadgeProperty, value); }
    public object? Footer { get => GetValue(FooterProperty); set => SetValue(FooterProperty, value); }
    public ICommand? CloseCommand { get => (ICommand?)GetValue(CloseCommandProperty); set => SetValue(CloseCommandProperty, value); }

    public override void OnApplyTemplate()
    {
        if (header != null) header.MouseLeftButtonDown -= DragHeader;
        base.OnApplyTemplate();
        header = GetTemplateChild("PART_Header") as Border;
        if (header != null) header.MouseLeftButtonDown += DragHeader;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key != Key.Escape) return;
        e.Handled = true;
        if (CloseCommand?.CanExecute(null) == true) CloseCommand.Execute(null);
    }

    private void DragHeader(object sender, MouseButtonEventArgs e)
    {
        for (DependencyObject? node = e.OriginalSource as DependencyObject; node != null && node != header;
            node = node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
            if (node is ButtonBase) return;
        if (e.LeftButton == MouseButtonState.Pressed && CloseCommand?.CanExecute(null) == true)
            Window.GetWindow(this)?.DragMove();
    }

    internal static void Configure(Window window, Window? owner, double width, double height)
    {
        window.Owner = owner;
        window.WindowStartupLocation = owner == null ? WindowStartupLocation.CenterScreen : WindowStartupLocation.CenterOwner;
        window.MaxWidth = SystemParameters.WorkArea.Width * .96;
        window.MaxHeight = SystemParameters.WorkArea.Height * .94;
        window.Width = Math.Min(width, window.MaxWidth);
        window.Height = Math.Min(height, window.MaxHeight);
        window.MinWidth = Math.Min(440, window.Width);
        window.MinHeight = Math.Min(300, window.Height);
    }
}
