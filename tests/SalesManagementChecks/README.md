# 売上管理のチェック

リポジトリ直下から次のコマンドを実行します。

```powershell
dotnet run --project tests/SalesManagementChecks -p:UseAppHost=false
```

検索・日付範囲・金額・表示状態・通貨表示・平均計算、月別集計と0件月、前月比較、3種類のランキング・TOP10・構成比、CSVの引用符・改行・数式対策・UTF-8 BOM、およびロール許可と非表示理由を検証します。チェックは既存 `SalesManagement` LocalDB へ書き込みません。売上一覧・詳細・非表示の実DB統合確認は、実際のLocalDBで利用者権限と既存データを確認してから実施してください。
