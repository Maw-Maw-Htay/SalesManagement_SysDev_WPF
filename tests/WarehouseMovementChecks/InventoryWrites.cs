using System.IO;
using Microsoft.Data.SqlClient;
using SalesManagement_SysDev;

internal static partial class Program
{
    private static void CheckInventoryOperations(SqlConnection fixture, string connectionString, string database)
    {
        RequireReceivingFixture(fixture, database);
        const string setting = "SALESMANAGEMENT_CONNECTION_STRING";
        var previous = Environment.GetEnvironmentVariable(setting);
        Environment.SetEnvironmentVariable(setting, connectionString);
        try
        {
            var filters = new InventoryFilters("", "", "", "", "", null, null, null, InventorySort.Code, false);
            InventoryPage Read(InventoryFilters query) => InventoryService.LoadPageAsync(query, 1, 20, true, CancellationToken.None).GetAwaiter().GetResult();
            int Number(string query) => ReadNumber(fixture, query);
            int Stock(int id) => Number($"SELECT StQuantity FROM dbo.T_Stock WHERE PrID={id} AND StFlag=0");
            InventoryAdjustment Input(InventoryRowData row, int delta) =>
                new(row.ProductId, row.StockId!.Value, (int)row.Quantity!.Value, delta, row.LastUpdatedAt);

            var old = Read(filters);
            Check(!old.ManagementStorageReady && old.Rows.Count > 0, "pre-upgrade inventory reads the old schema");
            var upgrade = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Add-InventoryManagementStorage.sql"));
            Sql(fixture, upgrade);
            Sql(fixture, upgrade);
            Sql(fixture, """
                ALTER TABLE dbo.M_Employee ADD EmPassword nvarchar(100) NULL, EmPasswordHash nvarchar(255) NULL;
                INSERT dbo.M_Employee (EmID,PoID,SoID,EmFlag,EmName) VALUES (3,1,4,0,N'試験承認者');
                INSERT dbo.M_Product VALUES (8,1,1,N'ゼロ在庫',20,NULL,0,'H',N'白','20251001',0,NULL);
                INSERT dbo.T_Stock (PrID,StQuantity,StFlag) VALUES (8,0,0);
                """);
            var password = Guid.NewGuid().ToString("N");
            using (var command = fixture.CreateCommand())
            {
                command.CommandText = "UPDATE dbo.M_Employee SET EmPassword=@value WHERE EmID=3";
                command.Parameters.AddWithValue("@value", password);
                command.ExecuteNonQuery();
            }

            var current = Read(filters);
            var first = current.Rows.Single(row => row.ProductId == 1);
            var second = current.Rows.Single(row => row.ProductId == 6);
            var beforeFirst = Stock(1);
            var beforeSecond = Stock(6);
            var grouping = Read(filters with { Condition = InventoryCondition.Low });
            Check(current.ManagementStorageReady && grouping.Rows.Any(row => row.ProductId == 8 && row.ListConditionLabel == "在庫不足")
                && current.Summary!.Low == grouping.MatchCount, "inventory shortage includes a zero balance and agrees with its tab count");

            InventoryWriteResult Adjust(Guid batch, IReadOnlyList<InventoryAdjustment> lines, int approver = 3, string? approval = null,
                string reason = "棚卸差異") => InventoryService.AdjustAsync(batch, lines, reason, approver, approval ?? password).GetAwaiter().GetResult();

            var changes = new[] { Input(first, -1), Input(second, 3) };
            Check(!Adjust(Guid.NewGuid(), changes, approver: 1).Succeeded && !Adjust(Guid.NewGuid(), changes, approval: "").Succeeded,
                "self approval and missing approval are denied");
            Check(!Adjust(Guid.NewGuid(), changes, approval: Guid.NewGuid().ToString("N")).Succeeded,
                "invalid approval credentials are denied");
            Check(!Adjust(Guid.NewGuid(), [Input(first, -beforeFirst - 1)]).Succeeded
                && !Adjust(Guid.NewGuid(), [Input(first, 0)]).Succeeded
                && !Adjust(Guid.NewGuid(), changes, reason: " ").Succeeded,
                "negative results, all zero deltas and blank reasons are denied");
            Check(!Adjust(Guid.NewGuid(), [changes[0], changes[1] with { ExpectedQuantity = beforeSecond + 1 }]).Succeeded
                && Stock(1) == beforeFirst && Stock(6) == beforeSecond && Number("SELECT COUNT(*) FROM dbo.T_InventoryActivity") == 0,
                "one stale line prevents the complete batch and audit from being saved");

            Sql(fixture, """
                CREATE TRIGGER dbo.TR_InventoryChecks_RejectAudit ON dbo.T_InventoryActivity AFTER INSERT AS
                BEGIN
                    THROW 51000, N'inventory audit failure fixture', 1;
                END;
                """);
            Check(!Adjust(Guid.NewGuid(), changes).Succeeded && Stock(1) == beforeFirst && Stock(6) == beforeSecond
                && Number("SELECT COUNT(*) FROM dbo.T_InventoryActivity") == 0,
                "audit failure rolls back all inventory changes");
            Sql(fixture, "DROP TRIGGER dbo.TR_InventoryChecks_RejectAudit;");

            var batch = Guid.NewGuid();
            var result = Adjust(batch, changes);
            Check(result.Succeeded && Stock(1) == beforeFirst - 1 && Stock(6) == beforeSecond + 3
                && Number("SELECT COUNT(*) FROM dbo.T_InventoryActivity WHERE ApproverId=3 AND ActorId=1 AND Kind=0") == 2,
                $"bulk adjustment saves exact quantities and two approved audit rows ({result.Message})");
            Check(!Adjust(batch, changes).Succeeded && !Adjust(Guid.NewGuid(), changes).Succeeded,
                "duplicate submission and a stale edit are blocked");
            Check(Read(filters with { Sort = InventorySort.LastUpdated, Descending = true }).Rows[0].LastUpdatedAt != null,
                "last update is read from the recorded inventory adjustment");
            InventoryHistoryPage History(int? actor = null, DateTime? from = null, DateTime? to = null) =>
                InventoryService.LoadHistoryAsync(1, from, to, actor).GetAwaiter().GetResult();
            var entry = History(1, DateTime.Today, DateTime.Today).Entries.Single();
            Check(entry is { Delta: -1, ActorId: 1, Reason: "棚卸差異" } && entry.Before == beforeFirst
                && entry.After == beforeFirst - 1 && History(3).Count == 0 && History(from: DateTime.Today.AddDays(1)).Count == 0,
                "history keeps the before and after values and filters by date and actual operator");

            var orders = Number("SELECT COUNT(*) FROM dbo.T_Hattyu");
            var snapshot = InventoryService.LoadReorderAsync(6).GetAwaiter().GetResult();
            var fixedPolicy = new InventoryReorderPolicy(InventoryReorderMode.FixedQuantity, 70, 100, null, null, null);
            Check(snapshot.OutstandingQuantity > 0 && InventoryService.SaveReorderAsync(6, snapshot.Version, fixedPolicy).GetAwaiter().GetResult().Succeeded,
                "fixed policy saves and reads outstanding purchase quantities");
            var fixedSnapshot = InventoryService.LoadReorderAsync(6).GetAwaiter().GetResult();
            var periodicPolicy = new InventoryReorderPolicy(InventoryReorderMode.Periodic, null, null, 7, 120, DateTime.Today);
            Check(fixedSnapshot.Policy == fixedPolicy && fixedSnapshot.Version is { Length: > 0 }
                && !InventoryService.SaveReorderAsync(6, snapshot.Version, periodicPolicy).GetAwaiter().GetResult().Succeeded
                && InventoryService.SaveReorderAsync(6, fixedSnapshot.Version, periodicPolicy).GetAwaiter().GetResult().Succeeded
                && InventoryService.LoadReorderAsync(6).GetAwaiter().GetResult().Policy == periodicPolicy
                && Number("SELECT COUNT(*) FROM dbo.T_Hattyu") == orders,
                "periodic settings persist with a version check and create no purchase order");

            Check(InventoryService.SetVisibilityAsync([1, 6], true, "廃番商品", "試験コメント").GetAwaiter().GetResult().Succeeded
                && Read(filters).Rows.All(row => row.ProductId is not (1 or 6))
                && Read(filters with { Hidden = true }).Rows.Select(row => row.ProductId).SequenceEqual([1, 6])
                && Number("SELECT SUM(PrFlag) FROM dbo.M_Product WHERE PrID IN (1, 6)") == 0
                && Number("SELECT SUM(StFlag) FROM dbo.T_Stock WHERE PrID IN (1, 6)") == 0,
                "bulk hiding affects inventory visibility only and the hidden tab shows both items");
            Check(InventoryService.SetVisibilityAsync([1, 6], false, "", "").GetAwaiter().GetResult().Succeeded
                && Read(filters with { Hidden = true }).MatchCount == 0
                && History().Entries.Select(row => row.Kind).SequenceEqual(
                    [InventoryActivityKind.Restored, InventoryActivityKind.Hidden, InventoryActivityKind.Adjustment]),
                "restore retains stock and records hide and restore in newest-first order");
        }
        finally { Environment.SetEnvironmentVariable(setting, previous); }
    }
}

