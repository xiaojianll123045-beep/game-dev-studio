using Godot;
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

internal static class LooseData
{
    private const string WindowsExecutable = "GameTycoon.exe";
    private const string LayoutMarker = "game-tycoon-layout.txt";
    private const string EmbeddedLayout = "game-tycoon/windows-embedded/1";

    internal static string InstallRoot => ResolveInstallRoot(OS.GetExecutablePath(), OS.HasFeature("editor"),
        File.Exists, ReadLayoutMarker);

    internal static string ResolveInstallRoot(string executablePath, bool editor, Func<string, bool> fileExists,
        Func<string, string> readMarker)
    {
        string dir = Path.GetDirectoryName(executablePath) ?? throw new InvalidOperationException("Missing executable directory");
        if (editor || !Path.GetFileName(dir).Equals("data", StringComparison.OrdinalIgnoreCase) ||
            Path.GetDirectoryName(dir) is not { } parent) return dir;

        if (fileExists(Path.Combine(dir, "project.binary"))) return parent;

        string marker = Path.Combine(parent, LayoutMarker);
        if (Path.GetFileName(executablePath).Equals(WindowsExecutable, StringComparison.OrdinalIgnoreCase) &&
            fileExists(Path.Combine(parent, WindowsExecutable)) && fileExists(marker) &&
            string.Equals(readMarker(marker)?.TrimEnd('\r', '\n'), EmbeddedLayout, StringComparison.Ordinal)) return parent;

        return dir;
    }

    private static string ReadLayoutMarker(string path)
    {
        try { return File.ReadAllText(path, Utf8Strict); }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
        catch (DecoderFallbackException) { return null; }
    }

    private static readonly Encoding Utf8Strict = new UTF8Encoding(false, true);

    internal static string PathFor(string relative)
    {
        if (string.IsNullOrWhiteSpace(relative))
            throw new ArgumentException("资源相对路径不能为空。", nameof(relative));
        if (relative.IndexOfAny(new[] { '\0', '*', '?' }) >= 0)
            throw new ArgumentException("资源路径包含非法字符。", nameof(relative));
        var normalized = relative.Replace('\\', '/');
        if (Path.IsPathRooted(normalized) || normalized.StartsWith("/", StringComparison.Ordinal))
            throw new ArgumentException("资源路径必须是 data 目录下的相对路径。", nameof(relative));
        var basePath = OS.HasFeature("editor")
            ? ProjectSettings.GlobalizePath("res://")
            : InstallRoot;
        var dataRoot = Path.GetFullPath(Path.Combine(basePath, "data"));
        var candidate = Path.GetFullPath(Path.Combine(dataRoot, normalized));
        var rootPrefix = dataRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        if (!candidate.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(candidate, dataRoot, StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("资源路径越出 data 目录。", nameof(relative));
        return candidate;
    }

    internal static bool Exists(string relative) => File.Exists(PathFor(relative));

    internal static string ReadText(string relative)
    {
        var path = PathFor(relative);
        try
        {
            using var reader = new StreamReader(path, Utf8Strict, detectEncodingFromByteOrderMarks: true);
            return reader.ReadToEnd();
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException($"资源文件不是有效的 UTF-8：{relative}", ex);
        }
        catch (IOException ex)
        {
            throw new IOException($"读取资源文件失败：{relative}", ex);
        }
    }

    internal static IEnumerable<(int Line, string[] Fields)> Csv(string relative)
    {
        var text = ReadText(relative);
        var fields = new List<string>();
        var field = new StringBuilder();
        var line = 1;
        var recordLine = 1;
        var inQuotes = false;
        var afterQuote = false;
        var sawData = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            sawData = true;
            if (inQuotes)
            {
                if (ch == '"')
                {
                    if (i + 1 < text.Length && text[i + 1] == '"') { field.Append('"'); i++; }
                    else { inQuotes = false; afterQuote = true; }
                }
                else { field.Append(ch); if (ch == '\n') line++; }
                continue;
            }
            if (afterQuote)
            {
                if (ch == ',') { fields.Add(field.ToString()); field.Clear(); afterQuote = false; }
                else if (ch == '\r') { if (i + 1 < text.Length && text[i + 1] == '\n') i++; fields.Add(field.ToString()); field.Clear(); afterQuote = false; var result = fields.ToArray(); fields.Clear(); line++; recordLine = line; yield return (recordLine - 1, result); }
                else if (ch == '\n') { fields.Add(field.ToString()); field.Clear(); afterQuote = false; var result = fields.ToArray(); fields.Clear(); line++; recordLine = line; yield return (recordLine - 1, result); }
                else throw new FormatException($"CSV 格式错误（{relative}，第 {line} 行）：引号后只能出现逗号或换行。" );
                continue;
            }
            if (ch == '"' && field.Length == 0) inQuotes = true;
            else if (ch == ',') { fields.Add(field.ToString()); field.Clear(); }
            else if (ch == '\r' || ch == '\n')
            {
                if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                fields.Add(field.ToString()); field.Clear(); var result = fields.ToArray(); fields.Clear(); var emittedLine = recordLine; line++; recordLine = line; yield return (emittedLine, result);
            }
            else field.Append(ch);
        }
        if (inQuotes) throw new FormatException($"CSV 格式错误（{relative}，第 {recordLine} 行）：引号未闭合。" );
        if (afterQuote || fields.Count > 0 || field.Length > 0 || (sawData && !text.EndsWith("\n", StringComparison.Ordinal) && !text.EndsWith("\r", StringComparison.Ordinal)))
        {
            if (afterQuote) { fields.Add(field.ToString()); field.Clear(); } else fields.Add(field.ToString());
            yield return (recordLine, fields.ToArray());
        }
    }
}
