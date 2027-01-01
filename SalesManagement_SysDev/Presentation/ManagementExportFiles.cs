using System.IO;
using System.Diagnostics;
using System.Security;
using Microsoft.Data.SqlClient;
using System.Text;
using System.Windows;
using Microsoft.Win32;

namespace SalesManagement_SysDev;

internal static class ManagementExportFiles
{
    internal static string Extension(OrderExportFormat format) => format switch
    {
        OrderExportFormat.Excel => ".xlsx",
        OrderExportFormat.Pdf => ".pdf",
        OrderExportFormat.Csv => ".csv",
        _ => throw new OrderExportException("Excel、PDF、CSV のいずれかを選んでください。")
    };

    internal static string FormatName(OrderExportFormat format) => format == OrderExportFormat.Excel ? "Excel" : format.ToString().ToUpperInvariant();

    internal static string ValidatePath(string path, OrderExportFormat format)
    {
        var extension = Extension(format);
        if (!Path.IsPathFullyQualified(path) || Path.GetFileName(path).IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            throw new OrderExportException("有効な保存場所とファイル名を指定してください。");
        if (!string.Equals(extension, Path.GetExtension(path), StringComparison.OrdinalIgnoreCase))
            throw new OrderExportException($"選択した形式の拡張子（{extension}）をファイル名に指定してください。");
        return Path.GetFullPath(path);
    }


    internal static async Task WriteAtomicallyAsync(string destination, bool overwrite, Func<Stream, Task> write,
        Action beforeCommit, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var temporary = Path.Combine(Path.GetDirectoryName(destination)!, $".{Guid.NewGuid():N}.tmp");
        var created = false;
        try
        {
            await using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536,
                FileOptions.Asynchronous | FileOptions.SequentialScan))
            {
                created = true;
                await write(stream).ConfigureAwait(false);
                await stream.FlushAsync(token).ConfigureAwait(false);
            }
            beforeCommit();
            token.ThrowIfCancellationRequested();
            File.Move(temporary, destination, overwrite);
            created = false;
        }
        finally
        {
            if (created)
            {
                try { File.Delete(temporary); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
    }


    internal static string ErrorMessage(Exception error, string entity = "受注データ") => error switch
    {
        OrderExportException => error.Message,
        DirectoryNotFoundException => "保存先のフォルダーが見つかりません。別の保存先を指定してください。",
        PathTooLongException => "ファイル名または保存先のパスが長すぎます。短い名前を指定してください。",
        UnauthorizedAccessException or SecurityException => "保存先に書き込めません。既存のファイルを開いている場合は閉じ、保存先の権限を確認してください。",
        IOException io when (io.HResult & 0xffff) is 32 or 33 => "ファイルを別のアプリで使用しています。閉じてから保存し直してください。",
        IOException io when (io.HResult & 0xffff) is 39 or 112 => "保存先の空き容量が不足しています。空き容量を確認してください。",
        IOException io when (io.HResult & 0xffff) is 80 or 183 => "同じ名前のファイルが作成されました。名前を変更するか、保存し直してください。",
        IOException => "ファイルを書き込めませんでした。保存先とファイルの状態を確認してください。",
        SqlException => $"{entity}を取得できませんでした。データベースの接続を確認してください。",
        _ => "保存処理でエラーが発生しました。表示中の一覧から保存し直してください。"
    };

    internal static void OpenPath(string path) { using var process = Process.Start(new ProcessStartInfo(path) { UseShellExecute = true }); }

    internal static (string Path, bool Overwrite)? ChooseFile(Window owner, string title, string filename,
        OrderExportFormat format, string? directory = null)
    {
        var extension = Extension(format);
        var picker = new SaveFileDialog { Title = title, FileName = filename, DefaultExt = extension,
            Filter = $"{FormatName(format)} ファイル (*{extension})|*{extension}",
            AddExtension = true, CheckPathExists = true, OverwritePrompt = true, ValidateNames = true };
        if (directory != null && Path.IsPathFullyQualified(directory)) picker.InitialDirectory = directory;
        var overwrite = false;
        picker.FileOk += (_, _) => overwrite = File.Exists(picker.FileName);
        return picker.ShowDialog(owner) == true ? (ValidatePath(picker.FileName, format), overwrite) : null;
    }

    internal static async IAsyncEnumerable<ReportCell[]> AsAsyncRows(IEnumerable<ReportCell[]> rows)
    {
        foreach (var row in rows) { yield return row; }
        await Task.CompletedTask;
    }

    internal static async Task WriteCsvAsync(Stream stream, IReadOnlyList<string> headers, IAsyncEnumerable<ReportCell[]> rows, CancellationToken token)
    {
        await using var writer = new StreamWriter(stream, new UTF8Encoding(true), 8192, leaveOpen: true);
        await WriteCsvRowsAsync(writer, headers, rows, token);
        await writer.FlushAsync(token);
    }

    internal static async Task WriteCsvRowsAsync(TextWriter writer, IReadOnlyList<string> headers,
        IAsyncEnumerable<ReportCell[]> rows, CancellationToken token)
    {
        await writer.WriteLineAsync(string.Join(",", headers).AsMemory(), token);
        await foreach (var row in rows.WithCancellation(token).ConfigureAwait(false))
        {
            token.ThrowIfCancellationRequested();
            await writer.WriteLineAsync(string.Join(",", row.Select(cell => cell.Number.HasValue || !cell.QuoteText ? cell.Text : SpreadsheetCsv.EscapeText(cell.Text))).AsMemory(), token);
        }
    }
}
