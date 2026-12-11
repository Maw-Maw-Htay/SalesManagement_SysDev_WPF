using System.IO;
using Microsoft.EntityFrameworkCore;

namespace SalesManagement_SysDev;

internal static class InventorySettingsSchemaInitializer
{
    internal static void EnsureReady(SalesManagementContext db)
    {
        using var script = typeof(InventorySettingsSchemaInitializer).Assembly
            .GetManifestResourceStream("SalesManagement.PrepareInventorySettings.sql")
            ?? throw new InvalidOperationException("発注方式設定の準備SQLが見つかりません。");
        using var reader = new StreamReader(script);
        db.Database.ExecuteSqlRaw(reader.ReadToEnd());
    }
}
