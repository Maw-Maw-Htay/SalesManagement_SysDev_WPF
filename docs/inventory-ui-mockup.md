# 在庫管理モックアップ適用

画像を表示デザインの参考として適用した。機能仕様は `SPEC.md` と既存サービスを維持し、画像内のサンプル数値・検索項目・更新方式は実装要件として取り込んでいない。

## 6画面の変更

| 画面 | 変更と維持した動作 |
|---|---|
| 在庫一覧 | 行高34pxのコンパクトな表、既存の検索・ページ操作・状態タブを使用。「選択を非表示」は受注と同じく一覧ヘッダー右側。全5タブとDB集計を維持し、在庫総数は見出し横のテキスト表示。再読込はファイルメニューから実行する。 |
| 操作メニュー | 既存のメニュー・項目・区切り線・危険操作色・配置制御を再利用。詳細、個別数量更新、発注方式設定、非表示の順。 |
| 詳細条件 | 既存の折りたたみ式・自動検索を維持し、見出しバーを置かず、共通入力欄を表示。「詳細条件」ボタンで開閉し、右下に条件クリアを配置。商品コード・商品名・カテゴリ・メーカー・在庫数の最小／最大は従来どおり。 |
| 在庫詳細 | 760×400を基本とするコンパクトな参照専用画面。紺色タイトル、状態バッジ、淡青の情報パネル、固定フッター、閉じるコマンドを使用。数量更新や非表示ボタンは追加していない。 |
| 在庫数更新 | 変更前の数量、入力する変更後の数量、自動計算した増減数を同じパネルに表示。0個・減少・整数範囲の検証、理由、実行者とは別の有効な管理者のID・パスワードによる承認を維持。処理中は再送信・閉じる・キャンセルを抑止する。 |
| 発注方式設定 | 定量は発注点・発注数量、定期は発注間隔（日）・目標在庫数・次回発注予定日を維持。既存値の読込み、入力検証、楽観的同時実行制御付き保存・再読込を維持し、自動発注はしない。 |

「選択を更新」と独立した「在庫更新」ボタンは追加していない。履歴確認と復元は既存の履歴管理を使用する。DBスキーマと在庫・承認・発注のサービス処理は変更していない。

## 共通部品と変更ファイル

既存の `OrderManagement.xaml`、`OrderList.xaml`、`OrderDetail.xaml`、`Issue45Buttons.xaml` の入力・カード・状態・ボタン・一覧・メニュースタイルと、`SearchBarControl`、`ResponsiveToolbarGrid`、`ResponsiveFilterGrid`、`ManagementMenuController`、`ManagementPagination`、`RelayCommand` を利用する。

紺色ヘッダー・閉じる・スクロールする本文・固定フッターの枠は、既存の受注詳細スタイルを組み合わせた `ManagementDialogFrame` と `ManagementDialogs.xaml` にまとめた。在庫詳細・数量更新・発注方式設定で共有し、業務処理を共通枠に入れていない。受注の既存ダイアログや他画面の見た目は変更していない。

今回の主な変更ファイル（`SalesManagement_SysDev/` 起点）:

- `Views/Shared/ManagementDialogFrame.cs`、`Resources/ManagementDialogs.xaml`
- `Views/Inventory/InventoryManagementView.xaml`
- `Views/Inventory/InventoryDetailDialog.xaml`、同 `.xaml.cs`
- `Views/Inventory/InventoryAdjustmentDialog.xaml`、同 `.cs`
- `Views/Inventory/InventoryReorderDialog.xaml`、同 `.cs`
- `README.md`

検証を追加したファイル（リポジトリ起点）:

- `tests/ProductManagementChecks/Program.cs`
- `tests/ProductManagementChecks/InventoryDialogChecks.cs`
- `tests/OperationHistoryChecks/Program.cs`
- `docs/inventory-ui-mockup.md`

前段の共通化と件数調査は [共通化レポート](inventory-ui-refactor.md) を参照。

## 検証

- ソリューションビルド: 別OutDir・`UseAppHost=false` で警告0・エラー0。
- 在庫・商品UI: 105項目成功。全5タブ、読み取り専用詳細、数量の増減プレビュー、0個・不正入力・承認必須、両発注方式の項目・検証と狭い画面の表示を確認。
- 受注の共通一覧UI: 18項目成功。ページ・選択解除・メニュー配置とバインディングを確認。
- 操作履歴・発注方式のDB検証: 87項目成功。一時DBで承認付き在庫調整の記録、両方式の保存・再読込、在庫数量と表示状態の保持を確認。一時DBは終了時に削除した。
- `git diff --check`: 成功。

既存の `SalesManagement` への書込みやスキーマ変更は行っていない。前段で確認した受注一覧全体テストの既存失敗（変更前HEADでも再現）は、この表示変更には含めていない。物理キー・実機DPI切替・実プリンターの手動検証は行っていない。

## 描画プレビュー

合成テストデータで生成した画像。アプリのDB集計や初期値に画像のサンプル値を固定していない。

- [在庫一覧](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-list.png)
- [操作メニュー](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-actions.png)
- [詳細条件](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-filters.png)
- [在庫詳細](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-detail.png)
- [在庫数更新](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-adjustment.png)
- [発注方式・定量](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-reorder-FixedQuantity.png)
- [発注方式・定期](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-reorder-Periodic.png)
