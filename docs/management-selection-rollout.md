# 管理画面の共通選択：在庫先行適用と展開対象

## 基準と今回の範囲

> この文書は在庫先行適用時の記録です。その後の利用者の「implement also other management」の指示に基づき他の業務管理画面にも適用しました。現在の範囲・変更ファイル・検証結果は [全管理画面への共通選択適用](management-selection-all-screens.md) を参照してください。以下の未適用・調整待ちという記述は先行適用時点の状態です。

注文管理の `OrderManagementView.Selection.cs`、`ChumonManagementViewModel` と既存リソースを先に確認した。共通の行・セル・チェックボックス表示は存在するが、選択状態の集計とグリッドの操作処理は注文画面内に閉じていた。

まず在庫管理へ適用して画面テストを通した後、重複を残さないために注文管理の元処理を同じ部品へ委譲した。注文管理の業務ボタン条件、確認・非表示処理、ページングと検索の仕様は変更しない。受注管理の全ページ選択には手を加えない。

今回の在庫選択は、従来のページ横断保持から注文管理と同じ現在ページ単位に変更する。ユーザーの今回の指示を現在要件として `SPEC.md`、README、出力テストを合わせた。出力サービスや在庫更新サービスの仕様変更はない。

## 共通部品

| 部品 | 責務 |
|---|---|
| `Presentation/ManagementPageSelection.cs` | 安定したIDによる現在ページ内の選択適用、対象可否、全選択、全解除、中間状態、件数。業務操作を持たない |
| `Presentation/ManagementGridSelection.cs` | 注文管理から移した行とチェックの同期、Ctrl/Shiftによるネイティブ選択、Ctrl+A、Space、Esc、Enter、ドラッグと端スクロール、操作ボタンクリックの選択非干渉 |
| `Resources/ManagementSelection.xaml` | 注文管理から移した解除・非表示ボタンと選択件数の表示。既存の `OrderBulkButton`、`OrderTableSelected` 等を参照 |
| `Views/Shared/ManagementSelectionSummary.xaml` / `.xaml.cs` | 一覧タイトル横の選択件数と解除。各画面の `HasSelection`、`SelectionText`、`ClearSelectionCommand` を使用 |

`OrderManagement.xaml` のチェックボックス、`OrderList.xaml` の `ManagementListGrid` / `OrderTableRow` / `OrderTableCell`、既存の `ResponsiveToolbarGrid` を再利用する。在庫の一括操作は既存の `InventoryVisibilityFlow` → `F_OrderHide` / `VisibilityChangeViewModel` → `InventoryService.Hide` だけで、理由検証・結果表示・権限と監査を保つ。

在庫行DTOの `GetHashCode` は在庫・商品IDで安定させた。変更可能な選択フラグやイベント購読をハッシュに含めると、WPFの選択インデックスが行を解除できなくなるためである。recordの比較条件やDBスキーマは変更していない。

## 在庫の変更ファイル

- `Views/Inventory/InventoryManagementView.xaml` / `.xaml.cs`
- `ViewModels/Inventory/InventoryManagementViewModel.cs`
- `Services/Inventory/InventoryService.cs` のDTOハッシュのみ
- `tests/OrderUpdateChecks/InventorySelectionChecks.cs` / `Program.cs` / `InventoryExportChecks.cs`
- `tests/OrderUpdateChecks/ExtendedSearchFilterChecks.cs` のメーカー候補フィクスチャ（無関係な候補消失で検索チップ検証が失敗する点を補正）
- `tests/ProductManagementChecks/Program.cs` の在庫選択期待値（商品タブ削除後の古い画面テストも修正）
- `SPEC.md`、`SalesManagement_SysDev/README.md`、在庫UI・出力の説明文書

注文側は `Views/OrderFulfillment/OrderManagementView.Selection.cs` / `.xaml` / `.xaml.cs` と `ViewModels/OrderFulfillment/ChumonManagementViewModel.cs` の同値委譲だけ。受注画面と受注ViewModelへの今回の編集はない。

## 基準画面に残す例外

注文管理の既存実装は、未選択でも一括ボタンを有効にし、押すとインラインの選択案内を出す。今回は「注文管理を影響させない」という要件に従い、そのコマンド条件と案内を維持した。在庫では新しい共通要件どおり対象なしのボタンを無効化した。基準画面自体も無選択時に無効化する変更は、担当者との調整対象であり今回の同値抽出には含めない。

## 他画面への適用前の調整対象

以下は影響調査の結果であり、在庫以外への一括展開が完了したという意味ではない。担当者と選択範囲・既存操作・テストを確認してから適用する。選択可能だからといって新しい一括業務コマンドを追加しない。

| 画面 | 対象ファイル（`SalesManagement_SysDev/` 基準） | 調整事項 |
|---|---|---|
| 商品管理 | `Views/Products/ProductManagementView.xaml` / `.xaml.cs`、`ViewModels/Products/ProductManagementViewModel.cs`、`tests/ProductManagementChecks` | 既存の全ページ選択・再読込保持を維持するアダプターを確認。Ctrl+Aのページ範囲を担当者と調整。既存の選択非表示だけを維持 |
| 顧客管理 | `Views/Customers/CustomerManagementView.xaml` / `.xaml.cs`、`ViewModels/Customers/CustomerManagementViewModel.cs`、`tests/CustomerManagementChecks` | 全ページ保持の既存仕様と顧客の操作権限を確認。Ctrl+Aのページ範囲を調整し、既存の選択非表示だけを維持 |
| 社員管理 | `Views/Employees/EmployeeManagementView.xaml` / `.xaml.cs`、`ViewModels/Employees/EmployeeManagementViewModel.cs`、`tests/EmployeeManagementChecks` | 自分自身・最終管理者等の既存の対象可否を保持。選択非表示以外を追加しない |
| 売上管理 | `Views/Sales/SalesManagementView.xaml` / `.xaml.cs`、`ViewModels/Sales/SalesManagementViewModel.cs`、`tests/SalesManagementChecks` | 現状は単一選択。複数選択UIの導入が複数売上の業務処理追加にならないよう担当者判断が必要 |
| 発注管理 | `Views/Purchasing/PurchaseOrderManagementView.xaml` / `.xaml.cs` / `.Drafts.cs` / `.RowActions.cs`、`ViewModels/Purchasing/PurchaseOrderManagementViewModel.cs`、`tests/PurchaseOrderChecks` | 正式発注の既存確定・非表示だけを維持。下書き削除と登録結果不明の制限は別の既存コマンドのまま |
| 入庫・出庫管理 | `Views/Warehouse/WarehouseMovementManagementView.xaml` / `.xaml.cs`、`Views/Outbound/OutboundManagementView.xaml` / `.xaml.cs`、`ViewModels/Warehouse/WarehouseMovementViewModel.cs`、`tests/WarehouseMovementChecks` | 共通ViewModelを両画面で使用。入庫の既存選択確定と出庫の単一行操作を区別し、承認・在庫更新の手順を変えない |
| 入荷管理 | `Views/Arrival/ArrivalManagementView.xaml` / `.xaml.cs`、`ViewModels/Arrival/ArrivalManagementViewModel.cs`、`tests/ArrivalManagementChecks` | 現状の行操作を確認。未実装の一括確定を追加しない |
| 出荷管理 | `Views/Shipping/ShipmentManagementView.xaml` / `.xaml.cs`、`ViewModels/Shipping/ShipmentManagementViewModel.cs`、`tests/ShipmentManagementChecks` | 現状の行操作を確認。未実装の一括出荷確定を追加しない |
| 履歴管理 | `Views/History/HiddenDataPanel.xaml` / `.xaml.cs`、`tests/HistoryManagementChecks` | 復元対象の選択と読取専用の操作履歴を区別し、監査中の並行作業とも調整する |
| 受注管理 | `Views/Orders/F_OrderManagement.xaml` / `.xaml.cs`、`ViewModels/Orders/OrderWorkspaceViewModel.cs` | 今回は回帰確認のみ。全ページ選択・下書き選択・検索変更解除の既存仕様を維持 |

[担当表](MODULE_OWNERSHIP.md) の担当案は、商品・在庫：堀川、顧客・売上：トゥン、社員：チョー、発注・入庫：秋田、注文・出庫：アン、入荷・出荷：重屋、受注・統合：モォー。これは過去の担当案なので、現在の連絡先と担当継続は確認が必要。

在庫の関連作業チャットへ変更範囲を連絡し、並行編集しないことと、出力テスト・文書の更新が必要な点を確認済み。注文の関連作業チャットへも抽出対象ファイルと回帰項目を連絡した。これらのCodexチャットへの連絡は、人の担当開発者との調整を完了したという意味ではない。他画面の担当者との調整が未完了のため、この段階では適用しない。

## 検証コマンド

並行ビルドと中間ファイルが衝突する場合は `-p:IntermediateOutputPath=obj/selection-pilot/` を付ける。既存の実行中アプリは停止しない。

```powershell
dotnet build SalesManagement_SysDev.sln --no-restore -m:1 -v:minimal -p:OutDir=build_verify/selection-pilot/ -p:UseAppHost=false -p:IntermediateOutputPath=obj/selection-pilot/
dotnet run --project tests/OrderUpdateChecks --no-restore -p:UseAppHost=false -p:IntermediateOutputPath=obj/selection-pilot/ -- --inventory-selection-only
dotnet run --project tests/OrderUpdateChecks --no-build -- --inventory-export-only
dotnet run --project tests/OrderUpdateChecks --no-build -- --skip-database
dotnet run --project tests/OrderUpdateChecks --no-build -- --common-list-ui-only
dotnet run --project tests/ProductManagementChecks --no-restore -p:UseAppHost=false -p:IntermediateOutputPath=obj/selection-pilot/
```

在庫選択テストは合成データで、DBにアクセスせずにチェック・ネイティブ行選択・部分状態・全選択・解除・キー操作・ページング・検索・並べ替え・再読込・権限拒否・ヘッダー表示・XAMLバインディングを検証する。非表示の保存処理自体は既存サービスを変更せず再利用する。

## 検証結果（前回の先行適用時）

- ソリューション：検証用OutDir・IntermediateOutputPath、UseAppHost=falseで成功（警告0、エラー0）。実行中アプリの出力先は使わない。
- 在庫の共通選択：29項目成功。チェック・グリッド同期、選択色、全選択と中間状態、解除、Space/Esc、ページ・条件・再読込解除、同ページ内のソート保持、権限拒否、狭幅、バインディングを確認。
- 在庫出力：52項目成功。選択範囲変更、既存の保存・印刷設定、キャンセル・原子的保存・権限再確認を確認。
- 商品・在庫：182項目成功。既存の非表示確認モデル、失敗対象だけの再試行、承認キャンセル、在庫詳細等を含む。
- 注文・受注・シェル回帰：`--skip-database` で377項目成功。注文の選択・ページ・ソート・行操作と受注の登録・更新・未保存確認を含む。
- 受注共通一覧：18項目成功。既存選択解除、ページ、メニュー位置を確認。
- `git diff --check` 成功。今回の検証ではDB統合試験と実DBの非表示保存は行っていない。

## Explorer形式の選択入力の追加検証

共通部品の `recordId` を必須契約にし、在庫では `ProductId`、注文では `OrderId` を渡す。選択適用・グリッド同期・ドラッグ開始点と終点をIDで照合し、行オブジェクトの差し替えや同じ行番号に別の商品が現れた場合の誤選択を防ぐ。範囲を切り出す位置計算だけは現在の表示順を使う。ページや検索の保持／解除ルールは各ViewModelに残し、この変更では更新しない。

単一・Ctrl・Shift・Ctrl+Shiftの行入力はWPF DataGridの既存のExtended / FullRow実装を使う。独自のクリック範囲アルゴリズムを追加していない。自動スクロール時の既存範囲処理は `ScrollDragAtEdge` にまとめ、開始・対象行のIDを解決してからスクロールと範囲反映を行う。

追加・更新ファイル：

- `Presentation/ManagementPageSelection.cs`、`Presentation/ManagementGridSelection.cs`
- `Views/Inventory/InventoryManagementView.xaml.cs`、`ViewModels/Inventory/InventoryManagementViewModel.cs` のIDアダプター
- `Views/OrderFulfillment/OrderManagementView.Selection.cs`、`ViewModels/OrderFulfillment/ChumonManagementViewModel.cs` のIDアダプター
- `tests/OrderUpdateChecks/InventoryPointerSelectionChecks.cs`、`InventorySelectionChecks.cs`
- `SPEC.md`、`SalesManagement_SysDev/README.md`、本書、テストREADME

入力テストは画面外のテストウィンドウにWPFのルーティング入力を送り、修飾キーはテストUIスレッド内で設定して毎回復元する。チェックにはWPFのAutomationPeerを使う。ドラッグのセル横断はDataGrid自身のセル入力ルーチン、端スクロールは共通処理で検証する。デスクトップのマウス移動・グローバルなキー送信は行わない。この自動試験は物理マウスでの端スクロール操作確認を代替するものではない。

他画面への展開前に、上記担当表の担当者による現在のファイル・選択保持仕様・単一／複数の業務操作条件を確認する。担当者との連絡先・調整は引き続き未完了で、在庫以外へ一括適用したとは報告しない。

### 今回の追加検証結果

- 在庫選択：**55項目成功**。単一・Ctrl・Shift・Ctrl+Shift、正逆の範囲、チェック双方向同期、ヘッダー3状態、Ctrl+A／Esc、ドラッグ、端スクロールの次行選択とページ境界、メニュー・ヘッダー・スクロールバーの誤選択防止、ID差し替えと現在の対象可否を確認。
- 注文・受注・シェル回帰：**377項目成功**（`--skip-database`）。検索・並べ替え・ページ・再読込時の既存ルールと注文／受注画面を確認。
- ソリューション：**警告0、エラー0で成功**。検証用OutDirとIntermediateOutputPath、UseAppHost=falseを使用。
- `git diff --check` 成功。業務コマンド・権限・DBスキーマの変更なし。DB統合試験と物理マウスによる通し試験は未実施。
