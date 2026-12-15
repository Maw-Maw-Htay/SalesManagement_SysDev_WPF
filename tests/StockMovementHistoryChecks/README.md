# 在庫履歴の LocalDB 検証

Windows で SQL Server LocalDB、sqlcmd、.NET 8 SDK を利用できる環境から `./tests/StockMovementHistoryChecks/verify.ps1` を実行します。

スクリプトはランダムな名前の検証専用 DB を作成し、PR #29 と #30 の旧 SQL、旧履歴、新 SQL を順に適用します。新 SQL を2回実行して履歴保持を検証し、実際の履歴サービスで管理者・東京物流・大阪物流の表示範囲を確認します。新規記録の参照制約と重複防止も確認します。作成した DB は終了時に削除します。

旧 SQL は `fixtures` に PR の内容を保存しています。検証用の最小スキーマを使うため、画面操作や実業務 DB の確認は含みません。
