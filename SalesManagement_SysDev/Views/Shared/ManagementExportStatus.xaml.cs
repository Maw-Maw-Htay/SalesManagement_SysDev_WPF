using System.Windows;
using System.Windows.Controls;
namespace SalesManagement_SysDev;
public partial class ManagementExportStatus : UserControl
{
    public ManagementExportStatus() => InitializeComponent();
    internal event Action? CancelRequested, DismissRequested, OpenFolderRequested, OpenFileRequested;
    private void CancelOrderExport(object sender, RoutedEventArgs e) => CancelRequested?.Invoke();
    private void DismissOrderExportNotice(object sender, RoutedEventArgs e) => DismissRequested?.Invoke();
    private void OpenExportFolder(object sender, RoutedEventArgs e) => OpenFolderRequested?.Invoke();
    private void OpenExportFile(object sender, RoutedEventArgs e) => OpenFileRequested?.Invoke();
}
