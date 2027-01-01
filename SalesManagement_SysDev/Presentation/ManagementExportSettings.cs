namespace SalesManagement_SysDev;

// Historical enum names are retained for existing order callers. Labels, report meaning and data stay module-owned.
internal enum OrderExportFormat { Excel, Pdf, Csv }
internal enum OrderExportScope { Selected, SearchResults, AllOrders }
internal enum OrderExportContent { List, Details, Combined }

internal sealed class OrderExportException(string message) : Exception(message);

internal abstract class ManagementExportSettings : ViewModelBase
{
    public virtual string DialogTitle => "保存（エクスポート）";
    public virtual string ScopeTitle => "保存対象";
    public virtual string ActionLabel => "保存";
    public abstract string FirstContentLabel { get; }
    public abstract string SecondContentLabel { get; }
    public abstract bool ShowFormatHint { get; }
    public virtual bool CanChooseOptions => true;
    public virtual bool CanExcel => true;
    public virtual bool CanCsv => true;
    public virtual bool ShowFormats => true;
    public abstract string AllScopeLabel { get; }
    public abstract bool CanSelectAllRecords { get; }
    public abstract OrderExportScope Scope { get; set; }
    public abstract OrderExportFormat Format { get; set; }
    public abstract OrderExportContent Content { get; set; }
    public abstract bool IsChoosingFile { get; set; }
    public abstract string? Error { get; set; }
    public abstract bool HasError { get; }
    public abstract bool CanSelectSelected { get; }
    public abstract bool CanCombine { get; }
    public abstract bool CanSave { get; }
    public abstract string SelectedLabel { get; }
    public abstract string SearchResultsLabel { get; }
    public abstract string CombinedLabel { get; }
    public abstract string? TabHint { get; }
    public abstract string Preview { get; }
    public abstract string FormatHint { get; }
}
