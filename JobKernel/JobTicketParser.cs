using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace DeskTodoWidget.JobKernel;

public sealed record TicketParse(IReadOnlyList<JobDraft> Drafts, string? FailureReason, string Excerpt);

public static class JobTicketParser
{
    const int MaxBytes = 1_048_576;
    const long MaxZipBytes = 512L * 1024 * 1024;
    const int MaxListedNames = 20_000;
    static readonly Regex DateToken = new(@"\d{4}[-/.]\d{1,2}[-/.]\d{1,2}", RegexOptions.Compiled);
    static readonly Regex ChineseDateToken = new(@"(?<y>\d{4})\s*年\s*(?<m>\d{1,2})\s*月\s*(?<d>\d{1,2})\s*[日号]?", RegexOptions.Compiled);
    static readonly Regex FileCountToken = new(@"\d+", RegexOptions.Compiled);

    static readonly Dictionary<string, string> Keys = new(StringComparer.OrdinalIgnoreCase)
    {
        ["客户"] = "client", ["客户名"] = "client", ["client"] = "client", ["customer"] = "client", ["account"] = "client",
        ["来源"] = "source", ["渠道"] = "source", ["source"] = "source", ["channel"] = "source",
        ["语对"] = "pair", ["语言对"] = "pair", ["语种"] = "pair", ["语言"] = "pair", ["pair"] = "pair", ["languages"] = "pair", ["locale"] = "pair", ["locales"] = "pair",
        ["源语言"] = "src_lang", ["源语种"] = "src_lang", ["source_lang"] = "src_lang", ["sourcelang"] = "src_lang", ["src"] = "src_lang",
        ["目标语言"] = "tgt_lang", ["目标语种"] = "tgt_lang", ["target_lang"] = "tgt_lang", ["targetlang"] = "tgt_lang", ["tgt"] = "tgt_lang",
        ["量"] = "volume", ["字数"] = "volume", ["词数"] = "volume", ["字符数"] = "volume", ["volume"] = "volume", ["words"] = "volume", ["wordcount"] = "volume", ["word_count"] = "volume", ["chars"] = "volume",
        ["文件数"] = "files", ["文件数量"] = "files", ["files"] = "files", ["filecount"] = "files", ["file_count"] = "files",
        ["窗口起"] = "start", ["开始"] = "start", ["起期"] = "start", ["start"] = "start", ["window_start"] = "start",
        ["窗口止"] = "end", ["结束"] = "end", ["止期"] = "end", ["end"] = "end", ["window_end"] = "end",
        ["截止"] = "due", ["交付"] = "due", ["交付日"] = "due", ["交付日期"] = "due", ["due"] = "due", ["deadline"] = "due", ["delivery"] = "due", ["eta"] = "due",
        ["项目"] = "project", ["项目名"] = "project", ["project"] = "project", ["project_name"] = "project",
        ["缺文件"] = "missing", ["缺少"] = "missing", ["缺件"] = "missing", ["待补"] = "missing", ["missing"] = "missing", ["missing_files"] = "missing",
        ["已到"] = "received", ["已收"] = "received", ["已收文件"] = "received", ["received"] = "received", ["received_files"] = "received"
    };

    public static TicketParse ParsePath(string path)
    {
        if (Directory.Exists(path)) return ParseFolder(path);
        if (!File.Exists(path)) return Fail(path, "找不到这个文件。");
        var info = new FileInfo(path);
        if (string.Equals(info.Extension, ".zip", StringComparison.OrdinalIgnoreCase))
        {
            if (info.Length > MaxZipBytes) return Fail(path, "压缩包过大，没有自动写成待办。");
            return ParseZip(path);
        }
        if (info.Length > MaxBytes) return Fail(path, "文件过大，没有自动写成待办。");
        string text;
        try
        {
            text = File.ReadAllText(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Fail(path, "文件读不出来。没有写成待办。");
        }
        if (text.Contains('\0')) return Fail(Path.GetFileName(path), "文件像是二进制，没有当成作业条。");
        var parsed = ParseText(text, path);
        return parsed;
    }

    public static TicketParse ParseText(string? text, string origin)
    {
        text ??= "";
        if (text.Contains('\0')) return Fail(origin, "文件像是二进制，没有当成作业条。");
        var excerpt = ExcerptOf(text);
        var lines = SplitLines(text);
        if (lines.Count == 0) return new TicketParse([], "空文件，没有可识别的作业条。", excerpt);

        var extension = Path.GetExtension(origin ?? "");
        var first = lines[0];
        if (TryDetectDelimiter(first, extension, out var delimiter))
        {
            var fromTable = ParseDelimited(lines, origin ?? "", delimiter);
            return fromTable.Drafts.Count == 0 && fromTable.FailureReason is null
                ? new TicketParse([], "没有可确认的作业条。未写入个人待办。", excerpt)
                : fromTable with { Excerpt = excerpt };
        }

        var drafts = ParseKeyValueBlocks(lines);
        if (drafts.Count == 0)
            return new TicketParse([], "这不是作业条：没有客户、语对、数量或窗口。未写入个人待办。", excerpt);
        return new TicketParse(drafts, null, excerpt);
    }

    static bool TryDetectDelimiter(string firstLine, string extension, out char delimiter)
    {
        if (firstLine.Contains('\t') && (LooksLikeHeader(firstLine, '\t') || extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase)))
        {
            delimiter = '\t';
            return true;
        }
        if (extension.Equals(".tsv", StringComparison.OrdinalIgnoreCase))
        {
            delimiter = '\t';
            return true;
        }
        if (!firstLine.Contains(':') && !firstLine.Contains('：') && firstLine.Contains(';') && LooksLikeHeader(firstLine, ';') && !LooksLikeHeader(firstLine, ','))
        {
            delimiter = ';';
            return true;
        }
        var csvLike = extension.Equals(".csv", StringComparison.OrdinalIgnoreCase) || firstLine.Contains(',');
        if (csvLike && (LooksLikeHeader(firstLine, ',') || extension.Equals(".csv", StringComparison.OrdinalIgnoreCase)))
        {
            delimiter = ',';
            return true;
        }
        delimiter = ',';
        return false;
    }

    static TicketParse ParseFolder(string path)
    {
        string[] files;
        try
        {
            files = Directory.GetFiles(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return Fail(path, "文件夹读不出来。没有写成待办。");
        }

        var tickets = files.Where(IsTicketName).ToArray();
        if (tickets.Length > 0)
        {
            var drafts = new List<JobDraft>();
            var failures = new List<string>();
            foreach (var ticket in tickets)
            {
                var parsed = ParsePath(ticket);
                if (parsed.Drafts.Count > 0) drafts.AddRange(parsed.Drafts);
                else failures.Add(Path.GetFileName(ticket) + "：" + (parsed.FailureReason ?? "没有识别。"));
            }
            if (drafts.Count > 0) return new TicketParse(drafts, null, Path.GetFileName(path));
            return Fail(path, string.Join(" ", failures));
        }

        var tables = files.Where(file => file.EndsWith(".csv", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".tsv", StringComparison.OrdinalIgnoreCase)).ToArray();
        if (tables.Length > 0)
        {
            var drafts = new List<JobDraft>();
            string? failure = null;
            foreach (var table in tables)
            {
                var parsed = ParsePath(table);
                if (parsed.Drafts.Count > 0) drafts.AddRange(parsed.Drafts);
                else failure ??= parsed.FailureReason;
            }
            if (drafts.Count > 0) return new TicketParse(drafts, null, Path.GetFileName(path));
            return Fail(path, failure ?? "没有可确认的作业条。未写入个人待办。");
        }

        var allNames = files.Select(Path.GetFileName).Where(name => !string.IsNullOrWhiteSpace(name) && !name.StartsWith('.')).Select(name => name!).ToList();
        if (allNames.Count == 0) return Fail(path, "空文件夹，没有可识别的作业条或文件。");
        var draft = new JobDraft
        {
            Source = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
            FileCount = allNames.Count,
            VolumeText = $"{allNames.Count} 个文件",
            ReceivedFiles = allNames.Take(40).ToList()
        };
        return new TicketParse([draft], null, draft.Source);
    }

    static TicketParse ParseZip(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            var allNames = archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name) && !entry.FullName.EndsWith('/'))
                .Select(entry => Path.GetFileName(entry.FullName))
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (allNames.Count == 0) return Fail(path, "压缩包是空的。没有写成待办。");
            var draft = new JobDraft
            {
                Source = Path.GetFileName(path),
                FileCount = allNames.Count,
                VolumeText = $"{allNames.Count} 个压缩包内文件",
                ReceivedFiles = allNames.Take(40).ToList()
            };
            return new TicketParse([draft], null, Path.GetFileName(path));
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            return Fail(path, "压缩包打不开。没有写成待办。");
        }
    }

    static TicketParse ParseDelimited(List<string> lines, string origin, char delimiter)
    {
        var header = SplitDelimited(lines[0], delimiter);
        var mapped = header.Select(MapHeader).ToList();
        var known = mapped.Count(key => key is not null);
        if (known == 0)
            return new TicketParse([], "这不是作业条：没有客户、语对、数量或窗口。未写入个人待办。", ExcerptOf(string.Join("\n", lines)));

        var drafts = new List<JobDraft>();
        for (var index = 1; index < lines.Count; index++)
        {
            if (string.IsNullOrWhiteSpace(lines[index])) continue;
            var cells = SplitDelimited(lines[index], delimiter);
            var draft = new JobDraft();
            string srcLang = "", tgtLang = "";
            for (var cell = 0; cell < mapped.Count && cell < cells.Count; cell++)
            {
                if (mapped[cell] is { } key) Apply(draft, key, cells[cell], ref srcLang, ref tgtLang);
            }
            FinalizeLanguagePair(draft, srcLang, tgtLang);
            if (draft.HasSignal) drafts.Add(draft);
        }
        if (drafts.Count == 0)
            return new TicketParse([], "没有可确认的作业条。未写入个人待办。", ExcerptOf(string.Join("\n", lines)));
        return new TicketParse(drafts, null, Path.GetFileName(origin));
    }

    static List<JobDraft> ParseKeyValueBlocks(List<string> lines)
    {
        var blocks = new List<List<string>>();
        var current = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (IsBlockSeparator(line))
            {
                if (current.Count > 0) { blocks.Add(current); current = []; }
                continue;
            }
            if (line.StartsWith("desk-todo-job", StringComparison.OrdinalIgnoreCase))
            {
                if (current.Count > 0) { blocks.Add(current); current = []; }
                continue;
            }
            current.Add(line);
        }
        if (current.Count > 0) blocks.Add(current);

        var results = new List<JobDraft>();
        foreach (var block in blocks)
        {
            var draft = ParseKeyValues(block);
            if (draft.HasSignal) results.Add(draft);
        }
        return results;
    }

    static bool IsBlockSeparator(string line)
        => line.Length >= 3 && (line.All(ch => ch == '-') || line.All(ch => ch == '='));

    static JobDraft ParseKeyValues(List<string> lines)
    {
        var draft = new JobDraft();
        string srcLang = "", tgtLang = "";
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.StartsWith("desk-todo-job", StringComparison.OrdinalIgnoreCase)) continue;
            var split = line.IndexOfAny([':', '：']);
            if (split <= 0) continue;
            var key = line[..split].Trim();
            var value = line[(split + 1)..].Trim();
            if (key.Equals("窗口", StringComparison.OrdinalIgnoreCase) || key.Equals("window", StringComparison.OrdinalIgnoreCase))
            {
                ApplyWindow(draft, value);
                continue;
            }
            if (Keys.TryGetValue(key, out var mapped)) Apply(draft, mapped, value, ref srcLang, ref tgtLang);
        }
        FinalizeLanguagePair(draft, srcLang, tgtLang);
        return draft;
    }

    static void FinalizeLanguagePair(JobDraft draft, string srcLang, string tgtLang)
    {
        if (!string.IsNullOrWhiteSpace(draft.LanguagePair)) return;
        srcLang = srcLang.Trim();
        tgtLang = tgtLang.Trim();
        if (srcLang.Length > 0 && tgtLang.Length > 0)
            draft.LanguagePair = $"{srcLang} > {tgtLang}";
        else if (tgtLang.Length > 0)
            draft.LanguagePair = tgtLang;
        else if (srcLang.Length > 0)
            draft.LanguagePair = srcLang;
    }

    static void ApplyWindow(JobDraft draft, string value)
    {
        var dates = ReadDates(value);
        if (dates.Count >= 2)
        {
            draft.WindowStart = dates[0];
            draft.WindowEnd = dates[1];
        }
        else if (dates.Count == 1)
        {
            draft.WindowEnd = dates[0];
        }
    }

    static void Apply(JobDraft draft, string key, string value, ref string srcLang, ref string tgtLang)
    {
        value = value.Trim();
        switch (key)
        {
            case "client": draft.Client = value; break;
            case "source": draft.Source = value; break;
            case "pair": draft.LanguagePair = value; break;
            case "src_lang": srcLang = value; break;
            case "tgt_lang": tgtLang = value; break;
            case "volume": draft.VolumeText = value; break;
            case "files": draft.FileCount = ReadCount(value); break;
            case "start":
                if (FirstDate(value) is { } start) draft.WindowStart = start;
                break;
            case "window":
                ApplyWindow(draft, value);
                break;
            case "end":
            case "due":
                if (FirstDate(value) is { } end) draft.WindowEnd = end;
                break;
            case "project": draft.Project = value; break;
            case "missing": draft.MissingFiles.AddRange(SplitNames(value)); break;
            case "received": draft.ReceivedFiles.AddRange(SplitNames(value)); break;
        }
    }

    static DateTime? FirstDate(string value)
    {
        var dates = ReadDates(value);
        return dates.Count == 0 ? null : dates[0];
    }

    static int? ReadCount(string value)
    {
        var match = FileCountToken.Match(value);
        return match.Success && int.TryParse(match.Value, NumberStyles.None, CultureInfo.InvariantCulture, out var count) ? count : null;
    }

    static List<DateTime> ReadDates(string value)
    {
        var candidates = new List<(int Index, DateTime Date)>();
        foreach (Match match in DateToken.Matches(value))
        {
            var token = match.Value.Replace('/', '-').Replace('.', '-');
            if (DateTime.TryParseExact(token, "yyyy-M-d", CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                || DateTime.TryParse(match.Value, CultureInfo.GetCultureInfo("zh-CN"), DateTimeStyles.None, out parsed)
                || DateTime.TryParse(match.Value, CultureInfo.InvariantCulture, DateTimeStyles.None, out parsed))
                candidates.Add((match.Index, parsed.Date));
        }
        foreach (Match match in ChineseDateToken.Matches(value))
        {
            if (int.TryParse(match.Groups["y"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
                && int.TryParse(match.Groups["m"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var month)
                && int.TryParse(match.Groups["d"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out var day)
                && year is >= 1 and <= 9999 && month is >= 1 and <= 12 && day >= 1 && day <= DateTime.DaysInMonth(year, month))
            {
                candidates.Add((match.Index, new DateTime(year, month, day)));
            }
        }
        return candidates.OrderBy(item => item.Index).Select(item => item.Date).ToList();
    }

    static IEnumerable<string> SplitNames(string value)
        => value.Split([',', '，', ';', '；', '、'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    static string? MapHeader(string cell)
    {
        var key = cell.Trim().TrimStart('\uFEFF');
        if (key.Equals("窗口", StringComparison.OrdinalIgnoreCase) || key.Equals("window", StringComparison.OrdinalIgnoreCase))
            return "window";
        return Keys.TryGetValue(key, out var mapped) ? mapped : null;
    }

    static bool LooksLikeHeader(string line, char delimiter)
    {
        var cells = SplitDelimited(line, delimiter);
        return cells.Count >= 2 && cells.Any(cell => MapHeader(cell) is not null || IsTitleHeader(cell));
    }

    static bool IsTitleHeader(string cell)
    {
        var key = cell.Trim().TrimStart('\uFEFF');
        return key is "标题" or "日期" or "备注" or "title" or "date" or "note" or "notes";
    }

    static bool IsTicketName(string path)
    {
        var name = Path.GetFileName(path);
        return name.Equals("作业条.txt", StringComparison.OrdinalIgnoreCase)
               || name.Equals("job.txt", StringComparison.OrdinalIgnoreCase)
               || name.EndsWith(".job.txt", StringComparison.OrdinalIgnoreCase);
    }

    public static IReadOnlyList<string> ListNames(string target)
    {
        if (Directory.Exists(target))
        {
            var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true };
            return Directory.EnumerateFiles(target, "*", options)
                .Select(Path.GetFileName)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .Select(name => name!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Take(MaxListedNames)
                .ToList();
        }
        if (File.Exists(target) && target.EndsWith(".zip", StringComparison.OrdinalIgnoreCase))
        {
            try
            {
                using var archive = ZipFile.OpenRead(target);
                return archive.Entries.Where(entry => !string.IsNullOrEmpty(entry.Name))
                    .Select(entry => Path.GetFileName(entry.FullName))
                    .Where(name => !string.IsNullOrWhiteSpace(name))
                    .Select(name => name!)
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Take(MaxListedNames)
                    .ToList();
            }
            catch (Exception exception) when (exception is InvalidDataException or IOException or UnauthorizedAccessException)
            {
                throw new InvalidOperationException("压缩包已损坏或无法读取，无法执行交付核对。", exception);
            }
        }
        return [];
    }

    static List<string> SplitLines(string text)
        => text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Select(line => line.TrimEnd()).Where(line => !string.IsNullOrWhiteSpace(line)).ToList();

    static List<string> SplitDelimited(string line, char delimiter)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var index = 0; index < line.Length; index++)
        {
            var ch = line[index];
            if (quoted)
            {
                if (ch == '"' && index + 1 < line.Length && line[index + 1] == '"') { cell.Append('"'); index++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
                continue;
            }
            if (ch == '"') { quoted = true; continue; }
            if (ch == delimiter) { cells.Add(cell.ToString()); cell.Clear(); continue; }
            cell.Append(ch);
        }
        cells.Add(cell.ToString());
        return cells;
    }

    static string ExcerptOf(string text)
    {
        var flat = text.Replace("\r\n", "\n").Replace('\r', '\n').Replace('\n', ' ').Trim();
        return flat.Length <= 240 ? flat : flat[..240];
    }

    static TicketParse Fail(string origin, string reason)
        => new([], reason, Path.GetFileName(origin));
}
