using GeminiCodingAgent.Application.Interfaces.Knowledge;

namespace GeminiCodingAgent.Application.Features.Knowledge;

/// <summary>Splits text into overlapping windows of lines (spec §6.6: ~60 lines with 10 lines overlap).</summary>
public static class LineWindowChunker
{
    /// <param name="lines">All lines of the file.</param>
    /// <param name="first">First line to cover (1-based).</param>
    /// <param name="last">Last line to cover (inclusive).</param>
    public static List<CodeChunk> Chunk(
        IReadOnlyList<string> lines, int first, int last, int windowLines, int overlapLines, int maxChars, string? symbol = null)
    {
        var chunks = new List<CodeChunk>();
        windowLines = Math.Max(5, windowLines);
        overlapLines = Math.Clamp(overlapLines, 0, windowLines - 1);
        first = Math.Max(1, first);
        last = Math.Min(lines.Count, last);
        var start = first;
        while (start <= last)
        {
            var end = Math.Min(last, start + windowLines - 1);
            AddTrimmed(chunks, lines, start, end, symbol, maxChars);
            if (end >= last)
            {
                break;
            }

            start = end - overlapLines + 1;
        }

        return chunks;
    }

    /// <summary>Adds lines <paramref name="start"/>..<paramref name="end"/> without leading/trailing blank lines, cut to <paramref name="maxChars"/>.</summary>
    public static void AddTrimmed(List<CodeChunk> chunks, IReadOnlyList<string> lines, int start, int end, string? symbol, int maxChars)
    {
        start = Math.Max(1, start);
        end = Math.Min(lines.Count, end);
        while (start <= end && string.IsNullOrWhiteSpace(lines[start - 1]))
        {
            start++;
        }

        while (end >= start && string.IsNullOrWhiteSpace(lines[end - 1]))
        {
            end--;
        }

        if (start > end)
        {
            return;
        }

        var content = string.Join('\n', Enumerable.Range(start, end - start + 1).Select(i => lines[i - 1]));
        if (content.Length > maxChars)
        {
            // Keep whole lines that fit, so the line range stays correct.
            var used = 0;
            var lastFitting = start - 1;
            for (var i = start; i <= end; i++)
            {
                used += lines[i - 1].Length + 1;
                if (used > maxChars)
                {
                    break;
                }

                lastFitting = i;
            }

            if (lastFitting < start)
            {
                chunks.Add(new CodeChunk(start, start, symbol, lines[start - 1][..maxChars]));
                if (start < end)
                {
                    AddTrimmed(chunks, lines, start + 1, end, symbol, maxChars);
                }

                return;
            }

            chunks.Add(new CodeChunk(start, lastFitting, symbol,
                string.Join('\n', Enumerable.Range(start, lastFitting - start + 1).Select(i => lines[i - 1]))));
            if (lastFitting < end)
            {
                AddTrimmed(chunks, lines, lastFitting + 1, end, symbol, maxChars);
            }

            return;
        }

        chunks.Add(new CodeChunk(start, end, symbol, content));
    }
}
