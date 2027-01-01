using System.Windows.Input;

namespace SalesManagement_SysDev;

public sealed record VisibilityChangeResult(int TargetId, bool Succeeded, string Message);

public class VisibilityChangeViewModel : ViewModelBase
{
    private readonly int[] targetIds;
    private readonly int employeeId;
    private readonly Func<int, int, string, Task<VisibilityChangeResult>> changeVisibility;
    private readonly HashSet<int> succeeded = [];
    private readonly Dictionary<int, string> failures = [];
    private readonly RelayCommand hideCommand, closeCommand;
    private string reason = "", reasonError = "", feedback = "";
    private bool isBusy, hasAttempted;

    private readonly string noun;
    private readonly Func<int, string> formatNumber;
    private readonly string? help;
    private readonly int? maximumReasonLength;

    public VisibilityChangeViewModel(IReadOnlyCollection<int> ids, Action close, bool restore,
        string noun, Func<int, string> formatNumber,
        Func<int, int, string, Task<VisibilityChangeResult>> changeVisibility,
        string? help = null, int? maximumReasonLength = null)
    {
        targetIds = ids.Distinct().ToArray();
        employeeId = AppSession.Employee?.EmId ?? 0;
        IsRestore = restore;
        this.noun = noun;
        this.formatNumber = formatNumber;
        this.changeVisibility = changeVisibility;
        this.help = help;
        this.maximumReasonLength = maximumReasonLength;
        hideCommand = new RelayCommand(async () => await ApplyAsync(), () => CanHide);
        closeCommand = new RelayCommand(close, () => CanClose);
        if (this.targetIds.Length == 0 || this.targetIds.Any(id => id <= 0))
            feedback = $"{ActionPhrase}する{noun}を選択してください。";
    }

    public bool IsRestore { get; }
    private string ActionPhrase => IsRestore ? "復元" : "非表示に";
    public string DialogTitle => IsRestore ? $"{noun}を復元" : $"{noun}を非表示";
    public string ReasonLabel => IsRestore ? "復元理由" : "非表示理由";
    public string ReasonExample => IsRestore ? "例：誤って非表示にしたため復元する" : "例：重複登録のため非表示にする";
    public string VisibilityHelp => help ?? (IsRestore ? $"復元した{noun}は、{noun}一覧に表示されます。" : "履歴管理の『非表示データ』から確認・復元できます。");
    public string TargetText => targetIds.Length == 1 ? $"対象{noun}：{formatNumber(targetIds[0])}" : $"対象：選択した{noun} {targetIds.Length}件";
    public string ConfirmationMessage => $"{(targetIds.Length == 1 ? $"この{noun}" : $"選択した{noun}")}を{ActionPhrase}しますか？";
    public string Reason
    {
        get => reason;
        set
        {
            if (!CanEdit || !Set(ref reason, value)) return;
            ValidateReason();
            Refresh();
        }
    }
    public string ReasonError { get => reasonError; private set => Set(ref reasonError, value); }
    public string Feedback { get => feedback; private set => Set(ref feedback, value); }
    public bool IsBusy => isBusy;
    public bool CanClose => !isBusy;
    public bool CanEdit => !isBusy && !IsComplete;
    public bool IsComplete => targetIds.Length > 0 && succeeded.Count == targetIds.Length;
    public bool HasAttempted => hasAttempted;
    public bool HasChanges => succeeded.Count > 0;
    public bool HasFailures => failures.Count > 0 || (Feedback.Length > 0 && !IsComplete);
    public string FailureDetails => string.Join("\n", targetIds.Where(failures.ContainsKey).Select(id => $"{formatNumber(id)}：{failures[id]}"));
    public IReadOnlyCollection<int> SuccessfulIds => succeeded.ToArray();
    public int FailureCount => failures.Count;
    public bool CanHide => CanEdit && targetIds.Length > 0 && targetIds.All(id => id > 0) && !string.IsNullOrWhiteSpace(reason)
        && (maximumReasonLength == null || reason.Trim().Length <= maximumReasonLength);
    public string ConfirmLabel => isBusy ? "処理中…" : hasAttempted && !IsComplete ? "失敗分を再試行" : $"{ActionPhrase}する";
    public string CloseLabel => hasAttempted ? "閉じる" : "キャンセル";
    public ICommand HideCommand => hideCommand;
    public ICommand CloseCommand => closeCommand;

    private bool ValidateReason()
    {
        ReasonError = string.IsNullOrWhiteSpace(reason) ? $"{ReasonLabel}を入力してください。"
            : maximumReasonLength is int limit && reason.Trim().Length > limit ? $"{ReasonLabel}は{limit}文字以内で入力してください。" : "";
        return ReasonError.Length == 0;
    }

    public Task HideAsync() => ApplyAsync();

    private async Task ApplyAsync()
    {
        if (isBusy || IsComplete) return;
        if (!ValidateReason() || !CanHide) return;
        // Capture the submitted text once; each successful record keeps the reason from its own transaction.
        var submittedReason = reason.Trim();
        isBusy = true;
        Feedback = "";
        Refresh();
        try
        {
            // Existing bulk policy: each record + audit is atomic, other records continue after a failure.
            foreach (var id in targetIds.Where(id => !succeeded.Contains(id)))
            {
                try
                {
                    var result = await changeVisibility(id, employeeId, submittedReason);
                    if (result.TargetId != id) throw new InvalidOperationException($"対象{noun}と処理結果が一致しません。");
                    if (result.Succeeded) { succeeded.Add(id); failures.Remove(id); }
                    else failures[id] = result.Message;
                }
                catch
                {
                    failures[id] = "処理結果を確認できませんでした。一覧・履歴を確認してから再試行してください。";
                }
            }
            hasAttempted = true;
            Feedback = IsComplete
                ? $"{(targetIds.Length == 1 ? noun : $"{succeeded.Count}件の{noun}")}を{ActionPhrase}しました。"
                : $"成功 {succeeded.Count}件 / 失敗 {failures.Count}件。失敗した{noun}は下記を確認してください。";
        }
        finally
        {
            isBusy = false;
            Refresh();
        }
    }

    private void Refresh()
    {
        foreach (var name in new[] { nameof(IsBusy), nameof(CanClose), nameof(CanEdit), nameof(IsComplete), nameof(HasAttempted),
                     nameof(HasChanges), nameof(HasFailures), nameof(FailureCount), nameof(FailureDetails), nameof(CanHide), nameof(ConfirmLabel), nameof(CloseLabel) }) Notify(name);
        hideCommand.Refresh(); closeCommand.Refresh();
    }
}
