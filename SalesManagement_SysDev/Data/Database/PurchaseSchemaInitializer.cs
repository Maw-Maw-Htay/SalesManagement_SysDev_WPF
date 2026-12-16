using System.IO;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

public static class PurchaseSchemaInitializer
{
    internal const string PendingReceiptColumnsReady = """
        COLUMNPROPERTY(OBJECT_ID(N'dbo.T_Warehousing'), N'WaDate', 'AllowsNull') = 1
            AND COLUMNPROPERTY(OBJECT_ID(N'dbo.T_Warehousing'), N'EmID', 'AllowsNull') = 1
        """;

    internal static bool CanCreatePendingReceipt(SalesManagementContext db) =>
        db.Database.SqlQueryRaw<int>(
            "SELECT CASE WHEN " + PendingReceiptColumnsReady + " THEN 1 ELSE 0 END AS [Value]").Single() == 1;

    public static void EnsureReady(SalesManagementContext db)
    {
        using var script = typeof(PurchaseSchemaInitializer).Assembly
            .GetManifestResourceStream("SalesManagement.PreparePurchaseSchema.sql")
            ?? throw new InvalidOperationException("発注・入庫の準備に必要なSQLが見つかりません。");
        using var reader = new StreamReader(script);
        db.Database.ExecuteSqlRaw(reader.ReadToEnd());
    }
}
