using System.Globalization;
using System.IO;
using System.Text.Json;

namespace SalesManagement_SysDev;

internal sealed record PurchaseDraftLine(int ProductId, int MakerId, string Code, string Name, string QuantityText)
{
    public PurchaseProductOption ToUnavailableProduct(string makerName) =>
        new(ProductId, MakerId, Code, Name, makerName, 0, 0, 0);
}

internal sealed record PurchaseDraftForm(PurchaseMakerOption? Maker, DateTime? OrderDate, string DateText,
    int? SelectedProductId, string ProductSearch, string QuantityText, IReadOnlyList<PurchaseDraftLine> Lines)
{
    public bool Matches(PurchaseDraftForm other) => (this with { Lines = other.Lines }) == other
        && Lines.SequenceEqual(other.Lines);
}

internal sealed record PurchaseDraftSnapshot(Guid Id, Guid Version, DateTimeOffset UpdatedAt,
    PurchaseDraftForm Form, bool RegistrationPending = false)
{
    public string Supplier => Form.Maker?.Name ?? "未選択";
    public string DateDisplay => string.IsNullOrWhiteSpace(Form.DateText) ? "未入力" : Form.DateText;
    public int ItemCount => Form.Lines.Count;
    public string Status => RegistrationPending ? "登録結果を確認してください" : "下書き";
}

internal sealed class PurchaseDraftException(string message) : Exception(message);

internal sealed class PurchaseDraftStore
{
    internal const string PendingMessage = "登録結果が不明な下書きです。二重登録を防ぐため、再送信はできません。発注一覧で登録結果を確認してください。";
    private readonly string path;
    private readonly int employeeId;
    private readonly int officeId;

    private PurchaseDraftStore(string path, int employeeId, int officeId)
    {
        this.path = path;
        this.employeeId = employeeId;
        this.officeId = officeId;
    }

    public static PurchaseDraftStore ForCurrentEmployee()
    {
        if (!PurchaseOrderService.CanRegister || AppSession.Employee is not { EmId: > 0 } employee)
            throw new PurchaseDraftException("下書きを利用する権限がありません。");
        var localData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrWhiteSpace(localData))
            throw new PurchaseDraftException("端末内の下書き保存先を利用できません。");
        var directory = Path.Combine(localData,
            "SalesManagement_SysDev", "PurchaseDrafts", SalesManagementContext.CatalogName,
            employee.EmId.ToString(CultureInfo.InvariantCulture));
        return new PurchaseDraftStore(Path.Combine(directory, $"{employee.SoId}.json"), employee.EmId, employee.SoId);
    }

    public IReadOnlyList<PurchaseDraftSnapshot> List() =>
        WithFile(drafts => drafts.OrderByDescending(x => x.UpdatedAt).ToArray());

    public PurchaseDraftSnapshot Open(Guid id) => WithFile(drafts =>
        drafts.SingleOrDefault(x => x.Id == id) ?? throw new PurchaseDraftException("下書きが見つかりません。一覧を再読込してください。"));

    public PurchaseDraftSnapshot Save(PurchaseDraftSnapshot? previous, PurchaseDraftForm form) =>
        WithFile(drafts =>
        {
            if (previous != null) drafts.Remove(RequireCurrent(drafts, previous, pending: false));
            var updated = new PurchaseDraftSnapshot(previous?.Id ?? Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.Now, form);
            drafts.Add(updated);
            return updated;
        }, write: true);

    public void Delete(PurchaseDraftSnapshot draft) =>
        WithFile(drafts => drafts.Remove(RequireCurrent(drafts, draft, pending: false)), write: true);

    public PurchaseDraftSnapshot BeginRegistration(PurchaseDraftSnapshot draft, PurchaseDraftForm form) =>
        WithFile(drafts =>
        {
            var current = RequireCurrent(drafts, draft, pending: false);
            var pending = current with { Version = Guid.NewGuid(), UpdatedAt = DateTimeOffset.Now, Form = form, RegistrationPending = true };
            drafts[drafts.IndexOf(current)] = pending;
            return pending;
        }, write: true);

    public PurchaseDraftSnapshot? FinishRegistration(PurchaseDraftSnapshot pending, bool committed) =>
        WithFile<PurchaseDraftSnapshot?>(drafts =>
        {
            var current = RequireCurrent(drafts, pending, pending: true);
            if (committed)
            {
                drafts.Remove(current);
                return null;
            }
            var editable = current with { Version = Guid.NewGuid(), UpdatedAt = DateTimeOffset.Now, RegistrationPending = false };
            drafts[drafts.IndexOf(current)] = editable;
            return editable;
        }, write: true);

    private static PurchaseDraftSnapshot RequireCurrent(IEnumerable<PurchaseDraftSnapshot> drafts, PurchaseDraftSnapshot expected, bool pending)
    {
        var current = drafts.SingleOrDefault(x => x.Id == expected.Id);
        if (current is { RegistrationPending: true } && !pending)
            throw new PurchaseDraftException(PendingMessage);
        if (current == null || current.Version != expected.Version || current.RegistrationPending != pending)
            throw new PurchaseDraftException("下書きが変更または削除されました。一覧から開き直してください。");
        return current;
    }

    private T WithFile<T>(Func<List<PurchaseDraftSnapshot>, T> action, bool write = false)
    {
        if (!PurchaseOrderService.CanRegister || AppSession.Employee is not { } employee
            || employee.EmId != employeeId || employee.SoId != officeId)
            throw new PurchaseDraftException("下書きを利用する権限がありません。");

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var fileLock = new FileStream(path + ".lock", FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        List<PurchaseDraftSnapshot> drafts;
        try
        {
            using var stream = File.OpenRead(path);
            drafts = JsonSerializer.Deserialize<List<PurchaseDraftSnapshot>>(stream)
                ?? throw new IOException("下書きファイルの内容が不正です。");
        }
        catch (FileNotFoundException) { drafts = []; }
        var result = action(drafts);
        if (write) WriteFile(drafts);
        return result;
    }

    private void WriteFile(List<PurchaseDraftSnapshot> drafts)
    {
        var temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = File.Open(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, drafts);
                stream.Flush(flushToDisk: true);
            }
            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }
}
