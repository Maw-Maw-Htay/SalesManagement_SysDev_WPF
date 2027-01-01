# 在庫一覧・在庫詳細のUI/UX改善報告

一覧の選択・操作・帳票は後続の依頼により更新済みです。現在の仕様は [共通操作の改善報告](management-action-standardization.md)、[全画面選択の改善報告](management-selection-all-screens.md) とアプリREADMEを参照してください。

在庫詳細は後続の依頼により更新済みです。在庫レベル表示などの旧仕様は [最新の在庫詳細改善報告](inventory-detail-redesign.md) を参照してください。

## 変更内容と改善前後

| 対象 | 改善前 | 改善後 |
|---|---|---|
| 選択操作 | 未選択でも非表示ボタンが見え、選択解除の出現で配置が変わる | 注文管理の共通選択部品を使い、1件以上選択したときに選択件数・解除を表示。非表示ボタンは右側に常時表示し、権限と操作可能な状態であれば未選択でも押せる。同じ行に選択案内を表示。40pxのヘッダー高さを確保し一覧位置を維持 |
| 現在庫数 | 状態による文字色の違いがない | 正常は標準、在庫不足はオレンジ、欠品は赤。未登録・無効・重複・不正な残高は一覧対象外。数量3列は右揃え |
| カテゴリ | 長い値の扱いが一定でない | 省略記号・1行表示・全文ToolTip |
| 状態タブ | 検索条件と無関係な全体件数を表示 | 検索条件適用後・状態選択前の範囲で4タブ（すべて・正常・在庫不足・在庫切れ）を集計。各状態の検索結果件数と一致 |
| 並び替え | 6列のみ。未入庫数量はページ取得後に集計 | 8列を対象に共通ソート見出しを使用。検索対象全件を並べ替えてからページ取得。未入庫数量とCSVも同じ全件順序 |
| 在庫詳細 | 情報カード中心 | 商品概要・参照専用ラベル・数量3カード・在庫レベルを追加。左右の情報カードから数量の重複を除去。固定フッターと閉じるコマンドを維持 |
| 操作メニュー | 詳細を見る／在庫数を更新する | 詳細を表示／在庫数量調整に表記を統一。発注方式設定と区切り線付き非表示も既存機能として維持 |

検索バー・詳細条件・ファイルメニューの配置、Extra Dark Navy、一覧カードとページ操作、理由付き非表示、既存の承認、権限、発注方式設定、履歴管理の責務を維持した。一覧へのKPI・グラフ追加や、未登録在庫の自動作成は行っていない。

## 並び順と集計範囲

- 商品コード・商品名・カテゴリ・現在庫数・安全在庫数・未入庫数量・在庫状態・最終更新日時が対象。チェックボックスと操作列は対象外。
- 現在列・方向のみ共通の青い矢印を使用し、他は共通のグレー表示。見出しクリックと矢印ボタンの両方で操作できる。
- 数量は数値として並べ替える。同値は商品コード順。未登録・無効・重複・不正な残高と不正な安全在庫は一覧・集計・帳票の対象外。
- 在庫状態は正常→不足→欠品、降順は逆順。
- 未入庫数量は既存の `PurchaseOrderService.ReadOutstandingPurchaseQuantitiesAsync` の集計・権限を利用し、全対象分を取得して並べ替えた後にページを切り出す。ほかの既存6列はSQL側で並べ替えてからページ取得する。大量商品での性能測定は未実施。
- タブの件数と在庫総数テキストは、同じ検索条件を適用した全状態を対象にする。タブ自体を選択した後の一覧件数はその状態の件数になる。

## 在庫レベル

表示専用の計算として `現在庫数 ÷ 安全在庫数 × 100` を使用する。バーの範囲は0〜200%、中央の基準線が安全在庫100%。200%を超える値はバーだけを上限に止め、割合表示と超過数量は実値を維持する。

正常は緑、不足はオレンジ、欠品は赤。未登録・不正な在庫、未設定・0の安全在庫では割合を算出せず、理由を表示する。未登録を0%に変換しない。大きな数量でもオーバーフローしないようdecimalで割合を算出する。在庫数量・分類・引当・加減算タイミングには変更を加えていない。

## 再利用した共通部品

- `SearchBarControl`、`SearchToolbarGrid`、`ResponsiveToolbarGrid`、`ResponsiveFilterGrid`
- `OrderManagement.xaml`、`OrderList.xaml`、`OrderDetail.xaml`、`ManagementDialogs.xaml` の既存のスタイル
- `OrderSortableHeading`、ソート矢印・数量表示・一覧・ページボタン・状態タブ・操作メニューのスタイル
- `ManagementDialogFrame`、`ManagementMenuController`、`ManagementPagination`、`RelayCommand`
- 既存の理由付き非表示確認、`InventoryService.Hide`／`Restore`／`UpdateQuantity`、発注方式サービスと履歴管理

今回、共通部品の製品コードや受注画面のスタイルは変更していない。新しい `InventoryPresentation.xaml` は在庫画面でのみ読み込む名前付きスタイルで、他画面に適用しない。

## 今回の変更ファイル

`SalesManagement_SysDev/` 起点:

- `Services/Inventory/InventoryService.cs`（一覧の検索後集計・並び替え・CSV順序。更新処理は変更なし）
- `ViewModels/Inventory/InventoryManagementViewModel.cs`
- `Views/Inventory/InventoryManagementView.xaml`
- `Views/Inventory/InventoryDetailDialog.xaml`
- `Views/Inventory/InventoryDetailDialog.xaml.cs`
- `Resources/InventoryPresentation.xaml`（追加）
- `README.md`

リポジトリ起点:

- `tests/ProductManagementChecks/Program.cs`
- `tests/ProductManagementChecks/InventoryDialogChecks.cs`
- `tests/OperationHistoryChecks/Program.cs`
- `tests/OperationHistoryChecks/InventoryUxQueryChecks.cs`（追加）
- `tests/OrderUpdateChecks/CommonListUiChecks.cs`（非同期メニュー閉鎖の完了待ちを安定化。検証内容と製品コードは維持）
- `docs/inventory-ux.md`（本書）

## ビルド・検証

| 検証 | 結果 |
|---|---|
| ソリューションビルド | 別OutDir・`UseAppHost=false`。警告0・エラー0 |
| 在庫・商品UI | 128項目成功。選択前後の表位置、表示条件、カテゴリ省略とToolTip、数量色・右揃え、8列設定、読み取り専用詳細、割合の正常・不足・欠品・未登録・0基準・不正値・最大数量を確認 |
| 一時LocalDB | 115項目成功。承認付き調整と監査、両発注方式の永続化、検索後の状態件数、25商品×8列×昇降順×3ページ、CSVの順序、既存非表示・復元の実保存と数量保持を確認 |
| 既存DB読み取り | 11項目成功。表示対象43=正常8+不足7+欠品0+未登録28。別に非表示在庫の商品10件が対象外。表示中43商品の在庫参照は受注側と全件一致。業務DBへの書込みなし |
| 受注共通一覧UI | 18項目成功。ページ操作・選択解除・メニュー配置・画面内への収まり・XAMLバインディングを確認 |
| 受注非表示・詳細UI | 253項目成功。入力、部分成功・再試行、処理中操作抑止、レイアウト、XAMLバインディングを確認 |
| 差分チェック | `git diff --check` 成功 |

通常の出力先は実行中アプリのロックがあるため、AGENTS.mdの代替手順を使用した。

```powershell
dotnet build SalesManagement_SysDev.sln --no-restore -m:1 -v:minimal -p:OutDir=build_verify/inventory-ux/ -p:UseAppHost=false
```

一時DBの作成・削除はテスト内の固有名DBだけで実施し、業務DBやそのスキーマは変更していない。物理キー入力、実機のDPI設定切替、実プリンター出力の手動試験は行っていない。

## 仕様上の制約・未対応事項

1. **発注方式設定の導線**：今回の3項目のメニュー記載にはないが、`SPEC.md 4.6` は一覧からの設定を必須としている。機能を削除せず、既存項目を維持した。3項目だけにする場合は、設定への別の導線について合意が必要。
2. **最終更新日時**：`T_Stock` に更新日時がなく、既存表示は全件「未記録」。今回も推測や履歴日時の流用はせず、両方向とも商品コード順に安定させた。実日時の比較は対象データがないため未検証。実際の日時ソートには、更新日時の正とする情報源の合意が必要。
3. **営業所**：在庫テーブルは商品別残高で営業所キーを持たない。ログイン社員の営業所を在庫の営業所として補完せず、詳細には表示しない。
4. **既存の広い受注一覧試験**：前段で変更前HEADでも再現を確認した一覧件数アサーションの失敗は今回の修正範囲外。今回は共通一覧と非表示・詳細の回帰試験で影響を確認した。

## 表示プレビュー

以下は合成テストデータの描画で、アプリやDBにサンプル値を固定したものではない。

- [在庫一覧](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-list.png)
- [在庫詳細・正常](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-detail-Normal.png)
- [在庫詳細・不足](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-detail-Low.png)
- [在庫詳細・欠品](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-detail-Empty.png)
- [在庫詳細・未登録](C:/Users/mawma/.codex/worktrees/pr1-chumon/SalesManagement_SysDev_WPF/tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-detail-Unavailable.png)
