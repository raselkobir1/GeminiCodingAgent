using System.Text;

namespace GeminiCodingAgent.Application.Common;

/// <summary>Result of a line diff: unified text plus counts of added and removed lines.</summary>
public sealed record DiffResult(string Unified, int Added, int Removed)
{
    public bool HasChanges => Added > 0 || Removed > 0;
}

/// <summary>
/// Line-based unified diff. Common leading and trailing lines are skipped first, so a focused edit in a
/// large file stays cheap; if the changed middle is still too large, it is shown as a full replacement.
/// </summary>
public static class TextDiff
{
    private const int ContextLines = 3;
    private const long MaxCells = 4_000_000;

    private enum Op
    {
        Equal,
        Delete,
        Insert,
    }

    public static DiffResult Unified(string? before, string? after, string path)
    {
        var a = SplitLines(before);
        var b = SplitLines(after);
        var script = BuildScript(a, b);

        var added = script.Count(s => s.Op == Op.Insert);
        var removed = script.Count(s => s.Op == Op.Delete);
        if (added == 0 && removed == 0)
        {
            return new DiffResult(string.Empty, 0, 0);
        }

        var text = new StringBuilder();
        text.Append("--- ").Append(before is null ? "/dev/null" : "a/" + path).Append('\n');
        text.Append("+++ ").Append(after is null ? "/dev/null" : "b/" + path).Append('\n');
        AppendHunks(text, script);
        return new DiffResult(text.ToString(), added, removed);
    }

    /// <summary>Splits on \n, \r\n or \r. An empty or missing text has no lines.</summary>
    internal static string[] SplitLines(string? text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return [];
        }

        var lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Split('\n');

        // A trailing newline does not start another line.
        return lines.Length > 1 && lines[^1].Length == 0 ? lines[..^1] : lines;
    }

    private static List<(Op Op, int A, int B, string Line)> BuildScript(string[] a, string[] b)
    {
        var prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[^(suffix + 1)] == b[^(suffix + 1)])
        {
            suffix++;
        }

        var script = new List<(Op, int, int, string)>(a.Length + b.Length);
        for (var i = 0; i < prefix; i++)
        {
            script.Add((Op.Equal, i, i, a[i]));
        }

        var aMid = a[prefix..(a.Length - suffix)];
        var bMid = b[prefix..(b.Length - suffix)];
        if ((long)aMid.Length * bMid.Length > MaxCells)
        {
            script.AddRange(aMid.Select((line, i) => (Op.Delete, prefix + i, -1, line)));
            script.AddRange(bMid.Select((line, i) => (Op.Insert, -1, prefix + i, line)));
        }
        else
        {
            AppendLcsScript(script, aMid, bMid, prefix);
        }

        for (var i = 0; i < suffix; i++)
        {
            var ai = a.Length - suffix + i;
            script.Add((Op.Equal, ai, b.Length - suffix + i, a[ai]));
        }

        return script;
    }

    private static void AppendLcsScript(List<(Op, int, int, string)> script, string[] a, string[] b, int offset)
    {
        // lengths[i, j] = LCS length of a[i..] and b[j..]
        var lengths = new int[a.Length + 1, b.Length + 1];
        for (var i = a.Length - 1; i >= 0; i--)
        {
            for (var j = b.Length - 1; j >= 0; j--)
            {
                lengths[i, j] = a[i] == b[j] ? lengths[i + 1, j + 1] + 1 : Math.Max(lengths[i + 1, j], lengths[i, j + 1]);
            }
        }

        int x = 0, y = 0;
        while (x < a.Length || y < b.Length)
        {
            if (x < a.Length && y < b.Length && a[x] == b[y])
            {
                script.Add((Op.Equal, offset + x, offset + y, a[x]));
                x++;
                y++;
            }
            else if (x < a.Length && (y == b.Length || lengths[x + 1, y] >= lengths[x, y + 1]))
            {
                // Removed lines come before added ones, as in git.
                script.Add((Op.Delete, offset + x, -1, a[x]));
                x++;
            }
            else
            {
                script.Add((Op.Insert, -1, offset + y, b[y]));
                y++;
            }
        }
    }

    private static void AppendHunks(StringBuilder text, List<(Op Op, int A, int B, string Line)> script)
    {
        var changed = script.Select((s, i) => (s.Op, i)).Where(s => s.Op != Op.Equal).Select(s => s.i).ToList();
        var index = 0;
        while (index < changed.Count)
        {
            var start = Math.Max(0, changed[index] - ContextLines);
            var end = changed[index];

            // Extend the hunk while the next change is close enough to share context.
            while (index + 1 < changed.Count && changed[index + 1] - end <= ContextLines * 2)
            {
                end = changed[++index];
            }

            end = Math.Min(script.Count - 1, end + ContextLines);
            index++;

            var hunk = script.GetRange(start, end - start + 1);
            var aStart = LineNumber(script, start, isA: true);
            var bStart = LineNumber(script, start, isA: false);
            var aCount = hunk.Count(h => h.Op != Op.Insert);
            var bCount = hunk.Count(h => h.Op != Op.Delete);
            text.Append("@@ -").Append(aCount == 0 ? aStart - 1 : aStart).Append(',').Append(aCount)
                .Append(" +").Append(bCount == 0 ? bStart - 1 : bStart).Append(',').Append(bCount).Append(" @@\n");
            foreach (var h in hunk)
            {
                text.Append(h.Op switch { Op.Insert => '+', Op.Delete => '-', _ => ' ' }).Append(h.Line).Append('\n');
            }
        }
    }

    /// <summary>1-based line number in a (or b) at a script position.</summary>
    private static int LineNumber(List<(Op Op, int A, int B, string Line)> script, int position, bool isA)
    {
        var count = 0;
        for (var i = 0; i < position; i++)
        {
            if (isA ? script[i].Op != Op.Insert : script[i].Op != Op.Delete)
            {
                count++;
            }
        }

        return count + 1;
    }
}
