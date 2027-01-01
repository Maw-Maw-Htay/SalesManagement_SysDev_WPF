# 在庫詳細のUI/UX改善報告

## 変更内容

今回の対象は在庫詳細と、その更新・非表示・履歴への導線です。一覧レイアウトや他管理画面のデザインは変更していません。

| 項目 | 変更前 | 変更後 |
|---|---|---|
| 概要 | 数量カードと在庫レベル | 商品名20px・状態バッジ・数量3カード（98px高、数値25px）。割合・プログレスバーを削除 |
| 履歴 | 詳細内に表示なし | 直下に最近5件。記録日時→履歴IDの降順。記録された差分と変更後を表示 |
| 関連伝票 | なし | 実在・対象商品・閲覧権限を確認した注文CH／入庫INのみリンク。開く直前にも再認可 |
| 商品情報 | 常時表示 | 初期状態で折りたたみ、2カラムの参照専用情報 |
| 操作 | 閉じる中心 | 左に理由付き非表示、右に閉じる・承認付き在庫数更新。確定後だけ再取得 |
| 全履歴 | 独立した導線なし | 履歴管理へ移動し、既存の在庫移動履歴画面を商品IDで絞り、商品コードを検索欄に設定 |

## 再利用と共通化

- `ManagementDialogFrame`、`ManagementDialogs.xaml`、`OrderList.xaml`、`InventoryPresentation.xaml`、共通ボタン・表・バッジ・レスポンシブ配置を再利用。共有の見た目の定義は今回変更していません。
- `InventoryAdjustmentDialog` と `InventoryService.UpdateQuantity` の既存承認・履歴記録・トランザクションを再利用。
- 一覧内にあった理由付き非表示フローを `InventoryVisibilityFlow` に抽出。一覧と詳細が同一の `F_OrderHide`／`VisibilityChangeViewModel`／`InventoryService.Hide` を使用します。復元は既存履歴管理に維持します。
- `BusinessHistoryService` の既存の認可・営業所範囲を共通化し、数量移動の読み取りを追加。商品指定なしの従来の履歴取得は維持しました。
- `BusinessHistoryWindow` と `HistoryOriginalDetails` に任意の商品指定・実伝票IDの入口を追加。既存呼び出しの挙動は維持しました。受注管理からの新規抽出はありません。

## 今回の変更ファイル

- `SalesManagement_SysDev/Views/Inventory/InventoryDetailDialog.xaml`／`.xaml.cs`
- `SalesManagement_SysDev/Views/Inventory/InventoryDetailNavigation.cs`（追加）
- `SalesManagement_SysDev/Views/Inventory/InventoryVisibilityFlow.cs`（追加）
- `SalesManagement_SysDev/Views/Inventory/InventoryManagementView.xaml.cs`（詳細の再取得と非表示フロー共用のみ）
- `SalesManagement_SysDev/Services/Inventory/InventoryService.cs`（既存投影を使う単品再取得）
- `SalesManagement_SysDev/Services/History/BusinessHistoryService.cs`
- `SalesManagement_SysDev/Services/History/BusinessHistoryService.Inventory.cs`（追加）
- `SalesManagement_SysDev/Views/History/HistoryReadOnlyWindows.cs`
- `SalesManagement_SysDev/Views/History/HistoryOriginalDetails.cs`
- `SalesManagement_SysDev/Views/Shell/F_Main.xaml.cs`（履歴への入口のみ）
- `tests/ProductManagementChecks/Program.cs`／`InventoryDialogChecks.cs`
- `tests/OperationHistoryChecks/Program.cs`／`InventoryDetailHistoryChecks.cs`（追加）
- `SalesManagement_SysDev/README.md`、本報告、旧報告の参照注記、`docs/images/inventory-detail/` の画像

作業開始時点の一覧・共通UI改修も同じ作業ツリーにあります。上記は今回の在庫詳細依頼の範囲です。

## 検証結果

- ソリューションビルド：成功、警告0・エラー0。実行中アプリの出力ロックを避け、別OutDirとUseAppHost=falseを使用。
- `ProductManagementChecks`：171項目成功。正常／不足／在庫切れ／未登録、信頼できる数量のみの不足表示、参照専用、5行履歴、空表示、折りたたみ、650／930pxの固定フッター、更新確定・取消、非表示成功・取消、対象商品による履歴導線、既存一覧・数量調整・発注方式を確認。
- `OperationHistoryChecks`：127項目成功。固有名の一時LocalDBで承認・監査の原子性、権限、検索後の状態件数、全件数値ソート、非表示／復元、最近5件の安定順、正確な商品絞り込み、関連伝票の実在・商品一致、営業所制限、従来履歴取得を確認。本番DBは変更していません。
- `OrderUpdateChecks --common-list-ui-only`：18項目成功。
- `OrderHideChecks --skip-database`：253項目成功。
- `HistoryManagementChecks`：173項目成功。
- `git diff --check`：成功。

ログはリポジトリ直下の `build_verify_inventory-detail-*.log` にあります。

## 仕様・影響・残存事項

DBスキーマ、在庫計算、数量変更タイミング、承認、権限制御は変更していません。共有履歴の追加引数は任意で、既存呼び出しと画面デザインへの影響はありません。物流担当は従来どおり取引営業所が記録された自拠点の履歴だけを取得し、営業担当の在庫履歴閲覧は拒否します。

在庫テーブルには営業所・更新日時がないため、営業所は表示せず更新日時は「未記録」です。既存 `InventoryActivity.OrderId` は注文の `T_Chumon.ChId` を保持するため、受注ORDではなくCH番号を使用します。手動調整・不明な伝票はリンクを生成しません。

以前の受注一覧全体テストでは、変更前HEADでも同じ `OrderListChecks.cs:263` の失敗が再現済みです。今回成功した受注回帰は上記の共通UI・非表示の範囲で、全受注機能の通し合格とは扱っていません。実運用アカウントによる物理マウス・キー操作、実機DPI／複数モニター、実伝票リンクからの通し操作は手動受入確認が残ります。

## スクリーンショット

画像はテスト専用の合成データです。製品コードにサンプル値は追加していません。

![在庫詳細・通常](images/inventory-detail/inventory-detail.png)
![商品・管理情報を展開](images/inventory-detail/inventory-detail-expanded.png)
![在庫不足](images/inventory-detail/inventory-detail-Low.png)
![在庫切れ](images/inventory-detail/inventory-detail-Empty.png)
![未登録](images/inventory-detail/inventory-detail-Unavailable.png)
