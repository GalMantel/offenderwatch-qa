using System.Text;

namespace TestPlatform.Api.Services;

public record Defect(string Id, string Title, string Severity, string Status, string? Requirement);

/// <summary>
/// The defect list with severities, read from the SAME file the Part 4 dashboard uses
/// (automation/docs/bugs.csv; setting Verdict:BugsCsv). One source of truth for defects:
/// the platform does not keep a second copy that could drift from the bug reports.
/// </summary>
public class DefectRegister(IConfiguration config, IWebHostEnvironment host)
{
    public string Path { get; } = System.IO.Path.GetFullPath(System.IO.Path.Combine(
        host.ContentRootPath, config["Verdict:BugsCsv"] ?? "../../../automation/docs/bugs.csv"));

    /// <summary>The defects, or null if the file is missing (the verdict then says so).</summary>
    public IReadOnlyList<Defect>? Load()
    {
        if (!File.Exists(Path)) return null;
        var rows = File.ReadAllLines(Path, Encoding.UTF8).Where(l => l.Trim().Length > 0).Select(ParseCsvLine).ToList();
        if (rows.Count == 0) return [];
        var header = rows[0].Select(h => h.Trim()).ToList();
        int Col(string name) => header.FindIndex(h => h.Equals(name, StringComparison.OrdinalIgnoreCase));
        int id = Col("ID"), title = Col("Title"), severity = Col("Severity"), status = Col("Status"), req = Col("Requirement");
        string Get(List<string> r, int i) => i >= 0 && i < r.Count ? r[i].Trim() : "";

        return rows.Skip(1)
            .Where(r => Get(r, id).Length > 0)
            .Select(r => new Defect(Get(r, id), Get(r, title), Get(r, severity),
                Get(r, status) is { Length: > 0 } s ? NormaliseStatus(s) : "Open", Get(r, req)))
            .ToList();
    }

    /// <summary>
    /// Maps spelling variants onto Open / Fixed / Retest / Closed. As in Part 4
    /// (generate_dashboard.py), only "Closed" counts as resolved for the verdict.
    /// </summary>
    private static string NormaliseStatus(string value)
    {
        var v = value.Trim().ToLowerInvariant();
        if (v.StartsWith("clos") || v == "verified") return "Closed";
        if (v.StartsWith("retest") || v == "ready for retest") return "Retest";
        if (v.StartsWith("fix") || v == "resolved") return "Fixed";
        return "Open";
    }

    /// <summary>Minimal RFC 4180 line parser: commas, double quotes, "" inside quotes.</summary>
    private static List<string> ParseCsvLine(string line)
    {
        var fields = new List<string>();
        var current = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < line.Length; i++)
        {
            var c = line[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { current.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else current.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { fields.Add(current.ToString()); current.Clear(); }
            else current.Append(c);
        }
        fields.Add(current.ToString());
        return fields;
    }
}
