using System.Globalization;
using System.Text;

namespace DeskTodoWidget.Services;

internal static class ItemImport
{
    internal sealed record Row(string Title, DateTime? Due, string Note);
    internal sealed record Preview(IReadOnlyList<Row> Rows, int Skipped);

    internal static Preview Parse(string csv)
    {
        var rows = new List<Row>();
        var skipped = 0;
        var records = ParseRecords((csv ?? "").TrimStart('\uFEFF').Replace("\r\n", "\n").Replace('\r', '\n'));
        var start = 0;
        var titleCol = 0;
        var dueCol = 1;
        var noteCol = 2;
        if (records.Count > 0 && records[0].Any(c => c.Contains("标题")))
        {
            var headers = records[0].Select(cell => cell.Trim().TrimStart('\uFEFF')).ToList();
            var idxTitle = headers.FindIndex(h => h is "标题" or "Title");
            var idxDue = headers.FindIndex(h => h is "截止日期" or "截止" or "日期" or "Due" or "DueDate");
            var idxNote = headers.FindIndex(h => h is "备注" or "Notes" or "Note");
            if (idxTitle >= 0) titleCol = idxTitle;
            if (idxDue >= 0) dueCol = idxDue;
            if (idxNote >= 0) noteCol = idxNote;
            start = 1;
        }
        for (var i = start; i < records.Count; i++)
        {
            var cells = records[i];
            if (cells.All(string.IsNullOrWhiteSpace)) continue;
            var title = cells.Count > titleCol ? cells[titleCol].Trim() : "";
            if (title.Length == 0 || title.Length > 200)
            {
                skipped++;
                continue;
            }
            DateTime? due = null;
            if (cells.Count > dueCol && cells[dueCol].Trim().Length > 0)
            {
                var rawDue = cells[dueCol].Trim();
                if (!DateTime.TryParse(rawDue, CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsed)
                    && !DateTime.TryParse(rawDue, out parsed))
                {
                    skipped++;
                    continue;
                }
                due = parsed.Date;
            }
            rows.Add(new Row(title, due, cells.Count > noteCol ? cells[noteCol].Trim() : ""));
        }
        return new Preview(rows, skipped);
    }

    private static List<List<string>> ParseRecords(string text)
    {
        var records = new List<List<string>>();
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var ch = text[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
            }
            else if (ch == '"' && cell.Length == 0)
            {
                quoted = true;
            }
            else if (ch == ',')
            {
                cells.Add(cell.ToString());
                cell.Clear();
            }
            else if (ch == '\n')
            {
                cells.Add(cell.ToString());
                cell.Clear();
                records.Add(cells);
                cells = new List<string>();
            }
            else
            {
                cell.Append(ch);
            }
        }
        if (cell.Length > 0 || cells.Count > 0)
        {
            cells.Add(cell.ToString());
            records.Add(cells);
        }
        return records;
    }

    private static List<string> Split(string line)
    {
        var cells = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var ch = line[i];
            if (quoted)
            {
                if (ch == '"' && i + 1 < line.Length && line[i + 1] == '"') { cell.Append('"'); i++; }
                else if (ch == '"') quoted = false;
                else cell.Append(ch);
                continue;
            }
            if (ch == '"') { quoted = true; continue; }
            if (ch == ',') { cells.Add(cell.ToString()); cell.Clear(); continue; }
            cell.Append(ch);
        }
        cells.Add(cell.ToString());
        return cells;
    }
}
