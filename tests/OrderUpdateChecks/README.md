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

在庫管理との共通化で抽出したページ操作・選択解除スタイル・操作メニューをDBなしで確認する場合:

```powershell
dotnet run --project tests/OrderUpdateChecks -p:UseAppHost=false -- --common-list-ui-only
```

## 在庫との出力・印刷共通化の検証

`--inventory-export-only` はDBなしで共通ダイアログ、範囲、7形式、プレビュー、棚卸ページ、選択保持、キャンセル・失敗・原子的保存を確認します。`--export-only` は受注の既存設定・形式・通知を回帰確認します。

```powershell
dotnet run --project tests/OrderUpdateChecks -p:UseAppHost=false -- --inventory-export-only build_verify/inventory-export-preview
dotnet run --project tests/OrderUpdateChecks -p:UseAppHost=false -- --export-only build_verify/order-export-regression
```

`--inventory-export-live` は現在の接続先を読み取り、管理者で全対応形式のファイルを出力します。`--inventory-ui-live` は実際の保存コマンドを共通UIから通して検証し、保存先選択だけをテスト用フォルダーに置き換えます。開発DBでのみ使用し、DBへの書き込みはありません。`--inventory-print-driver` は既存の `PdfDriverCheck` をリンクしてMicrosoft Print to PDFへ3帳票を出力します。物理プリンターや既定プリンター設定は変更しません。

実行中のアプリがbinをロックしている場合は、AGENTS.mdどおり別のOutDirとUseAppHost=falseを指定してビルドし、その出力内のテストDLLを実行してください。

在庫の共通選択だけを検証する場合は `--inventory-selection-only` を指定します。合成データで選択と行表示、全選択・中間状態・解除、キー操作、検索・ページ・並べ替え・再読込時の選択範囲、非表示ボタンの対象判定、狭い幅とXAMLバインディングを確認します。DBへの接続・書き込みはありません。並行ビルドとの競合時は `-p:IntermediateOutputPath=obj/selection-pilot/` を付けます。

他画面への共通選択展開は `--all-management-selection-only` でDBなしに検証します。実際の商品・顧客・社員・売上・発注・入庫・出庫・入荷・出荷Viewと、受注の実ViewModelを使い、単一・Ctrl・Shift・Ctrl+Shift・ドラッグ・チェック双方向同期・見出し3状態・Ctrl+A・Esc・共通解除と件数を確認します。商品／顧客／受注のページ横断保持、社員本人の除外、単一対象コマンドの複数選択時の無効化、発注下書きのIDと再読込も確認します。選択中の描画画像は `build_verify/order-update-preview/selection-*-selected.png` に保存します。

履歴管理は実際の操作履歴・非表示データのグリッドを親画面から切り離してテスト用コンテナーに配置するため、DB読込を起動しません。共通入力のほか、復元不可行の除外とタイムラインの単一選択制限、再読込解除を確認します。在庫の端スクロールはネイティブソート後の表示順でも検証します。

共通選択ツールバーでは未選択の非表示クリック、画面固有のインライン案内、有効な選択での案内解除、DataGrid上端の不変、900pxでの長い検証文、赤枠ボタン、権限喪失時の無効化と直接イベント経由の拒否を確認します。売上・社員の単一対象制限、入庫の確定済み選択から確定を実行できないこと、出庫・入荷・出荷の不明状態拒否も検証します。受注は実画面の初期データ読込を抑止してテスト用データを設定します。注文は既存の `--skip-database`、在庫は `--inventory-selection-only` にも位置不変の検証があります。

確定ボタンの共通化後は、非表示→確定の並び、紺色・白文字・単純チェック、未選択の確定案内、操作間の警告置換、警告アイコン、条件変更での即時解除、権限と処理中の直接イベント拒否・処理後の復帰も確認します。出庫・入荷・出荷は既存の個別確定へ進む入口のため、複数対象の実行は行わず1件ずつの案内を確認します。保存・在庫更新を伴うDB統合試験は別途実行する範囲です。

`--inventory-selection-only` はWPFの行クリック、Ctrl／Shift／Ctrl+Shift、チェック、ヘッダー、Ctrl+A／Esc、ドラッグ範囲、端スクロールと安定IDでの行差し替えも確認します。入力はテストウィンドウのWPFイベントとコントロールに限定し、ドラッグのセル横断にはWPF自身の内部セル入力ルーチンを使用します。物理カーソルの移動やグローバル入力は行わず、ハードウェアのマウス操作試験とは区別します。
