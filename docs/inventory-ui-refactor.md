# 在庫管理UI共通化の実装・検証記録

現在の共通選択・操作は [共通操作の改善報告](management-action-standardization.md)、帳票はアプリREADMEの在庫出力手順を参照してください。以下の検証件数は当時の記録です。

## 変更内容

在庫一覧のKPIカードを削除し、在庫総数を一覧見出し横のテキストにまとめた。検索、詳細条件、状態タブ、表、チェック選択、並べ替え、ページ操作、ファイルメニュー、確認画面を受注管理の部品・リソースに合わせた。

「選択を非表示」を在庫一覧の見出しと同じ行に配置した。見出しチェックと一覧内のCtrl+Aは表示ページを対象にする。選択はページ移動で解除し、並べ替えは同じページに残る商品だけ保持する。検索・状態タブ変更で解除する。非表示成功分だけ選択を外し、失敗分は共通確認画面から再試行できる。

行の「⋯」は「詳細を見る」「在庫数を更新する」「発注方式を設定する」、区切り線、「非表示にする」の順。発注方式の設定は既存の管理者権限を使用する。数量の更新は個別の既存承認処理に接続し、独立した一覧更新ボタンや一括数量更新は追加していない。

在庫詳細は参照専用。紺色ヘッダー、情報パネル、右上の×、固定フッター、Escとフッターの閉じるコマンドを使う。数量・承認情報の入力は詳細から分離した。

ファイルメニューは共通の保存（Excel・PDF・CSV）と印刷を提供する。検索・並び順を適用した全ページと、現在ページの選択対象などを共通設定画面から指定する。旧CSV専用の説明は後続の帳票共通化により更新された。

## 再利用した既存部品

- `SearchBarControl`、`SearchToolbarGrid`、`ResponsiveToolbarGrid`、`ResponsiveFilterGrid`。
- `ManagementSearchState`、適用条件チップ、`ViewModelBase`、`RelayCommand`。
- `OrderManagement.xaml`、`Issue45Buttons.xaml`、`OrderList.xaml`、`OrderDetail.xaml`。検索条件・タブ・一覧・選択行・ソート矢印・一括操作・行メニュー・ページボタン・情報フィールド・カード・フッターのスタイルを参照する。
- `F_OrderHide` の理由入力・処理結果・部分成功・再試行画面と既存の配置処理、`F_OrderNotice` の結果通知。
- `InventoryService.UpdateQuantity`、`Hide`、既存の発注方式サービス。在庫移動・操作履歴と復元は既存サービスを維持する。

## 新たに共通化した処理と影響

変更前に抽出範囲と影響を説明したうえで、次のUI処理を受注実装から抽出した。

| 抽出先 | 元の処理・影響 |
|---|---|
| `ViewModels/Shared/VisibilityChangeViewModel.cs` | 理由検証、処理中の閉じる・再実行抑止、商品／受注ごとの部分成功、失敗分だけの再試行。業務更新は渡されたサービスに委譲。受注は従来の `OrderHideViewModel` と `IOrderHideDataSource` をラッパーとして維持する。 |
| `Views/Shared/ManagementMenuController.cs` | メニューの開閉、アンカー解放、行再利用時の閉鎖、無効項目のカーソル、画面内配置。既存の `OrderRowMenuPlacement` の計算を移動し、型名も維持する。 |
| `Presentation/ManagementPagination.cs` | 受注のページ番号・省略記号の生成と狭い画面での折り返し配置。受注のページ範囲・サイズ・コマンドは維持する。 |
| `Resources/OrderList.xaml` | 元のページリンク表示を `ManagementPageLinks` として共通化し、元の `OrderCompactClearSelection` スタイルを移動する。 |

他の管理機能の業務処理とDBスキーマは変更していない。

## 件数が一致しなかった理由

既存の全件数は表示対象の有効商品を数えるが、「正常」「在庫不足」「在庫切れ」には、在庫が未登録・無効・重複などで判定できない商品が入らない。この残りを `InventorySummary.Unavailable` で取得し、「未登録・要確認」タブに表示した。登録済み0個は引き続き欠品、在庫行なしは未登録として扱う。在庫計算とSQLの表示対象は変更していない。

既存LocalDBへの読み取り専用検証時点では、有効商品53件のうち10件が在庫非表示により対象外だった。表示対象43件は正常8・不足7・欠品0・未登録28で合計が一致した。表示中43商品の在庫参照は受注側と全件一致した。これらの件数は確認時の実データであり、画面や集計への固定値追加はしていない。

## 変更ファイル

プロジェクト内のパスは `SalesManagement_SysDev/` を起点とする。

| 区分 | ファイル |
|---|---|
| 在庫一覧・サービス表示モデル | `Views/Inventory/InventoryManagementView.xaml`、同 `.xaml.cs`、`ViewModels/Inventory/InventoryManagementViewModel.cs`、`Services/Inventory/InventoryService.cs` |
| 新しい在庫ダイアログ | `Views/Inventory/InventoryDetailDialog.xaml`、同 `.xaml.cs`、`Views/Inventory/InventoryAdjustmentDialog.cs` |
| 共通化 | `ViewModels/Shared/VisibilityChangeViewModel.cs`、`Views/Shared/ManagementMenuController.cs`、`Presentation/ManagementPagination.cs`、`Resources/OrderList.xaml` |
| 受注側の共通参照への切替 | `OrderRowActionsMenu.cs`、`ViewModels/Orders/OrderHideViewModel.cs`、`ViewModels/Orders/OrderWorkspaceViewModel.cs`、`Views/Orders/F_OrderHide.xaml.cs`、`Views/Orders/F_OrderManagement.xaml`、同 `.xaml.cs` |
| 利用者向け説明 | `README.md` |
| 検証・記録（リポジトリ起点） | `tests/ProductManagementChecks/Program.cs`、`tests/OrderUpdateChecks/Program.cs`、`tests/OrderUpdateChecks/CommonListUiChecks.cs`、`tests/OrderUpdateChecks/README.md`、`docs/inventory-ui-refactor.md` |

## 検証結果

| 検証 | 結果 |
|---|---|
| ソリューションビルド | 別OutDir・`UseAppHost=false` で成功。警告0・エラー0。 |
| `ProductManagementChecks` | 82項目成功。在庫検索部品、チェック選択、ページ保持・解除、ソート矢印、メニュー順、CSVメニュー、参照専用詳細、狭い画面でのページ折り返し、非表示の部分成功・再試行を含む。 |
| `OrderUpdateChecks --common-list-ui-only` | 18項目成功。受注のページ生成・バインドされたコマンド・選択解除・メニューとアンカー・画面内配置・折り返し、XAMLバインディングを確認。 |
| `OrderHideChecks --skip-database` | 253項目成功。受注の理由入力・非同期処理・閉じる抑止・部分成功・再試行、確認／詳細画面、制約付きレイアウトとXAMLバインディングを確認。 |
| `ProductManagementChecks --verify-live-read` | 11項目成功。既存LocalDBは読み取りのみ。在庫件数・未登録と0個の区別・無効／重複／不正数量・受注側との在庫参照一致を確認。 |
| `OperationHistoryChecks` | 一時DBで82項目成功。在庫調整の実行者・拠点・承認者・承認日時・理由・数量スナップショットの保存を含む。 |
| `git diff --check` | 成功。 |

ビルドコマンド:

```powershell
dotnet build SalesManagement_SysDev.sln --no-restore -m:1 -v:minimal -p:OutDir=build_verify/inventory-refactor/ -p:UseAppHost=false
```

在庫一覧・詳細の描画画像は `tests/ProductManagementChecks/bin/Debug/net8.0-windows7.0/inventory-list.png` と `inventory-detail.png` に保存した。検証ログと変更前HEADの隔離コピーは、リポジトリ内のgit管理外の `build_verify*` 出力に保持している。

受注の広い回帰テスト `OrderUpdateChecks --draft-only` は、一覧件数の既存アサーション `All paginates the registered pending and confirmed orders, excluding hidden and unknown states` で失敗した。変更前HEAD `c4134c8` の隔離コピーでも同じ `OrderListChecks.cs:263` で失敗したため、今回の共通化による新規失敗とは区別している。この既存テストの期待値や受注の初期表示方針は変更していない。失敗以前の下書き編集・登録・削除とメニュー検証は通過した。

通常ビルドは起動中アプリ／Visual Studioによる出力ロックがあるため、AGENTS.mdの手順に従い別の `OutDir` と `UseAppHost=false` を使用した。LocalDBのレジストリアクセスを必要とする検証は実行権限を切り替えて行った。業務DBの検証はSELECTのみ、書込み検証は固有名の一時DBで行い、終了時に削除した。

WPFイベント・コマンドと描画による検証であり、物理キー入力・実機のDPI設定切替・実プリンター出力は行っていない。
