using System.IO;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal sealed class OperationHistorySchemaException : InvalidOperationException
{
    internal const string UpdateMessage = "データベースの更新が必要です。READMEの手順に従って更新してください。";

    internal OperationHistorySchemaException() : base(UpdateMessage) { }
}

internal static class OperationHistorySchema
{
    private static readonly Lazy<string> CompatibilitySql = new(() =>
    {
        using var script = typeof(OperationHistorySchema).Assembly
            .GetManifestResourceStream("SalesManagement.VerifyOperationHistory.sql")
            ?? throw new InvalidOperationException("The operation history compatibility query is not embedded.");
        using var reader = new StreamReader(script);
        return reader.ReadToEnd();
    });

    private const string WriteAccessSql = """
        SELECT CASE WHEN OBJECT_ID(N'dbo.T_OperationHistory', N'U') IS NOT NULL
            AND HAS_PERMS_BY_NAME(N'dbo.T_OperationHistory', N'OBJECT', N'SELECT') = 1
            AND HAS_PERMS_BY_NAME(N'dbo.T_OperationHistory', N'OBJECT', N'INSERT') = 1
            THEN 1 ELSE 0 END AS [Value]
        """;

    internal static async Task EnsureCompatibleAsync(SalesManagementContext db, CancellationToken cancellationToken)
    {
        var rows = await db.Database.SqlQueryRaw<int>(CompatibilitySql.Value).ToListAsync(cancellationToken);
        if (rows.Single() != 0) throw new OperationHistorySchemaException();
    }

    internal static void EnsureAvailableForWrite(SalesManagementContext db)
    {
        if (db.Database.SqlQueryRaw<int>(WriteAccessSql).Single() != 1) throw new OperationHistorySchemaException();
    }

    internal static async Task EnsureAvailableForWriteAsync(SalesManagementContext db)
    {
        if (await db.Database.SqlQueryRaw<int>(WriteAccessSql).SingleAsync() != 1) throw new OperationHistorySchemaException();
    }
}
