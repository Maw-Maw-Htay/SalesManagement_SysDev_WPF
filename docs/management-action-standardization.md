# 確定・非表示ボタンとインライン警告の共通化

AGENTS.md、SPEC.md、注文管理のボタン・警告・選択処理、共通選択ツールバー、7画面の既存確定フローを確認して実装した。確定サービスがない画面に確定機能を追加していない。DBスキーマ、業務サービス、在庫計算、確認ダイアログ内の処理、結果通知、履歴記録は変更していない。

## 適用範囲

| 管理画面 | 一覧の確定動作 | 維持する制限・フロー |
|---|---|---|
| 受注 | 未選択でも許可コンテキストで確定ボタンを押せる。非表示→確定の順、単純チェックへ統一 | 既存の複数受注確認・対象外除外・確定結果通知。下書き・履歴では確定不可 |
| 注文 | 基準画面のスタイルを共通辞書へ抽出。既存の独自警告を共通警告へ委譲 | `ChumonConfirmation.ShowAsync` の既存プレビュー・在庫等の判定・処理を維持 |
| 発注 | 未選択時の確定クリックを許可。ボタン順・紺色・アイコンと警告を統一 | `PurchaseConfirmationFlow.RunAsync` を維持。検索待ち・読込中・処理中・対象コンテキスト外は不可 |
| 入庫 | 未選択時に共通警告。非表示を左、確定を右へ配置 | 従来どおり1件。最新の詳細と選択を再確認し `F_WarehouseMovementConfirm` を使用 |
| 出庫 | 「選択を確定」から既存の個別確定へ進む入口を追加 | 1件のみ。最新詳細と権限・状態・選択IDを再確認して `F_WarehouseMovementConfirm` を使用 |
| 入荷 | 「選択を確定」から既存の個別確定へ進む入口を追加 | 1件のみ。最新詳細と権限・状態・選択IDを再確認して `F_ArrivalConfirm` を使用 |
| 出荷 | 「選択を確定」から既存の個別確定へ進む入口を追加 | 1件のみ。最新詳細と権限・状態・選択IDを再確認して `F_ShipmentConfirm` を使用 |

売上・在庫・商品・顧客・社員の非表示にも、同じ共通警告・選択／条件変更による解除を適用した。これらに確定ボタンを追加していない。履歴管理と各詳細画面の既存の業務操作は変更しない。

## 再利用・改善した共通部品

- `Resources/ManagementSelection.xaml` の `ManagementConfirmSelectionButton`：注文管理のローカルスタイルを移した共通スタイル。既存 `OrderBulkButton` の高さ36・最小幅106・文字12・アイコン15・Padding 9,3・角丸6、フォーカス・押下・無効表現を再利用する。背景・枠は紺、文字は白、チェックは `IconCheck`。既存の非表示スタイルは白系背景・赤枠・赤文字・EyeOffを維持。
- `Views/Shared/ManagementSelectionToolbar.xaml(.cs)`：非表示→確定の順、ボタン間隔8、固定高さ40。警告表示中は中央の選択件数・解除と切り替えて領域を確保する。既存 `DraftNavigationAlertIcon` と赤色、14pxアイコン、13px文字、間隔5を共通表示し、画面別の警告パネルを削除した。
- 共通 `ValidateHide` / `ValidateConfirm`：同じ検証本体へ操作と管理名を渡す。未選択・対象外・単一対象への複数選択を判定し、別ボタンの操作で前の警告を置き換える。選択・条件・一覧の変更や有効な選択で古い警告を解除する。
- `ObserveSelection` / `RefreshActions`：権限・読込・検索待ち・処理中の操作可否と、処理後のボタン復帰を共有する。画面側の業務判定をコールバックで受け、共有UIで業務条件を再実装しない。
- `ManagementGridSelection`、`ManagementPageSelection`、`ManagementSelectionPresenter`、`ManagementSelectionSummary`：既存のIDベース選択、チェック・Ctrl・Shift・Ctrl+Shift・ドラッグ、ページ保持と解除を継続使用する。

未選択時の警告は「確定する〇〇を選択してください。」「非表示にする〇〇を選択してください。」で、MessageBoxや確認画面を開かず、サービス処理を開始しない。許可がない場合はボタンを無効化し、イベントを直接送っても画面側のガードで拒否する。確定済み・状態不明・単一対象への複数選択にも共通のインライン説明を使う。

標準の警告は中央に表示する。長文は固定領域内で省略し、ツールチップに全文を表示する。警告の有無でDataGrid上端・ボタン位置を変更せず、追加の警告行や操作の折返しを作らない。

## 業務境界

受注・注文・発注の既存の複数対象フローは、従来の対象可否・除外・確認・結果通知を維持する。入庫・出庫・入荷・出荷に一括確定は追加しない。新しい一覧入口では詳細を読み直し、選択が同じIDの1件のままか確認してから、既存の個別確認画面へ渡す。サービスの最終的な権限・拠点・状態・数量検証を迂回しない。

実行中は既存のIsBusyまたは画面内の処理フラグを使って重複要求を拒否し、必要なツールバーを無効化する。finallyで処理フラグとUI可否を戻す。確認画面自身の処理中・閉じる制限やキャンセルは変更していない。

## 変更ファイル

`SalesManagement_SysDev/` 基準:

- 共通表示：`Resources/ManagementSelection.xaml`、`Views/Shared/ManagementSelectionToolbar.xaml` / `.xaml.cs`。
- 受注：`Views/Orders/F_OrderManagement.xaml` / `.xaml.cs`、`Views/Orders/OrderManagementWindows.cs`、`ViewModels/Orders/OrderWorkspaceViewModel.cs`。
- 注文：`Views/OrderFulfillment/OrderManagementView.xaml` / `.xaml.cs`。
- 発注：`Views/Purchasing/PurchaseOrderManagementView.xaml` / `.xaml.cs`、`ViewModels/Purchasing/PurchaseOrderManagementViewModel.cs`。
- 入庫・出庫：`Views/Warehouse/WarehouseMovementManagementView.xaml` / `.xaml.cs`、`Views/Outbound/OutboundManagementView.xaml` / `.xaml.cs`。
- 入荷・出荷：`Views/Arrival/ArrivalManagementView.xaml` / `.xaml.cs`、`Views/Shipping/ShipmentManagementView.xaml` / `.xaml.cs`。
- 非表示の条件変更追従：`Views/Products/ProductManagementView.xaml.cs`、`Views/Customers/CustomerManagementView.xaml.cs`、`Views/Employees/EmployeeManagementView.xaml.cs`、`Views/Sales/SalesManagementView.xaml.cs`、`Views/Inventory/InventoryManagementView.xaml.cs`。
- テスト：`tests/OrderUpdateChecks/AllManagementSelectionChecks.cs`、`ChumonScreenChecks.cs`、`OrderListChecks.cs`、`README.md`、`tests/PurchaseOrderChecks/Program.cs`。
- 要件・操作説明：ルート `SPEC.md`、アプリ `README.md`、本書。

以前から作業ツリーに存在した在庫・出力・履歴等の変更は、本タスクの変更として扱わない。

## 検証方法と制限

```powershell
dotnet build SalesManagement_SysDev.sln --no-restore -m:1 -v:minimal -p:OutDir=build_verify/action-standardization/ -p:UseAppHost=false -p:IntermediateOutputPath=obj/action-standardization/
dotnet build tests/OrderUpdateChecks/OrderUpdateChecks.csproj --no-restore -m:1 -v:minimal -p:UseAppHost=false -p:IntermediateOutputPath=obj/action-standardization/
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --all-management-selection-only
dotnet tests/OrderUpdateChecks/bin/Debug/net8.0-windows7.0/OrderUpdateChecks.dll --skip-database
```

合成データとWPF内の入力を使用する。未選択の確定・非表示、警告置換、単一警告、色・文字・アイコン・順序、900px幅、DataGridとボタン位置の不変、選択・条件での解除、確定対象外、権限拒否、処理中の直接イベント拒否と復帰を確認する。チェック・Ctrl・Shift・Ctrl+Shift・ドラッグ・全選択・ページ保持も回帰確認する。ログは `build_verify/action-standardization`、描画は `build_verify/order-update-preview`。

既存DBに対する確定・非表示保存、在庫連携のDB統合試験と物理マウスによる通し試験は未実施。出庫・入荷・出荷の複数対象確定は既存業務で対応していないため追加しない。

### 検証結果

最終ソリューションビルドは警告0・エラー0で成功した。`git diff --check` も成功。実行中のアプリの出力先は使用していない。

| 検証 | 成功項目数 |
|---|---:|
| 共通選択・ボタン・警告・権限・処理中／復帰 | 342 |
| 注文・受注・シェル回帰（DB統合を除く） | 378 |
| 在庫選択回帰 | 58 |
| 受注共通一覧UI | 18 |
| 共通非表示・理由・部分失敗・再試行（DB統合を除く） | 253 |
| 発注 | 127 |
| 入出庫 | 56 |
| 入荷 | 47 |
| 出荷 | 44 |
| 商品 | 182 |
| 顧客 | 47 |
| 社員 | 48 |
| 売上 | 35 |
| 履歴 | 173 |

共通選択、注文／受注回帰、在庫、共通一覧、共通非表示ダイアログのXAMLバインディングエラーは0件。通常幅と900pxの描画画像でも、非表示→確定の配置、単純チェック、共通警告アイコン、長文とボタンが重ならないことを確認した。エラー表示前後の座標比較でDataGrid上端と操作ボタンの位置が変わらないことを確認した。
