# 履歴管理の安全なUIチェック

Windows / .NET 8 以降で、リポジトリ直下から実行します。

```powershell
dotnet run --project tests/HistoryManagementChecks -p:UseAppHost=false
```

標準実行はDBを開かず、権限別のフィルター候補、履歴タブ、非表示データの選択、復元確認・キャンセル、既存の履歴アイコン・通知バッジ、読み取り専用グリッドを確認します。履歴管理に絞って実行するには `-- --workspace-only` を付けます。

一括非表示・復元、ロールバック、業務状態の維持、権限、同時復元、共通監査テーブルの有無、2,105件の検索とCSV出力を検証専用LocalDBで確認できます。ランダムな名前のDBを作成し、検証終了時に削除します。

```powershell
dotnet run --project tests/HistoryManagementChecks -p:UseAppHost=false -- --workspace-only --visibility-isolated
```

初期化済みの `SalesManagement` LocalDB で読み取り専用の確認もできます。

```powershell
dotnet run --project tests/HistoryManagementChecks -p:UseAppHost=false -- --read-only-localdb
```

このオプションは既存の有効な管理者・営業アカウントと保存済みの監査データを使います。検索・期間・ページ順序・対象別タイムライン・完了取引と権限制限を確認します。初期化、シード、移行、データ変更は行いません。

`--render-preview` を併用すると、対象名や担当者などを検証用の文字列に置き換えた画面画像を `build_verify/history-management-preview.png` と `build_verify/history-management-filters-preview.png` に出力します。
