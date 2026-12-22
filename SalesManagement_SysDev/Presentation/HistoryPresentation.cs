using System.Globalization;
using System.Text.Json;

namespace SalesManagement_SysDev;

internal sealed record HistoryComparison(string Field, string Before, string After);

/// <summary>Formats only explicitly supported recorded fields. Current masters never fill historical values.</summary>
internal static class HistoryPresentation
{
    private static readonly Dictionary<string, string> Fields = new()
    {
        ["ClId"]="顧客ID", ["EmId"]="担当社員ID", ["SoId"]="営業所ID", ["RegisteredOfficeId"]="受付営業所ID",
        ["ScopeOfficeId"]="対象営業所ID", ["MaId"]="メーカーID", ["ScId"]="小分類ID", ["PoId"]="役職ID",
        ["OrId"]="関連受注番号", ["HaId"]="関連発注番号", ["RegisteredOrderId"]="登録済み受注番号",
        ["OrDate"]="受注日", ["OrDeliveryDate"]="納品希望日", ["ChDate"]="注文日", ["HaDate"]="発注日",
        ["WaDate"]="入庫日", ["RequestedReceiptDate"]="入庫予定日", ["SyDate"]="出庫日", ["ArDate"]="入荷日",
        ["ShFinishDate"]="出荷完了日", ["SaDate"]="売上日", ["EmHiredate"]="入社日", ["UpdatedAt"]="更新日時",
        ["ClName"]="顧客名", ["PrName"]="商品名", ["EmName"]="社員名", ["PrId"]="商品ID",
        ["StQuantity"]="在庫数", ["Price"]="販売価格", ["PrJcode"]="JANコード", ["PrSafetyStock"]="安全在庫数",
        ["PrModelNumber"]="型番", ["PrColor"]="色", ["PrReleaseDate"]="発売日",
        ["Mode"]="発注方式", ["ReorderPoint"]="発注点", ["OrderQuantity"]="発注数量", ["IntervalDays"]="発注間隔（日）",
        ["TargetQuantity"]="目標在庫数", ["NextOrderDate"]="次回発注予定日",
        ["OrQuantity"]="受注数量", ["ChQuantity"]="注文数量", ["HaQuantity"]="発注数量",
        ["WaQuantity"]="入庫数量", ["SyQuantity"]="出庫数量", ["ArQuantity"]="入荷数量",
        ["ShQuantity"]="出荷数量", ["SaQuantity"]="売上数量", ["OrTotalPrice"]="受注明細金額",
        ["SaPrTotalPrice"]="売上明細金額"
    };
    private static readonly Dictionary<string, string> Prefixes = new()
    {
        ["受注管理"]="Or", ["注文管理"]="Ch", ["発注管理"]="Ha", ["入庫管理"]="Wa",
        ["出庫管理"]="Sy", ["入荷管理"]="Ar", ["出荷管理"]="Sh", ["売上管理"]="Sa",
        ["在庫管理"]="St", ["顧客管理"]="Cl", ["商品管理"]="Pr", ["社員管理"]="Em"
    };

    internal static string Operation(string module, string code)
    {
        var name = module.Replace("管理", "");
        return code switch
        {
            "register" => name + "登録", "update" => name + "更新", "generate" => name + "作成",
            "confirm" => module == "入庫管理" ? "棚入れ確定" : name + "確定",
            "hide" => name + "非表示", "restore" => name + "表示復帰",
            "import" => name + "CSV取込", "assign_office" => "発注受付営業所設定",
            "adjust_stock" => "在庫調整", "update_reorder" => "発注方式変更",
            "change_assignment" => "社員所属・権限変更", "change_password" => "社員パスワード変更",
            "save_draft" => "受注下書き保存", "delete_draft" => "受注下書き削除",
            _ => "記録済み操作"
        };
    }

    internal static IReadOnlyList<HistoryComparison> Compare(string module, string? before, string? after)
    {
        var left = Parse(module, before);
        var right = Parse(module, after);
        return left.Keys.Union(right.Keys).Where(key => left.GetValueOrDefault(key) != right.GetValueOrDefault(key))
            .Select(key => new HistoryComparison(key, left.GetValueOrDefault(key) ?? "未記録",
                right.GetValueOrDefault(key) ?? "未記録")).ToArray();
    }

    private static Dictionary<string, string> Parse(string module, string? json)
    {
        var result = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(json)) return result;
        try
        {
            using var document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = 16 });
            if (document.RootElement.ValueKind != JsonValueKind.Object) return result;
            ReadFields(module, document.RootElement, result, "");
            if (document.RootElement.TryGetProperty("ChangedLines", out var lines) && lines.ValueKind == JsonValueKind.Array)
            {
                var index = 0;
                foreach (var line in lines.EnumerateArray())
                {
                    if (line.ValueKind != JsonValueKind.Object) continue;
                    // Audit line snapshots have no line ID. Preserve their recorded order, never pair different products.
                    var product = line.TryGetProperty("PrId", out var id) ? id.ToString() : "未記録";
                    ReadFields(module, line, result, $"明細{++index}（商品ID {product}） ");
                }
            }
        }
        catch (JsonException) { }
        return result;
    }

    private static void ReadFields(string module, JsonElement data, Dictionary<string, string> output, string prefix)
    {
        foreach (var item in data.EnumerateObject())
        {
            var label = Fields.GetValueOrDefault(item.Name);
            if (Prefixes.TryGetValue(module, out var modulePrefix))
            {
                if (item.Name == modulePrefix + "Flag") label = "管理状態";
                if (item.Name == modulePrefix + "StateFlag" || item.Name == "WaShelfFlag") label = module.Replace("管理", "") + "状態";
                if (item.Name == "WaWarehouseFlag") label = "倉庫到着状態";
            }
            if (label == null || item.Value.ValueKind is JsonValueKind.Object or JsonValueKind.Array) continue;
            output[prefix + label] = Format(item.Name, item.Value);
        }
    }

    private static string Format(string field, JsonElement value)
    {
        if (value.ValueKind == JsonValueKind.Null) return "未設定";
        var text = value.ToString();
        if (field == "Mode")
            return text switch { "1" => "定量発注", "2" => "定期発注", _ => $"未対応の方式（{text}）" };
        if (field.EndsWith("StateFlag") || field == "WaShelfFlag")
            return text switch { "0" => "未確定", "1" => "確定済み", _ => $"未対応の状態（{text}）" };
        if (field == "WaWarehouseFlag")
            return text switch { "0" => "未到着", "1" => "到着済み", _ => $"未対応の状態（{text}）" };
        if (field.EndsWith("Flag"))
            return text switch { "0" => "表示中", "2" => "非表示", "1" when field is "PrFlag" or "ClFlag" => "非表示",
                _ => $"状態値 {text}" };
        if (field == "OrId" || field == "RegisteredOrderId" || field == "HaId")
            return int.TryParse(text, out var id) ? $"{(field == "HaId" ? "PO" : "ORD")}-{id:000000}" : "未記録";
        if ((field.EndsWith("Date") || field == "EmHiredate") && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var date))
            return date.ToString("yyyy/MM/dd");
        if (field == "UpdatedAt" && DateTimeOffset.TryParse(text, out var time))
            return time.ToOffset(OrderHistoryService.JapanOffset).ToString("yyyy/MM/dd HH:mm:ss");
        if ((field.Contains("Price") || field.EndsWith("Quantity") || field.EndsWith("Stock")) && decimal.TryParse(text, CultureInfo.InvariantCulture, out var number))
            return field.Contains("Price") ? number.ToString("C0", CultureInfo.GetCultureInfo("ja-JP")) : number.ToString("N0");
        return text;
    }
}
