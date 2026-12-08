namespace SalesManagement_SysDev;

public sealed record OrderEntrySession(string EmployeeName, string Role, string OfficeName)
{
    internal static OrderEntrySession Create()
    {
        var employee = AppSession.Employee;
        var office = employee?.So?.SoName;
        var prefix = SalesManagementContext.IsDemoMode ? "［デモ］ " : "";
        return new(prefix + employee?.EmName, AppSession.Role, string.IsNullOrWhiteSpace(office) ? "未設定" : office);
    }
}
