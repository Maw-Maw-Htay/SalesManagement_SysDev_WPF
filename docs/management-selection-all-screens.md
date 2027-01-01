# 全管理画面への共通選択適用

> この文書は行選択の展開時点の記録です。その後のツールバー・インライン検証・不足する非表示ボタンの統一は [選択ツールバー・非表示統一](management-selection-toolbar.md) を参照してください。以下の「新しい非表示ボタンなし」「未選択時は無効」は当時の仕様です。

在庫先行適用後の「implement also other management」という指示に基づき、他の管理一覧へ展開した。注文管理の元実装と既存の共通部品を確認し、業務コマンドと選択UIを分離した。担当者から別途承認を取得したという意味ではない。先行適用の経緯は [在庫先行適用記録](management-selection-rollout.md) を参照。

## 再利用・共通化

| 部品 | 内容 |
|---|---|
| `Presentation/ManagementPageSelection.cs` | 注文管理から抽出済みの安定IDによる選択、対象可否、ページ選択、件数、中間状態を再利用 |
| `Presentation/ManagementGridSelection.cs` | 注文管理由来のExtended / FullRow、Ctrl / Shift、チェック同期、キー、ドラッグ端スクロールを再利用。Escに画面全体の既存解除を渡せるようにし、端スクロールの範囲は実際の表示順を使う |
| `Presentation/ManagementSelectionPresenter.cs` | 今回追加した画面アダプター。既存選択フラグまたは表示専用ID集合と共通部品を接続し、行・見出しチェック、共通件数・解除を提供。業務操作を持たない |
| `Views/Shared/ManagementSelectionSummary.xaml` / `.xaml.cs` | 一覧タイトル横の件数・解除を再利用 |
| `Resources/ManagementSelection.xaml`、`OrderList.xaml`、`OrderManagement.xaml` | 既存チェックとボタン、選択色 `#DBEAFE`、余白、文字サイズを再利用。行の共通基底を抽出し、フラグを持たない行にもネイティブ選択色を適用 |

単一・Ctrl・Shift・Ctrl+Shiftの通常操作とドラッグはWPF自身の選択処理を使う。選択対象は行番号ではなくレコードID、下書きGUID、履歴の管理種別・記録元を含むキーで照合する。ヘッダーチェックの中間状態からの操作はページ選択とし、チェックと行表示を双方向に同期する。

## 対象と維持する業務操作

| 管理画面 | 選択と既存操作 |
|---|---|
| 注文 | 抽出済みの共通部品を継続使用。コマンド・未選択時の案内・ページ仕様を維持 |
| 在庫 | 先行適用済み。現在ページの選択と既存の「選択を非表示」のみ。更新・一括数量調整なし |
| 商品・顧客 | 既存フラグと全ページ保持を使用。既存の選択非表示だけを維持 |
| 社員 | 既存の自己アカウント除外・権限とページ単位の選択。非表示は従来どおり1件ずつ |
| 売上 | 複数行を選択可能。非表示は1件選択時のみ有効にし、既存の理由・結果表示を維持 |
| 発注 | 正式発注の既存一括確定・非表示を維持。印刷は1件選択時のみ。初期タブは未確定。下書き選択もGUIDで同期し、既存の編集・削除制限を維持 |
| 入庫 | 選択が1件だけの場合に既存の入庫選択へ接続。既存の単一入庫確定を維持 |
| 出庫・入荷・出荷 | 共通選択を追加。既存の行操作だけを維持し、一括確定・非表示等を追加しない |
| 受注 | 既存のページ横断選択辞書、下書きキーと業務コマンドを再利用。SQL検索・ページング・出力の選択対象を変更しない |
| 履歴 | 操作履歴と非表示データの両一覧に共通処理を適用。タイムラインは1件選択時のみ。復元可否・権限と既存復元確認・理由入力・結果通知を維持 |

Ctrl+Aと見出しチェックは現在ページだけが対象。商品・顧客・受注のページ横断選択は維持し、見出し解除は現在ページだけ、Escとタイトル横の解除は画面全体の既存解除を呼ぶ。検索・条件・ソート・ページ・再読込時の保持／解除は各画面の既存仕様に従う。表示専用の選択は一覧再取得・ページ変更で解除し、同じページのネイティブソートではIDを維持する。

## 変更ファイル

`SalesManagement_SysDev/` 配下:

- 共通: `Presentation/ManagementSelectionPresenter.cs`、`ManagementGridSelection.cs`、`Resources/OrderList.xaml`。
- 各画面: `Views/Products/ProductManagementView.xaml(.cs)`、`Views/Customers/CustomerManagementView.xaml(.cs)`、`Views/Employees/EmployeeManagementView.xaml(.cs)`、`Views/Sales/SalesManagementView.xaml(.cs)`、`Views/Purchasing/PurchaseOrderManagementView.xaml(.cs)`。
- 物流画面: `Views/Warehouse/WarehouseMovementManagementView.xaml(.cs)`、`Views/Outbound/OutboundManagementView.xaml(.cs)`、`Views/Arrival/ArrivalManagementView.xaml(.cs)`、`Views/Shipping/ShipmentManagementView.xaml(.cs)`。
- 受注: `Views/Orders/F_OrderManagement.xaml(.cs)`、`Views/Orders/OrderManagementWindows.cs`、`ViewModels/Orders/OrderWorkspaceViewModel.cs`。旧ダブルクリックと行上のパン入力を共通選択と競合させない。
- 履歴: `Views/History/HistoryManagementView.xaml(.cs)`、`Views/History/HiddenDataPanel.xaml(.cs)`。非表示データ側の独自同期・キー・ポインター処理を削除し共通部品へ委譲。
- ViewModel: `ViewModels/Sales/SalesManagementViewModel.cs`、`ViewModels/Purchasing/PurchaseOrderManagementViewModel.cs`。単一業務操作の対象と選択件数を分離し、既存一括ボタンの対象可否を通知。
- テスト用読込差替え: 売上に加え `ViewModels/Arrival/ArrivalManagementViewModel.cs`、`ViewModels/Shipping/ShipmentManagementViewModel.cs`。公開コンストラクターは従来サービスを継続使用。
- 説明: `README.md`。ルートの `SPEC.md` と本書、先行適用記録、テストREADMEも更新。

テスト: `tests/OrderUpdateChecks/AllManagementSelectionChecks.cs`、`InventoryPointerSelectionChecks.cs`、`Program.cs`、`README.md`。既存の顧客・社員・発注・履歴テストは削除済みタブ、無選択時のボタン、共通チェック列に期待値を合わせた。入出庫UIテストはDispatcher同期コンテキストを設定し、画面の非同期読込後もUIスレッドで検証する。

DBスキーマや業務サービスの変更はない。既存作業ツリーに含まれていた在庫・出力・履歴サービス等の変更は、本展開の新規変更として扱わない。

## 検証

合成データと画面内のWPF入力を使用し、既存DBへ接続・書込せずに選択と回帰を確認する。履歴のグリッドは実画面からテスト用コンテナーに移し、親画面のDB読込を起動しない。物理カーソル移動やグローバルキー送信は行わない。

```powershell
dotnet build SalesManagement_SysDev.sln --no-restore -m:1 -v:minimal -p:OutDir=build_verify/selection-rollout/ -p:UseAppHost=false -p:IntermediateOutputPath=obj/selection-rollout/
dotnet build tests/OrderUpdateChecks/OrderUpdateChecks.csproj --no-restore -m:1 -v:minimal -p:UseAppHost=false -p:IntermediateOutputPath=obj/selection-rollout/
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --all-management-selection-only
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --inventory-selection-only
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --skip-database
```

結果と描画画像は `build_verify/selection-rollout`、`build_verify/order-update-preview` に保存する。DB統合試験とハードウェアのマウスによる通し試験は今回の自動試験には含まない。

### テスト結果

ソリューションの検証用出力先でのビルドは警告0・エラー0で成功した。`git diff --check` も成功した。実行中のアプリの出力先は使用していない。

| 検証 | 成功項目数 |
|---|---:|
| 全管理共通選択（`--all-management-selection-only`） | 222 |
| 在庫選択（`--inventory-selection-only`） | 56 |
| 注文・受注・シェル回帰（`--skip-database`） | 377 |
| 受注共通一覧UI | 18 |
| 在庫出力回帰 | 52 |
| 商品 | 182 |
| 顧客 | 47 |
| 社員 | 48 |
| 売上 | 35 |
| 発注 | 127 |
| 入出庫 | 56 |
| 入荷 | 47 |
| 出荷 | 44 |
| 履歴 | 173 |

選択の自動試験では単一・Ctrl・Shift・Ctrl+Shift・ドラッグ、チェックとグリッドの双方向同期、3状態見出し、Ctrl+A／Esc、解除、既存のページ横断保持とページだけの解除、検索・再読込、下書きID、自己アカウント除外、単一操作の制限、復元不可行、端スクロールとソート後の表示順を確認した。共通選択・在庫・注文／受注・共通一覧・出力のバインディングエラーは0件。商品・売上等の選択中描画で、色・チェック・タイトル横の件数と解除・右側の操作・単一操作の無効表示も確認した。
