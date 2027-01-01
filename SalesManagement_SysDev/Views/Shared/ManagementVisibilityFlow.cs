using System.Windows;

namespace SalesManagement_SysDev;

/// <summary>Common reason confirmation and result UI; each module supplies its existing service command.</summary>
internal static class ManagementVisibilityFlow
{
    internal static bool Show(Window? owner, string noun, IReadOnlyDictionary<int, string> targets,
        Func<int, int, string, Task<VisibilityChangeResult>> hide, string help, int? maximumReasonLength = null)
    {
        if (targets.Count == 0) return false;
        var dialog = new F_OrderHide(close => new VisibilityChangeViewModel(targets.Keys.ToArray(), close, false,
            noun, id => targets[id], hide, help, maximumReasonLength)) { Owner = owner };
        dialog.ShowDialog();
        if (!dialog.HasAttempted) return false;
        NotifyResult(owner, noun, dialog);
        return true;
    }

    internal static void NotifyResult(Window? owner, string noun, F_OrderHide dialog)
    {
        var succeeded = dialog.SuccessfulIds.Count;
        var message = $"成功 {succeeded:N0}件 / 失敗 {dialog.FailureCount:N0}件。";
        if (dialog.FailureCount > 0) message += "\n" + dialog.FailureDetails;
        F_OrderNotice.Show(owner, $"{noun}非表示の結果", message,
            dialog.FailureCount == 0 ? OrderNoticeKind.Success : succeeded > 0 ? OrderNoticeKind.Warning : OrderNoticeKind.Error);
    }
}
