using System.Data;
using System.Data.Common;
using System.IO;
using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static class OperationHistoryFixture
{
    internal static void Apply(SalesManagementContext db) => Apply(db.Database.GetDbConnection());

    internal static void Apply(DbConnection connection)
    {
        var name = connection.Database;
        var separator = name.LastIndexOf('_');
        if (separator < 0 || !Guid.TryParseExact(name[(separator + 1)..], "N", out _))
            throw new InvalidOperationException("Operation history fixtures require a GUID-named test catalog.");

        var wasOpen = connection.State == ConnectionState.Open;
        if (!wasOpen) connection.Open();
        try
        {
            using var command = connection.CreateCommand();
            command.CommandText = """
                IF DB_NAME() <> @catalog THROW 51020, N'Unexpected fixture catalog.', 1;
                EXEC sys.sp_set_session_context N'OperationHistoryExpectedCatalog', @catalog;
                EXEC sys.sp_set_session_context N'OperationHistoryOwnerApproved', 1;
                """ + Environment.NewLine + File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "PrepareOperationHistory.sql"));
            var parameter = command.CreateParameter();
            parameter.ParameterName = "@catalog";
            parameter.Value = name;
            command.Parameters.Add(parameter);
            command.ExecuteNonQuery();
        }
        finally
        {
            if (!wasOpen) connection.Close();
        }
    }
}
