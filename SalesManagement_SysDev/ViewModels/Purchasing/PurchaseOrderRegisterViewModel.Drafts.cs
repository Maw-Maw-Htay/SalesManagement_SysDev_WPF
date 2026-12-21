using System.Globalization;

namespace SalesManagement_SysDev;

public sealed partial class PurchaseOrderRegisterViewModel
{
    internal PurchaseOrderRegisterViewModel(PurchaseDraftSnapshot draft) : this(loadOnCreate: false)
    {
        SetDraft(draft);
        _ = LoadCatalogAsync();
    }

    internal PurchaseDraftSnapshot? Draft { get; private set; }
    private bool HasUnavailableDraftItems => Draft != null && SelectedMaker is { } maker
        && (makers.All(x => x.Id != maker.Id) || Lines.Any(line => products.All(x => x.Id != line.Product.Id || x.MakerId != maker.Id)));

    public bool CanEditForm => CanCancel && Draft?.RegistrationPending != true && (Draft == null || !IsLoading);
    public bool CanSaveDraft => CanEditForm && !IsLoading && PurchaseOrderService.CanRegister;

    internal PurchaseDraftForm CaptureDraft(string dateText) =>
        new(SelectedMaker, OrderDate, dateText, SelectedProduct?.Id, ProductSearchText, QuantityText,
            Lines.Select(line => new PurchaseDraftLine(line.Product.Id, line.Product.MakerId,
                line.Product.Code, line.Product.Name, line.QuantityText)).ToArray());

    internal async Task SaveDraftAsync(string dateText)
    {
        if (!CanSaveDraft) return;
        var form = CaptureDraft(dateText);
        var previous = Draft;
        var store = PurchaseDraftStore.ForCurrentEmployee();
        IsRegistrationFlowActive = true;
        try
        {
            SetDraft(await Task.Run(() => store.Save(previous, form)));
            Feedback = "";
        }
        finally { IsRegistrationFlowActive = false; }
    }

    private void SetDraft(PurchaseDraftSnapshot? draft)
    {
        Draft = draft;
        Notify(nameof(Makers));
        NotifyRegistrationState();
    }

    private void RestoreDraft(PurchaseDraftForm form)
    {
        if (Lines.Count != 0) return;
        SelectedMaker = form.Maker is { } saved ? makers.FirstOrDefault(maker => maker.Id == saved.Id) ?? saved : null;
        OrderDate = form.OrderDate;
        SelectedProduct = products.FirstOrDefault(product => product.Id == form.SelectedProductId
            && product.MakerId == SelectedMaker?.Id);
        ProductSearchText = form.ProductSearch;
        QuantityText = form.QuantityText;
        foreach (var savedLine in form.Lines)
        {
            var product = products.FirstOrDefault(x => x.Id == savedLine.ProductId && x.MakerId == savedLine.MakerId)
                ?? savedLine.ToUnavailableProduct(form.Maker?.Name ?? "");
            var line = new PurchaseOrderDraftLine(product, 1) { QuantityText = savedLine.QuantityText };
            line.PropertyChanged += LineChanged;
            Lines.Add(line);
        }
    }

    private async Task<PurchaseOperationResult> RegisterDraftAsync(PurchaseDraftSnapshot draft, PurchaseLineInput[] input, string? dateText)
    {
        var store = PurchaseDraftStore.ForCurrentEmployee();
        var form = CaptureDraft(dateText ?? OrderDate?.ToString("yyyy/MM/dd", CultureInfo.InvariantCulture) ?? "");
        var actorId = AppSession.Employee!.EmId;
        var makerId = SelectedMaker!.Id;
        var date = OrderDate;
        var requestedDate = RequestedReceiptDate;
        PurchaseDraftSnapshot pending;
        try
        {
            pending = await Task.Run(() => store.BeginRegistration(draft, form));
        }
        catch (PurchaseDraftException ex)
        {
            return new(false, null, ex.Message);
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return new(false, null, "下書きの登録準備を保存できなかったため、発注を送信しませんでした。一覧から開き直してください。");
        }
        SetDraft(pending);

        PurchaseOperationResult result;
        try
        {
            result = await Task.Run(() => PurchaseOrderService.Register(actorId, makerId, date, input, requestedDate, pending.Version));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine(ex);
            return new(false, null, PurchaseDraftStore.PendingMessage);
        }

        try
        {
            SetDraft(await Task.Run(() => store.FinishRegistration(pending, committed: result.Succeeded)));
        }
        catch (Exception ex)
        {
            // The saved pending state still prevents a second submission if local cleanup fails.
            System.Diagnostics.Debug.WriteLine(ex);
            if (!result.Succeeded) return result with { Message = result.Message + "\n" + PurchaseDraftStore.PendingMessage };
        }
        return result;
    }
}
