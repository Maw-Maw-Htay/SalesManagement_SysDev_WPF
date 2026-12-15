using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckShellWindowChrome()
    {
        var shell = new F_Main
        {
            WindowStartupLocation = WindowStartupLocation.Manual,
            Left = 80,
            Top = 70,
            Width = 1000,
            Height = 700
        };
        shell.Show();
        shell.UpdateLayout();
        FlushBindings();

        var caption = (Grid)shell.FindName("captionHeader")!;
        var title = (TextBlock)shell.FindName("mainHeaderTitle")!;
        Check(WindowChrome.GetWindowChrome(shell) is { CaptionHeight: >= 40 and <= 50 }
            && caption.Background is SolidColorBrush { Color: var color } && color == Colors.White,
            "main shell uses a white draggable native title bar");
        Check(title.Text == "ホーム" && Descendants<TextBlock>(caption).Any(text => text.Text == "高谷春男")
            && Descendants<TextBlock>(caption).Any(text => text.Text == "管理者")
            && Descendants<TextBlock>(caption).Any(text => text.Text == "北大阪営業所"),
            "title bar shows the current page and logged-in employee details");

        var showPage = typeof(F_Main).GetMethod("ShowBusinessView", BindingFlags.Instance | BindingFlags.NonPublic)!;
        showPage.Invoke(shell, ["受注履歴", new Grid()]);
        Check(title.Text == "受注履歴", "title bar shows the order history page name");
        showPage.Invoke(shell, ["注文管理", new Grid()]);
        Check(title.Text == "注文管理", "title bar updates to another active view");

        ((Button)shell.FindName("homeButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(title.Text == "ホーム" && shell.Title == "ホーム",
            "returning home updates the title bar and window title");

        ((Button)shell.FindName("minimizeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(shell.WindowState == WindowState.Minimized, "title bar minimize button minimizes the window");

        shell.WindowState = WindowState.Normal;
        ((Button)shell.FindName("maximizeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(shell.WindowState == WindowState.Maximized, "title bar maximize button maximizes the window");
        ((Button)shell.FindName("maximizeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(shell.WindowState == WindowState.Normal, "title bar restore button returns to normal size");

        shell.Left = 130;
        shell.Top = 110;
        FlushBindings();
        Check(Math.Abs(shell.Left - 130) < 1 && Math.Abs(shell.Top - 110) < 1,
            "main window can move to a new desktop position");

        ((Button)shell.FindName("closeWindowButton")!).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        FlushBindings();
        Check(!shell.IsVisible, "title bar close button closes the shell through its existing close guard");
    }
}
