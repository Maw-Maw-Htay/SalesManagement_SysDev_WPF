# 在庫管理：受注共通の保存・印刷機能への統合

## 実装内容

在庫管理のファイルメニューを、受注管理と同じボタン・メニュー項目スタイル・アイコン・配置制御で「保存（Excel・PDF・CSV）」「印刷」の2項目にしました。CSV取込や帳票別のメニューはありません。既存の再読込はF5キーで維持しています。

保存と印刷の設定は、既存の `OrderExportDialog.xaml` そのものを使用します。別の在庫用ダイアログXAMLは作成していません。寸法・選択カード・ラジオ・プレビュー・フッターの定義を共用し、ラベル、対象件数、帳票、形式の可否を各モジュールの設定モデルから渡します。

| 設定 | 在庫管理の動作 |
|---|---|
| 初期値 | 現在の検索結果すべて／在庫一覧表／Excel |
| 対象 | 選択した在庫のみ／検索結果全件／すべての在庫。0件の選択は無効 |
| ページ | 全対象を並べ替えた順で取得。表示中ページだけに限定しない |
| 選択 | 注文管理と同じ現在ページ内のチェック選択を使用し、保存時に対象を再検証 |
| 全在庫 | 検索・数量・メーカー・状態条件を解除し、並び順と権限は維持 |
| 除外 | 非表示・無効商品、未登録・重複・不正な在庫。未登録を0として扱わない |
| プレビュー | 範囲・形式・帳票変更時に実件数で即時更新。不足品は範囲適用後に抽出 |
| 0件 | 保存不可。検索結果が0件でも設定画面を開いて全在庫へ変更可能 |
| 保存 | ネイティブ保存先選択後に最新の対象を再取得し、確定前にもログイン権限を確認 |
| 選択消失 | 0件なら保存を停止。検索結果全件へ勝手に範囲を拡大しない |
| 操作 | 準備中・出力中の二重実行を防止。キャンセル時に成功通知を出さない |
| 完了 | 受注と共通の通知でファイル・保存先を開く／閉じる。画面自体は閉じない |

## 帳票

| 帳票 | Excel | PDF | CSV | 内容 |
|---|---|---|---|---|
| 在庫一覧表 | ○ | ○ | ○ | 商品コード・商品名・カテゴリ・メーカー・現在庫・安全在庫・未入庫・発注方式・状態・最終更新日時 |
| 実地棚卸表 | — | ○ | — | 商品コード・商品名・型番・システム在庫を取得。実在庫・差異・備考は空欄 |
| 在庫不足リスト | ○ | ○ | ○ | 商品コード・商品名・メーカー・現在庫・安全在庫・不足・未入庫・補充・状態 |

実地棚卸表を選ぶとPDFに切り替え、Excel・CSVを無効にします。ほかの帳票では形式の選択を再び有効にします。出力サービス側でも未対応の組み合わせを拒否します。棚卸日・担当者・確認者は空欄で、A4横・十分な行高・各ページの見出し・ページ番号を使用し、行を途中で分割しません。

不足数量は `Math.Max(0, 安全在庫 - 現在庫)` とし、補充数量とは別列です。補充数量には保存済みの定量発注 `OrderQuantity` だけを使用します。定期発注の目標在庫から数量を推定せず、発注も作成しません。

CSVはUTF-8 BOM付きで、既存の数式対策・引用符・改行処理を共用します。Excelは既存の書式、数値セル、文字列セル、先頭行固定、フィルター、パッケージ生成を使用します。ファイル名は帳票名＋作成日時です。

## 共通化の範囲と受注管理への影響

変更前に受注実装を確認し、受注専用のラベル、データ取得、帳票定義と、共通化できるUI・ファイル処理を分離しました。受注の既存APIと初期値を維持し、受注のクエリ・税計算・内容の意味・保存先履歴は変更していません。

| 再利用・抽出 | 内容 |
|---|---|
| `OrderExportDialog` | 既存XAMLを直接共用。設定モデルのラベルと機能可否へバインド。受注側の表示値は従来どおり |
| `ManagementExportSettings` | 保存範囲・形式・3つの内容選択・プレビューの共通契約。受注／在庫の設定モデルが各内容を定義 |
| `ManagementWorkbook` | 受注からセル出力・文字エスケープ・パッケージ・書式・ヘッダー生成を移動。受注のストリーミングと2シート出力は維持 |
| `ManagementExportFiles` | 保存先ダイアログ、拡張子・パス検証、CSV、例外表示、ファイルを開く処理、キャンセル対応の原子的置換を共用 |
| `ManagementExportFeedback`／`ManagementExportStatus` | 受注の進捗・成功／失敗通知を移動して両画面で使用。ファイル・保存先・閉じる・キャンセルの操作を維持 |
| `ManagementTableReport` | 汎用のページ配置モデル。帳票名・列・行・余白・記入欄・最小行高を受け取り、同じ配置からWPFとPDFを生成 |
| `PdfDocumentWriter`／`OrderPdfText` | 既存のPDF構造・TrueTypeサブセット埋め込み・日本語Unicode対応をそのまま利用 |
| `OrderListPrintPreviewWindow` | 既存プレビュー・プリンター選択・A4横設定・余白変更時の再確認を利用。汎用ドキュメント供給の入口を追加 |
| 共通リソース・メニュー | `OrderManagement.xaml`、既存のメニュースタイル、`ManagementMenuController`、既存のアイコンを利用 |

受注の既存内部列挙名とメソッドを互換用に残し、共通処理へ転送しています。受注ダイアログの初期対象、CSVでの一覧／明細と結合制約、Excel2シート、PDF2部構成、通知、プリンターの既存動作は回帰確認しました。在庫固有の列・抽出・数量の意味は共通レンダラーや受注の業務クエリに埋め込んでいません。

## 在庫固有の処理

- `InventoryReports`：既存 `InventoryService.ReadPageAsync` で検索・状態・全件ソート・有効残高を取得し、選択・全在庫の範囲と3帳票を定義。
- `InventoryReportActor`：既存 `WarehouseActorResolver` とログイン状態で認可を再確認。管理者・物流を対象にし、営業は拒否。
- `InventoryExportSettings`：在庫用ラベル・実件数・形式制約・プレビュー。初期対象は受注側と独立して検索結果を使用。
- `InventoryManagementView.Reports`：共通ダイアログ・保存・進捗・印刷への画面フロー。対象消失・権限変更・キャンセルを確認してから処理。
- 未入庫数量は既存 `PurchaseOrderService.ReadOutstandingPurchaseQuantitiesAsync` を使用。物流の自営業所の発注範囲を維持。

`T_Stock` は商品単位であり、営業所・倉庫キーはありません。拠点別の在庫残高として表示せず、その旨を帳票へ明記します。現行の在庫計算・増減タイミング・調整承認・非表示／復元は変更していません。

## 実データ・無更新の確認

開発LocalDBの実データで、一覧・棚卸43件、不足13件を出力しました。現在の在庫状態は正常30／不足10／在庫切れ3です。全ページの登録済み残高が対象で、非表示・未登録を出力しません。

サンプル7形式の作成と、実際の保存コマンド→再取得→Excel→共通完了通知の通し操作の前後で、開発DBの全31テーブルの件数・内容の指紋が一致しました。在庫、商品、取引、移動履歴、通常の操作監査への書き込みはありません。スキーマ変更・自動初期化・CSV取込・在庫登録は行っていません。

## 画面画像

次の画像は実開発データを使用した在庫ビュー単体の検証ホストです。受注と同じXAMLをそのまま描画しています。

![在庫ファイルメニュー](artifacts/inventory-reports/inventory-live-file-menu.png)
![在庫保存ダイアログ](artifacts/inventory-reports/inventory-live-export-dialog.png)
![実地棚卸表のPDF制約](artifacts/inventory-reports/inventory-live-count-dialog.png)
![在庫不足リストの実件数プレビュー](artifacts/inventory-reports/inventory-live-shortage-dialog.png)
![保存完了通知](artifacts/inventory-reports/inventory-live-export-success.png)

次の棚卸ページは改ページ検証用の合成130商品です。サンプル値はテスト内だけで、アプリやDBへ追加していません。

![棚卸用の記入スペースとページ番号](artifacts/inventory-reports/inventory-count-page.png)

## サンプル出力

以下は開発DBの実データから作成しました。在庫一覧・実地棚卸43件、不足リスト13件です。一覧PDFは3ページ、棚卸PDFは4ページ、不足PDFは1ページで、日本語Unicodeテキストも確認しています。

- [在庫一覧表_20261231_004602.csv](artifacts/inventory-reports/reports/在庫一覧表_20261231_004602.csv)
- [在庫一覧表_20261231_004602.pdf](artifacts/inventory-reports/reports/在庫一覧表_20261231_004602.pdf)
- [在庫一覧表_20261231_004602.xlsx](artifacts/inventory-reports/reports/在庫一覧表_20261231_004602.xlsx)
- [在庫不足リスト_20261231_004602.csv](artifacts/inventory-reports/reports/在庫不足リスト_20261231_004602.csv)
- [在庫不足リスト_20261231_004602.pdf](artifacts/inventory-reports/reports/在庫不足リスト_20261231_004602.pdf)
- [在庫不足リスト_20261231_004602.xlsx](artifacts/inventory-reports/reports/在庫不足リスト_20261231_004602.xlsx)
- [実地棚卸表_20261231_004602.pdf](artifacts/inventory-reports/reports/実地棚卸表_20261231_004602.pdf)

Windows仮想プリンターの印刷結果は `artifacts/inventory-reports/printed/` にあります。紙のプリンターや既定プリンターは変更していません。

## ビルド・回帰確認

| 検証 | 結果 |
|---|---|
| ソリューション | 警告0・エラー0。実行中アプリの出力ロックを避け別OutDirとUseAppHost=falseで検証 |
| 在庫出力UI・形式・範囲・取消 | 51項目成功。3範囲、7組み合わせ、非対応形式、実件数、ページ保持、入力ヒットテスト、空対象、選択消失、保存先取消、取得失敗、原子的置換、権限失効を確認 |
| 商品・在庫の既存画面 | 183項目成功。詳細・承認入力・状態・選択・ソート・ページ・メーカー候補／即時絞り込みを確認 |
| 業務・在庫出力の隔離DB | 149項目成功。対象範囲、隠蔽・未登録除外、全対象の順序、発注設定、営業所別未入庫、権限、取消、無更新を確認 |
| 実開発データ7サンプル | 7ファイル生成成功＋実件数・バインディングを確認（9検証） |
| 実データの保存コマンド | 6検証成功。対象再取得、ファイル作成、画面維持、共通通知、通知を閉じる操作 |
| 受注の保存 | 29項目成功。設定・対象・一覧／明細／結合・CSV／Excel／PDF・進捗・通知・既存ファイル保護 |
| 受注の印刷 | 0／1／10／102件、4／6ページ、余白、全件順序と既存Windows PDF印刷が成功 |
| 在庫のWindows印刷 | 3帳票がMicrosoft Print to PDFで成功。共通のページと検証済みチケットをXPS経路へ渡して確認 |
| 日本語PDF | 埋め込みTrueType／Unicodeマップ、実サンプルの列名・繰り返し見出し・ページ数を確認 |
| DB・差分 | 開発DBの全テーブルの前後照合一致。git diff --check成功 |

ログはリポジトリ直下の `build_verify_inventory-report-*.log` と `build_verify_inventory-export-ui.log`、DB照合・PDF確認は `build_verify/inventory-report-audit/` に保存しています。

## 今回の変更ファイル

既存の作業ツリーには前回までの在庫UI・サンプル補正・メーカー改善も残っています。以下は今回の帳票対応で変更／追加した範囲です。

- 共通基盤追加：`Presentation/ManagementExportSettings.cs`、`ManagementExportFiles.cs`、`ManagementWorkbook.cs`、`ManagementTableReport.cs`、`ManagementExportFeedback.cs`、`Views/Shared/ManagementExportStatus.xaml`／`.xaml.cs`
- 共通化の既存適用：`OrderExportDialog.xaml`／`.xaml.cs`、`Presentation/OrderExportSettingsViewModel.cs`、`OrderExportService.cs`、`OrderExportView.cs`、`OrderExportWorkbook.cs`、`Resources/OrderManagement.xaml`
- 受注側の互換接続：`ViewModels/Orders/OrderWorkspaceViewModel.cs`、`Views/Orders/F_OrderManagement.xaml`／`.xaml.cs`、`Services/Orders/OrderListPrinting.cs`
- 在庫側追加：`Services/Inventory/InventoryReports.cs`、`ViewModels/Inventory/InventoryExportSettings.cs`、`Views/Inventory/InventoryManagementView.Reports.cs`
- 在庫側既存変更：`Services/Inventory/InventoryService.cs`（旧CSV入口も共通帳票へ転送）、`ViewModels/Inventory/InventoryManagementViewModel.cs`、`Views/Inventory/InventoryManagementView.xaml`／`.xaml.cs`
- テスト：`tests/OrderUpdateChecks/InventoryExportChecks.cs`、`Program.cs`、`.csproj`（既存PDFドライバー検証コードをリンク）、`tests/OperationHistoryChecks/InventoryReportQueryChecks.cs`、`Program.cs`、`tests/ProductManagementChecks/Program.cs`
- 文書：`SPEC.md` 4.6への出力要件追記、`SalesManagement_SysDev/README.md`、テストREADME、本報告、`docs/artifacts/inventory-reports/` の画像と出力例

アプリの上記パスはすべて `SalesManagement_SysDev/` 配下です。DBエンティティ・スキーマ・在庫更新サービス・承認処理は変更していません。

## 取得できない項目・残存事項

- 在庫の最終更新日時は現行 `T_Stock` に存在せず、「未記録」です。最新移動日時から補完していません。
- 倉庫・営業所別の残高キーがないため、物理ロケーションは推定しません。
- 定期発注には固定の補充数量がなく、「未設定」です。目標在庫を補充数量へ換算していません。設定テーブル／必要列がなければUIで案内し、帳票でも取得不可を示します。
- 物理プリンター固有の余白・給紙、実機DPI／複数モニター、ネイティブダイアログの手操作は手動受入確認が残ります。仮想PDFドライバーの実印刷は確認済みです。
- 受注の回帰は本機能に関係する保存設定・形式・通知・印刷を対象にしました。以前のセッションで変更前HEADでも再現した受注一覧全体の既知テスト失敗（`OrderListChecks.cs:263`）は今回の対象外です。受注全業務の通し合格とは扱っていません。
- 実行中アプリの既定bin出力がロックされていたため、稼働中のアプリは終了せず別出力先で検証しました。既定起動の画面へ反映する際は、アプリを閉じて通常ビルド・再起動してください。
