# 操作履歴の LocalDB セットアップ

新しいアプリで操作を保存する前に、各開発者が自分の LocalDB に dbo.T_OperationHistory を準備します。この SQL は空の履歴テーブルを追加します。従来の受注・社員履歴、在庫移動・調整履歴、非表示履歴のテーブルとレコードは保持されます。過去の操作を補完するデータ投入はありません。

ログイン画面に「データベースの更新が必要です。READMEの手順に従って更新してください。」と表示された場合は、次の手順で接続先を確認してから更新します。旧バージョンで受注登録時に `Invalid object name 'dbo.T_OperationHistory'` が表示された場合も同じ手順です。

## 適用前

1. 既存アプリを閉じ、アプリの接続先を確認します。標準は (LocalDB)\MSSQLLocalDB の SalesManagement です。SALESMANAGEMENT_CONNECTION_STRING を設定している場合はその接続先を確認し、接続文字列や資格情報を共有資料に貼り付けないでください。
2. 自分が管理する開発用カタログであることを確認します。共有環境の更新はその DB の所有者が承認した対象と作業時間で実施します。
3. SQL Server Management Studio から対象をフルのコピー専用バックアップとして新規ファイルに保存し、チェックサムを有効化します。バックアップはリポジトリ外のアクセス制限された場所に置きます。同じインスタンスから RESTORE VERIFYONLY WITH CHECKSUM を実行し、結果を記録します。

## 実行

SSMS で対象インスタンスを開き、データベース欄で対象カタログを選びます。同じクエリウィンドウで DB_NAME の結果を確認します。

```sql
SELECT @@SERVERNAME AS ServerName, DB_NAME() AS CatalogName;
```

以下の SalesManagement は確認済みのカタログ名に置き換えます。同じ接続で実行した後、[PrepareOperationHistory.sql](../SalesManagement_SysDev/Data/Database/PrepareOperationHistory.sql) の全文をそのウィンドウで実行します。

```sql
EXEC sys.sp_set_session_context
    @key = N'OperationHistoryExpectedCatalog', @value = N'SalesManagement';
EXEC sys.sp_set_session_context
    @key = N'OperationHistoryOwnerApproved', @value = 1;
```

セットアップは対象名の一致を確認して行います。既に同じバージョンが適用されている場合は再実行できます。異なるバージョンが見つかった場合はエラーの内容を DB 担当に共有してください。

## 確認

```sql
SELECT DB_NAME() AS CatalogName, OBJECT_ID(N'dbo.T_OperationHistory', N'U') AS AuditTableId;
SELECT name, is_unique
FROM sys.indexes
WHERE object_id = OBJECT_ID(N'dbo.T_OperationHistory', N'U')
ORDER BY index_id;
```

AuditTableId に値があることと、CommandEvent、CommandRoot、LegacyEvent の一意インデックスを確認します。アプリと同じ接続ユーザーで [VerifyOperationHistory.sql](../SalesManagement_SysDev/Data/Database/VerifyOperationHistory.sql) を実行すると、必要な列・制約・インデックス・権限を読み取り専用で確認できます。結果の `Value` が `0` なら準備完了、`1` はスキーマの不足または不一致、`2` は参照または追加の権限不足です。権限が不足している場合は、DB 所有者にアプリの接続ユーザーの `SELECT` と `INSERT` を確認してもらいます。

作業後はクエリウィンドウを閉じ、ログイン画面で「接続を再試行」を押してください。アプリで既存履歴を表示できることと、開発用データの操作が成功して履歴が 1 件増えることを確認します。登録エラーから復旧した場合は、再登録前に受注一覧で対象がすでに保存されていないか確認します。更新に失敗した場合はバックアップを保全し、DB 担当に結果を共有してください。新しい操作履歴が作成された後にテーブルを削除すると監査記録が失われます。

## 隔離テスト

```powershell
dotnet build tests/OperationHistoryChecks -m:1 -p:UseAppHost=false -o .tmp/operation-history-check
dotnet .tmp/operation-history-check/OperationHistoryChecks.dll
```

テストは指定 LocalDB インスタンスに一意の SalesManagement_OperationHistoryChecks_ カタログを作成し、合成データを用いて検証します。別の LocalDB インスタンスを指定するにはコマンド末尾に `-- '(localdb)\インスタンス名'` を追加します。後処理では作成した検証カタログのみ削除します。
