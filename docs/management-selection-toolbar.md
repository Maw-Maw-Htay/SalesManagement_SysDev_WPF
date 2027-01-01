# 管理一覧の選択ツールバー・非表示統一

> その後の確定ボタン・共通警告の統一は [確定・非表示ボタンとインライン警告の共通化](management-action-standardization.md) を参照してください。現在は出庫・入荷・出荷にも既存の個別確認へ進む「選択を確定」があります。一括確定は追加していません。

## 対象と事前確認

AGENTS.md、SPEC.md、担当表、注文管理のヘッダー・選択処理、12画面の一覧・個別非表示・サービス・履歴連携を確認した。対象は受注・注文・売上・在庫・発注・入庫・出庫・入荷・出荷・顧客・商品・社員。

現行SPECにあった「未選択時は無効」「入荷・出荷・出庫へ一括操作を追加しない」は、今回の明示的な要件に合わせて更新した。既存の業務サービスを使う非表示だけを追加し、新しい確定・数量更新・復元は追加しない。

| 画面 | 変更前の一覧非表示 | 今回 | 主な維持条件 | 履歴からの復元 |
|---|---|---|---|---|
| 受注 | あり | 共通行・インライン化 | 管理者／営業、許可拠点、正式な表示中受注。全ページ選択を維持 | 既存対応 |
| 注文 | あり | 共通行・確認／結果UIを統一 | 管理者／営業、自営業所範囲、表示中。確定状態・在庫は変更しない | 未対応のまま |
| 売上 | あり | 共通行・確認／結果UIを統一 | 管理者／営業、営業所範囲、表示中。従来どおり1件ずつ | 未対応のまま |
| 在庫 | あり | 共通行・インライン化・完了通知を統一 | 管理者／物流、有効な登録済み残高。現在ページの選択のみ | 既存対応 |
| 発注 | あり | 共通行・確認／結果UIを統一 | 管理者／物流、既存状態・拠点検証。確定済みタブでも既存サービスの非表示を利用可能 | 既存対応 |
| 入庫 | 個別のみ | **「選択を非表示」を追加** | 管理者／物流、自営業所の発注に紐づく入庫。確定は引き続き1件のみ | 既存対応 |
| 出庫 | 個別のみ | **「選択を非表示」を追加** | 管理者／物流、許可された出庫先営業所、既知の状態 | 未対応のまま |
| 入荷 | 個別のみ | **「選択を非表示」を追加** | 管理者／営業、自営業所範囲、既知の状態 | 未対応のまま |
| 出荷 | 個別のみ | **「選択を非表示」を追加** | 管理者／営業、既存の営業所範囲、既知の状態 | 未対応のまま |
| 顧客 | あり | 共通行・確認／結果UIを統一 | 管理者／営業、許可拠点、表示中。全ページ選択を維持 | 既存対応 |
| 商品 | あり | 共通行・確認／結果UIを統一 | 管理者／物流、表示中。未確定受注で使用中の商品をサービスで拒否 | 既存対応 |
| 社員 | あり（「選択社員を非表示」） | 表記を「選択を非表示」に統一、共通行・確認／結果UI | 管理者のみ、1件ずつ。自己アカウント・最後の有効な管理者を拒否 | 未対応のまま |

全12画面に個別非表示の業務サービスがあり、未対応の非表示サービスを新設した画面はない。入出庫・入荷・出荷の確定済みデータは既存サービスが許可する状態に限って選択非表示でき、確定取消・在庫数量・関連取引の変更は行わない。非表示はフラグと理由の更新であり、物理削除は行わない。

## 共通部品

- 新規 `Views/Shared/ManagementSelectionToolbar.xaml` / `.xaml.cs`：固定高さ40、左タイトル、中央選択／解除／検証、右業務操作。操作ボタンは高さ36。長い検証文は省略とツールチップ、ライブ通知に対応する。外部で宣言した名前付き要素をWPFの論理ツリーに保持し、各画面のバインディング・名前参照を維持する。
- 新規 `Views/Shared/ManagementVisibilityFlow.cs`：既存の `F_OrderHide` と `VisibilityChangeViewModel` に各画面の非表示コマンドを渡す共通UI。サービス側の処理を移さず、理由入力、部分失敗、失敗分だけの再試行、成功／失敗件数、`F_OrderNotice` の通知を再利用する。
- 再利用 `ManagementGridSelection`、`ManagementPageSelection`、`ManagementSelectionPresenter`、`ManagementSelectionSummary`：安定ID、単一・Ctrl・Shift・Ctrl+Shift・ドラッグ・チェック・全選択・解除・選択色・ページ保持を維持する。Presenterには画面の業務アダプターへ渡す現在ページの選択行参照だけを追加した。
- 再利用 `Resources/ManagementSelection.xaml`、`OrderBulkButton`：赤枠・赤文字・EyeOff、ホバー／フォーカス／無効状態、件数と解除の寸法。受注の非表示も同じスタイルを使う。

共有UIに業務判定やDBアクセスはない。各画面のコードビハインドが、既存の `BusinessService.HideChumon`、`ProductService.Hide`、`CustomerService.Hide`、`EmployeeService.Hide`、`SalesService.Hide`、`PurchaseOrderService.Hide`、`WarehousingService.Hide`、`OutboundService.Hide`、`ArrivalService.Hide`、`ShipmentService.Hide` 等へ接続する。受注・在庫は既存の共通非表示アダプターを継続使用する。

各サービス内で現在の実行者・拠点・状態を再確認する。1件の更新と既存の履歴記録は従来の同一トランザクションを維持する。共通UIは成功済みIDを再実行せず、他レコードの失敗を継続表示する。非表示後の一覧再読込も各画面に残した。

## インライン検証

権限があり操作可能なときは未選択でも非表示ボタンを押せる。「非表示にする〇〇を選択してください。」を中央に表示し、確認ダイアログやサービス呼出しを開始しない。有効な選択で案内を解除する。

対象外の状態には「選択した〇〇は非表示にできません。状態と操作権限を確認してください。」、一部対象外にはその旨、売上・社員の複数選択には「〇〇は1件ずつ非表示にしてください。」を表示する。権限なし、読込・検索待ち・処理中の可否は従来の判定を使用する。非表示対象の選択件数を業務上の単一対象操作に流用しない。

注文管理の既存の選択案内と発注の `SelectionError` も同じ行へ移した。以前のボタン折返し・警告行追加を削除し、警告の有無で一覧上端が変わらない構成とした。検索入力の項目別検証や静的な操作説明は従来の場所を維持する。

## 変更ファイル

`SalesManagement_SysDev/` 基準:

- `Views/Shared/ManagementSelectionToolbar.xaml` / `.xaml.cs`、`ManagementVisibilityFlow.cs`。
- `Presentation/ManagementSelectionPresenter.cs`、`Resources/ManagementSelection.xaml`。
- `Views/Products/ProductManagementView.xaml` / `.xaml.cs`。
- `Views/Customers/CustomerManagementView.xaml` / `.xaml.cs`。
- `Views/Employees/EmployeeManagementView.xaml` / `.xaml.cs`。
- `Views/Sales/SalesManagementView.xaml` / `.xaml.cs`。
- `Views/Inventory/InventoryManagementView.xaml` / `.xaml.cs`、`InventoryVisibilityFlow.cs`。
- `Views/Purchasing/PurchaseOrderManagementView.xaml` / `.xaml.cs`。
- `Views/Warehouse/WarehouseMovementManagementView.xaml` / `.xaml.cs`。
- `Views/Outbound/OutboundManagementView.xaml` / `.xaml.cs`。
- `Views/Arrival/ArrivalManagementView.xaml` / `.xaml.cs`。
- `Views/Shipping/ShipmentManagementView.xaml` / `.xaml.cs`。
- `Views/OrderFulfillment/OrderManagementView.xaml` / `.xaml.cs`。
- `Views/Orders/F_OrderManagement.xaml` / `.xaml.cs`、`OrderManagementWindows.cs`。
- `ViewModels/Orders/OrderWorkspaceViewModel.cs`：未選択時の非表示コマンドをインライン案内用に許可。確定・削除・復元の条件は変更しない。
- `ViewModels/OrderFulfillment/ChumonManagementViewModel.cs`：既存の注文警告に対象外選択の説明も渡せるようにする。
- `ViewModels/Purchasing/PurchaseOrderManagementViewModel.cs`：未選択クリック用の `CanRequestHide` と、検索待ちに伴うボタン状態の通知を追加。既存の権限・検索待ち・業務対象可否を維持する。

テスト: `tests/OrderUpdateChecks/AllManagementSelectionChecks.cs`、`InventorySelectionChecks.cs`、`ChumonScreenChecks.cs`、`OrderListChecks.cs`、`Program.cs`、`README.md`。`tests/ProductManagementChecks/Program.cs` は未選択非表示の新仕様に期待値を更新。仕様・利用者説明: ルート `SPEC.md`、アプリ `README.md`、本書、前回報告の案内。

DBエンティティ・スキーマ・サービス実装・監査サービスの変更はない。以前から作業ツリーにあった在庫／出力／履歴の変更は、本タスクの変更として扱わない。

## 担当別の共有範囲

[担当表](MODULE_OWNERSHIP.md) は過去の担当案であり、現在の連絡先は記載されていない。今回、連絡先または作業チャットを利用者に問い合わせた。実際の担当者との連絡完了・レビュー承認は主張しない。

| 相談先の担当案 | 共有・レビュー対象 |
|---|---|
| モォー（受注・統合） | 共通Controlの論理ツリー・名前参照、受注の未選択コマンド条件、共通確認画面・監査接続 |
| アン（注文・出庫） | 基準の注文ヘッダーと確認UI、出庫の新しい一覧非表示アダプター |
| 堀川（商品・在庫） | 商品の受注使用制限、在庫の数量不変・現在ページ選択、共通完了通知 |
| トゥン（顧客・売上） | 顧客の営業所範囲とページ横断選択、売上の単一対象制限 |
| チョー（社員） | 自己アカウント・最終管理者・ログイン無効化・単一対象の維持 |
| 秋田（発注・入庫） | 発注の確定済み非表示、入庫の確定対象と非表示対象の分離、在庫数量不変 |
| 重屋（入荷・出荷） | 新しい一覧非表示アダプター、営業所・状態チェック、確定済み非表示でも関連取引を変更しないこと |

## 検証と制限

選択・検証の自動試験は合成データを使い、既存DBへ接続・書込しない。受注実画面はテスト用コンストラクターで初期データ取得を抑止し、実際の共通ツールバーをホストする。WPF入力・AutomationPeerによるチェック・共通端スクロールを使用し、物理カーソルやグローバル入力は操作しない。

ビルドとテストログは `build_verify/toolbar-standardization`、画面画像は `build_verify/order-update-preview/toolbar-*-empty.png` などに保存する。

既存の復元未対応画面に新しい復元は追加していない。DB統合・実データの非表示保存・物理マウスの通し試験と、人の担当者によるレビューは未実施。

### 検証コマンド

```powershell
dotnet build SalesManagement_SysDev.sln --no-restore -m:1 -v:minimal -p:OutDir=build_verify/toolbar-standardization/ -p:UseAppHost=false -p:IntermediateOutputPath=obj/toolbar-standardization/
dotnet build tests/OrderUpdateChecks/OrderUpdateChecks.csproj --no-restore -m:1 -v:minimal -p:UseAppHost=false -p:IntermediateOutputPath=obj/toolbar-standardization/
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --all-management-selection-only
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --inventory-selection-only
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --skip-database
dotnet tests/OrderHideChecks/bin/Debug/net8.0-windows7.0/OrderHideChecks.dll --skip-database
```

`--all-management-selection-only` には単一の検証文だけが表示されること、900pxで長文を表示しても表が移動せず右側ボタンが収まること、権限喪失と直接イベント経由の拒否、発注の検索待ちで即座に無効化することも含む。描画画像で通常幅・900px、選択中、未選択エラーと発注の二重表示解消を確認する。

### 成功した既存テスト

最終ソリューションビルドは警告0・エラー0で成功。`git diff --check` も成功した。実行中のアプリの出力先は使用していない。

| 検証 | 成功項目数 |
|---|---:|
| 共通選択・ツールバー・権限・長文・発注検索待ち | 296 |
| 在庫選択・インライン検証 | 58 |
| 注文・受注・シェル（DB統合を除く） | 378 |
| 受注共通一覧UI | 18 |
| 在庫出力回帰 | 52 |
| 共通非表示ダイアログ・理由・部分失敗・再試行（DB統合を除く） | 253 |
| 商品 | 182 |
| 顧客 | 47 |
| 社員 | 48 |
| 売上 | 35 |
| 発注 | 127 |
| 入出庫 | 56 |
| 入荷 | 47 |
| 出荷 | 44 |
| 履歴 | 173 |

共通選択・在庫・注文／受注・一覧UI・共通非表示・在庫出力のXAMLバインディングエラーは0件。最終ソリューションビルドと追加選択テストの結果は同じログ出力先に保存する。
