using Microsoft.EntityFrameworkCore;
using SalesManagement_SysDev;

internal static class InventoryUxQueryChecks
{
    public static async Task RunAsync(SalesManagementContext db, MEmployee admin, MProduct source)
    {
        AppSession.Employee = admin;
        await CheckMakerFiltersAsync(db, source);
        var parentCategory = await db.MSmallClassifications.Where(x => x.ScId == source.ScId).Select(x => x.McId).SingleAsync();
        var categories = new[] { new MSmallClassification { McId = parentCategory, ScName = "UX-A", ScFlag = 0 },
            new MSmallClassification { McId = parentCategory, ScName = "UX-Z", ScFlag = 0 } };
        db.MSmallClassifications.AddRange(categories); await db.SaveChangesAsync();
        var products = Enumerable.Range(1, 25).Select(index => new MProduct
        {
            MaId = source.MaId, ScId = categories[index % 2].ScId, PrName = $"在庫UX検証{(index * 7) % 26:00}", Price = source.Price,
            PrSafetyStock = index == 25 ? -1 : index == 24 ? 0 : 10, PrModelNumber = "UX", PrColor = "白",
            PrReleaseDate = DateTime.Today, PrFlag = 0
        }).ToArray();
        db.MProducts.AddRange(products); await db.SaveChangesAsync();
        foreach (var (product, index) in products.Select((value, index) => (value, index + 1)).Where(pair => pair.Item2 <= 20))
            db.TStocks.Add(new TStock { PrId = product.PrId, StFlag = 0, StQuantity = index % 3 == 0 ? 0 : index % 3 == 1 ? 5 : 15 });
        db.TStocks.AddRange(
            new TStock { PrId = products[21].PrId, StFlag = 0, StQuantity = -1 },
            new TStock { PrId = products[22].PrId, StFlag = 0, StQuantity = 5 },
            new TStock { PrId = products[22].PrId, StFlag = 0, StQuantity = 8 },
            new TStock { PrId = products[23].PrId, StFlag = 2, StQuantity = 7 },
            new TStock { PrId = products[24].PrId, StFlag = 0, StQuantity = 5 });
        var quantities = products.Select((product, index) => (product.PrId, Quantity: (index * 7) % 26 + 1)).ToDictionary(x => x.PrId, x => x.Quantity);
        db.THattyus.Add(new THattyu { MaId = source.MaId, EmId = admin.EmId, RegisteredOfficeId = admin.SoId,
            HaDate = DateTime.Today, HaFlag = 0, WaWarehouseFlag = 0,
            THattyuDetails = products.Select(product => new THattyuDetail { PrId = product.PrId, HaQuantity = quantities[product.PrId] }).ToArray() });
        await db.SaveChangesAsync();
        var filters = new InventoryFilters("在庫UX検証", "", "", "", "", null, null, null, InventorySort.Code, false);
        var all = await InventoryService.ReadPageAsync(db, filters, 1, 100, true, CancellationToken.None);
        Assert(all.MatchCount == 20 && all.Summary!.Registered == 20, "inventory summary includes registered balances only and follows text search");
        Assert(all.Summary!.Unavailable == 0 && all.Summary.Registered == all.Summary.Normal + all.Summary.Low + all.Summary.Empty,
            "registered inventory totals equal the three visible stock conditions");
        var lookup = InventoryService.ReadCurrentStock(db, products.Select(x => x.PrId).ToArray());
        Assert(lookup[products[20].PrId].State == InventoryStockState.MissingRecord
            && lookup[products[21].PrId].State == InventoryStockState.InvalidQuantity
            && lookup[products[22].PrId].State == InventoryStockState.DuplicateActiveRecords
            && lookup[products[23].PrId].State == InventoryStockState.InactiveRecord
            && all.Rows.All(x => x.ProductId != products[24].PrId),
            "list exclusion preserves missing, negative, duplicate and hidden diagnostics in common stock reads");
        foreach (var state in Enum.GetValues<InventoryCondition>())
        {
            var page = await InventoryService.ReadPageAsync(db, filters with { Condition = state }, 1, 100, true, CancellationToken.None);
            var count = state switch { InventoryCondition.Normal => page.Summary!.Normal, InventoryCondition.Low => page.Summary!.Low,
                InventoryCondition.Empty => page.Summary!.Empty, _ => page.Summary!.Unavailable };
            Assert(page.MatchCount == count && page.Rows.All(row => row.Condition == state), $"inventory {state} badge agrees with its filtered rows");
        }
        var range = await InventoryService.ReadPageAsync(db, filters with { Minimum = 1 }, 1, 100, true, CancellationToken.None);
        Assert(range.MatchCount == 14 && range.Summary!.Registered == 14 && range.Summary.Empty == 0 && range.Summary.Unavailable == 0,
            "quantity search updates badges and does not treat missing balances as zero");
        foreach (var sort in Enum.GetValues<InventorySort>())
        foreach (var descending in new[] { false, true })
        {
            var ordered = await InventoryService.ReadPageAsync(db, filters with { Sort = sort, Descending = descending }, 1, 100, false, CancellationToken.None);
            var expected = Expected(all.Rows, quantities, sort, descending).Select(row => row.ProductId).ToArray();
            var actual = new List<int>();
            foreach (var number in Enumerable.Range(1, (all.MatchCount + 9) / 10))
            {
                var page = await InventoryService.ReadPageAsync(db, filters with { Sort = sort, Descending = descending }, number, 10, false, CancellationToken.None);
                actual.AddRange(page.Rows.Select(row => row.ProductId));
            }
            Assert(ordered.Rows.Select(row => row.ProductId).SequenceEqual(expected) && actual.SequenceEqual(expected),
                $"inventory {sort} {(descending ? "descending" : "ascending")} applies to all results before pagination");
        }
        Assert(all.Rows.All(row => row.LastUpdatedAt == null && row.LastUpdatedText == "未記録"), "inventory date sorting never invents timestamps");
        using var csv = new StringWriter();
        await InventoryService.ExportAsync(filters with { Sort = InventorySort.OutstandingQuantity, Descending = true }, csv);
        var codes = csv.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Skip(1).Select(line => line.Split(',')[0].Trim('"')).ToArray();
        Assert(codes.SequenceEqual(Expected(all.Rows, quantities, InventorySort.OutstandingQuantity, true).Select(row => row.DisplayCode)),
            "inventory CSV preserves the global outstanding quantity sort order");
        var target = all.Rows.First(row => row.StockId != null && row.Quantity != null);
        var hidden = InventoryService.Hide(target, "在庫UX検証の非表示");
        Assert(hidden.Succeeded, "existing inventory hide service saves the selected product");
        var hiddenStock = await db.TStocks.AsNoTracking().SingleAsync(x => x.StId == target.StockId);
        Assert(hiddenStock.StFlag == 2 && hiddenStock.StQuantity == target.Quantity,
            "inventory hide preserves the quantity and changes only visibility");
        var afterHide = await InventoryService.ReadPageAsync(db, filters, 1, 100, true, CancellationToken.None);
        Assert(afterHide.MatchCount == 19 && afterHide.Rows.All(x => x.ProductId != target.ProductId),
            "inventory hide refresh removes the hidden product and updates the count");
        var restored = InventoryService.Restore(new InventoryService.HiddenStock(hiddenStock.StId, hiddenStock.PrId, target.ProductName, hiddenStock.StQuantity));
        Assert(restored.Succeeded && (await db.TStocks.AsNoTracking().SingleAsync(x => x.StId == target.StockId)).StQuantity == target.Quantity,
            "existing history restore service preserves the stock quantity");

    }

    private static async Task CheckMakerFiltersAsync(SalesManagementContext db, MProduct source)
    {
        var makers = new[] { "在庫メーカー候補A", "在庫メーカー候補A", "在庫メーカー候補AB", "  " }
            .Select(name => new MMaker { MaName = name, MaAddress = "検証用", MaPostal = "0000000",
                MaPhone = "000-0000-0000", MaFax = "000-0000-0000", MaFlag = 0 }).ToArray();
        db.MMakers.AddRange(makers); await db.SaveChangesAsync();
        var products = makers.Select((maker, index) => new MProduct
        {
            MaId = maker.MaId, ScId = source.ScId, PrName = $"メーカー候補検証{index}", Price = 100,
            PrSafetyStock = 10, PrModelNumber = "MakerFilter", PrColor = "白", PrReleaseDate = DateTime.Today, PrFlag = 0,
            TStocks = [new TStock { StFlag = 0, StQuantity = index % 2 == 0 ? 5 : 20 }]
        }).ToArray();
        db.MProducts.AddRange(products); await db.SaveChangesAsync();
        var names = await InventoryService.ReadMakerNamesAsync(db);
        Assert(names.Count(x => x == "在庫メーカー候補A") == 1 && names.Contains("在庫メーカー候補AB")
            && names.All(x => !string.IsNullOrWhiteSpace(x)) && names.SequenceEqual(names.OrderBy(x => x, StringComparer.CurrentCulture)),
            "manufacturer choices come from product masters with distinct, nonblank ascending names");
        var filters = new InventoryFilters("メーカー候補検証", "", "", "在庫メーカー候補A", "", null, null, null, InventorySort.Code, false);
        var page = await InventoryService.ReadPageAsync(db, filters, 1, 20, true, CancellationToken.None);
        Assert(page.MatchCount == 2 && page.Rows.All(x => x.Maker == "在庫メーカー候補A"),
            "selected manufacturer matches exactly and does not include a longer manufacturer name");
        var combined = await InventoryService.ReadPageAsync(db, filters with { Name = "検証", Minimum = 1, Maximum = 9,
            Condition = InventoryCondition.Low }, 1, 20, true, CancellationToken.None);
        Assert(combined.MatchCount == 1 && combined.Rows.Single().ProductId == products[0].PrId
            && combined.Summary!.Registered == 1 && combined.Summary.Low == 1,
            "manufacturer combines with text, quantity and stock-status filters in database results and counts");
        var all = await InventoryService.ReadPageAsync(db, filters with { Maker = "" }, 1, 20, true, CancellationToken.None);
        Assert(all.MatchCount == 4, "clearing manufacturer includes all matching manufacturers again");
    }

    private static IEnumerable<InventoryRowData> Expected(IReadOnlyList<InventoryRowData> rows, Dictionary<int, int> quantities, InventorySort sort, bool descending)
    {
        IOrderedEnumerable<InventoryRowData> order = sort switch
        {
            InventorySort.Name => descending ? rows.OrderByDescending(x => x.ProductName, StringComparer.Ordinal) : rows.OrderBy(x => x.ProductName, StringComparer.Ordinal),
            InventorySort.Category => descending ? rows.OrderByDescending(x => x.Classification, StringComparer.Ordinal) : rows.OrderBy(x => x.Classification, StringComparer.Ordinal),
            InventorySort.Quantity => descending ? rows.OrderBy(x => !x.Quantity.HasValue).ThenByDescending(x => x.Quantity) : rows.OrderBy(x => !x.Quantity.HasValue).ThenBy(x => x.Quantity),
            InventorySort.SafetyStock => descending ? rows.OrderBy(x => x.SafetyStock is null or < 0).ThenByDescending(x => x.SafetyStock) : rows.OrderBy(x => x.SafetyStock is null or < 0).ThenBy(x => x.SafetyStock),
            InventorySort.Condition => descending ? rows.OrderByDescending(x => x.Condition) : rows.OrderBy(x => x.Condition),
            InventorySort.OutstandingQuantity => descending ? rows.OrderByDescending(x => quantities[x.ProductId]) : rows.OrderBy(x => quantities[x.ProductId]),
            InventorySort.LastUpdated => rows.OrderBy(x => x.ProductId),
            _ => descending ? rows.OrderByDescending(x => x.ProductId) : rows.OrderBy(x => x.ProductId)
        };
        return order.ThenBy(x => x.ProductId);
    }
    private static void Assert(bool value, string message)
    { if (!value) throw new InvalidOperationException("FAIL: " + message); Console.WriteLine("PASS " + message); }
}
