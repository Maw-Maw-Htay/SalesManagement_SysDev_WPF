namespace SalesManagement_SysDev;

public abstract class ManagementExportFeedback : ViewModelBase
{
    private bool isExporting, showExportProgress;
    private string? exportedPath, exportError;
    protected virtual void ExportStateChanged() { }
    public bool IsExporting { get => isExporting; internal set { if (Set(ref isExporting, value)) ExportStateChanged(); } }
    public bool ShowExportProgress { get => showExportProgress; internal set => Set(ref showExportProgress, value); }
    public bool ShowExportNotice => ExportSucceeded || exportError != null;
    public bool ExportSucceeded => ExportedPath != null;
    public string ExportHeading => ExportSucceeded ? "ファイルを保存しました" : "ファイルを保存できませんでした";
    public string? ExportDetail => ExportSucceeded ? System.IO.Path.GetFileName(ExportedPath) : exportError;
    internal string? ExportedPath => exportedPath;

    internal void SetExportNotice(string? path = null, string? error = null)
    {
        exportedPath = path;
        exportError = error;
        Notify(nameof(ShowExportNotice)); Notify(nameof(ExportSucceeded)); Notify(nameof(ExportHeading)); Notify(nameof(ExportDetail));
    }

}
