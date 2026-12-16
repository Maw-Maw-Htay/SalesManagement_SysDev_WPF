# 受注管理・受注登録の検証

受注更新だけを検証する場合は `--update-only` を指定します。`--update-only --skip-database` は既存受注の読み込み、変更検出、数量・税・合計、明細検索、削除と復元、未保存確認、二重保存防止、保存失敗時の入力保持と画面レイアウトを検証します。DB検証では固有名の一時DBでID保持、権限・営業所、保存済みの金額、同時更新、監査保存失敗時のロールバック、詳細→更新→保存→最新詳細・一覧の実際の画面フローを確認します。更新は受注登録を呼び出さず、既存の `SalesManagement` に保存しません。

Windows / .NET 8以降 / SQL Server LocalDB 15.0 が必要です。追加のテストフレームワークは使用しません。

リポジトリ直下で実行します。

```powershell
dotnet run --project tests/OrderUpdateChecks -p:UseAppHost=false
```

UI・入力状態だけを検証する場合:

```powershell
dotnet run --project tests/OrderUpdateChecks -p:UseAppHost=false -- --skip-database
```

下書きの保存・再編集・登録・削除と受注一覧に絞って検証する場合は `--draft-only` を指定します。

ウィンドウやデータベースを開かず、下書きの選択状態を確認する場合は `--draft-selection-only` を指定します。

既存インスタンスを利用できない場合、専用の一時インスタンスを使用できます。既存の `MSSQLLocalDB` を初期化・変更する必要はありません。

```powershell
$orderUpdateInstance = 'CodexOrderUpdateChecks_' + [Guid]::NewGuid().ToString('N').Substring(0,8)
try {
    SqlLocalDB create $orderUpdateInstance 15.0 -s
    $env:ORDER_UPDATE_TEST_SERVER = '(LocalDB)\' + $orderUpdateInstance
    dotnet run --project tests/OrderUpdateChecks -p:UseAppHost=false
} finally {
    Remove-Item Env:ORDER_UPDATE_TEST_SERVER -ErrorAction SilentlyContinue
    SqlLocalDB stop $orderUpdateInstance -k
    SqlLocalDB delete $orderUpdateInstance
}
```

テスト用DBは `SalesManagement_OrderUpdateChecks_` に毎回固有のIDを付けて作成し、最後に削除します。既存の `SalesManagement` データは変更しません。SQLエラー時のロールバックは、テスト用DB内の監査テーブルに一時的なエラー発生トリガーを作って検証します。

下書きは別の `SalesManagement_OrderDraftChecks_` テストDBで検証します。既存スキーマへのテーブル追加、未完成の入力の再表示、社員・営業所の参照制限、同時編集、登録時のロールバックと重複防止を確認します。受注管理から下書きを開く操作と、保存失敗・成功時のサイドバー遷移も WPF を起動して確認します。

受注一覧も一時DBを使用して検証します。「すべて」と「下書き」の分離、タブ件数、下書きの保存・再編集・登録・削除による件数更新、検索・並べ替え・ページ移動、商品数・税込額・担当者・営業所、権限、確定と非表示、CSV取込、全ページの印刷プレビューを確認します。1280×720、1366×768、1920×1080の受注一覧画像は検証出力先に保存します。

受注一覧の保存では、状態タブ・営業所・下書き所有者を照合し、未選択時の全ページ出力とページをまたぐチェック行の出力を検証します。`--export-only` は DB に接続せずに PDF・Excel・CSV、キャンセル、上書きとロックを検証します。`--export-only --benchmark` では各形式で合成データ 30,000 行の書き出し時間、ファイルサイズ、サンプルしたマネージドヒープ使用量と UI スレッドのタイマー発火数を記録します。

行操作メニューは、1ページの全行で選択した行にひも付くこと、スクロールや並べ替えで閉じること、表示位置、状態ごとの項目、確定の無効表示、一括操作のボタン状態を確認します。実際のマウスやキーボードで確認する場合は `--draft-only --interactive-order-menu` を指定します。テストデータの受注管理画面を閉じると、一時DBを削除します。

受注登録では、メーカーと文字検索の組み合わせ、キーボードでの商品選択、メーカー切替時の選択と明細の扱い、商品候補・詳細のメーカー表示を確認します。在庫未登録・在庫0・在庫不足・在庫ありの行表示、長い商品名と数量・金額欄の配置も検証します。

1920×1080、1600×900、1366×768、1280×720の各100%・125%・150%について、タスクバー相当領域を差し引いた配置計算と、そのWPF単位でのレイアウトを検証します。実機のディスプレイ設定は変更しません。描画画像は `build_verify/order-update-preview` に出力します。

受注登録の数量入力について、直接入力・＋／−操作・Enter不要の即時計算・不正値保持と保存禁止・単価の参照専用・商品追加後のリセットを検証します。


特定の検証だけを行う場合は、`--layout-only --skip-database`、`--preview-only --skip-database`、または`--database-only`を指定できます。後者は固有名の一時テストDBだけを作成・削除します。既存のSalesManagementに対して保存テストを実行しません。
