namespace SalesManagement_SysDev;

public sealed record OrderHideResult(int OrderId, bool Succeeded, string Message);

public interface IOrderHideDataSource
{
    Task<OrderHideResult> HideAsync(int orderId, int employeeId, string reason);
}

internal static class OrderVisibilityDataSource
{
    public static Task<OrderHideResult> ChangeAsync(int orderId, int employeeId, bool hidden, string reason) => Task.Run(() =>
    {
        var succeeded = BusinessService.SetOrderVisibility(orderId, employeeId, hidden, reason, out var message);
        return new OrderHideResult(orderId, succeeded, message);
    });
}

public sealed class OrderHideViewModel : VisibilityChangeViewModel
{
    public OrderHideViewModel(IReadOnlyCollection<int> orderIds, Action close, IOrderHideDataSource? source = null)
        : this(orderIds, close, false, source) { }

    internal OrderHideViewModel(IReadOnlyCollection<int> orderIds, Action close, bool restore, IOrderHideDataSource? source)
        : base(orderIds, close, restore, "受注", id => $"ORD-{id:000000}", async (id, actor, reason) =>
        {
            var result = await (source == null
                ? OrderVisibilityDataSource.ChangeAsync(id, actor, !restore, reason)
                : source.HideAsync(id, actor, reason));
            return new VisibilityChangeResult(result.OrderId, result.Succeeded, result.Message);
        }) { }

    public IReadOnlyCollection<int> SuccessfulOrderIds => SuccessfulIds;
}
