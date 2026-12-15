using SalesManagement_SysDev;

if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("SALESMANAGEMENT_CONNECTION_STRING")))
    throw new InvalidOperationException("A dedicated verification database connection is required.");

foreach (var (employeeId, expected) in new[] { (10, 4), (11, 0), (12, 2) })
{
    AppSession.Employee = new MEmployee { EmId = employeeId };
    var rows = await BusinessHistoryService.ReadAsync("在庫管理");
    if (rows.Count != expected)
        throw new InvalidOperationException($"Employee {employeeId}: expected {expected}, got {rows.Count}.");
    if (rows.Any(x => x.Number == "STK-000002") != (employeeId is 10 or 12))
        throw new InvalidOperationException($"Employee {employeeId}: Osaka receipt visibility is incorrect.");
    if (rows.Any(x => x.Number == "STK-000003") != (employeeId == 10))
        throw new InvalidOperationException($"Employee {employeeId}: unknown office visibility is incorrect.");
    Console.WriteLine($"Employee {employeeId}: {rows.Count} rows verified");
}
