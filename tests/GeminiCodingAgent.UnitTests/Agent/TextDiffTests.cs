using GeminiCodingAgent.Application.Common;

namespace GeminiCodingAgent.UnitTests.Agent;

public sealed class TextDiffTests
{
    [Fact]
    public void Identical_texts_have_no_diff()
    {
        var diff = TextDiff.Unified("a\nb\n", "a\r\nb\r\n", "f.txt");
        Assert.False(diff.HasChanges);
        Assert.Equal(string.Empty, diff.Unified);
    }

    [Fact]
    public void Shows_a_changed_line_with_context()
    {
        var before = string.Join('\n', Enumerable.Range(1, 10).Select(i => $"line {i}")) + "\n";
        var after = before.Replace("line 5", "line five", StringComparison.Ordinal);

        var diff = TextDiff.Unified(before, after, "src/a.cs");

        Assert.Equal((1, 1), (diff.Added, diff.Removed));
        Assert.Equal(
            "--- a/src/a.cs\n+++ b/src/a.cs\n@@ -2,7 +2,7 @@\n line 2\n line 3\n line 4\n-line 5\n+line five\n line 6\n line 7\n line 8\n",
            diff.Unified);
    }

    [Fact]
    public void New_file_is_all_additions()
    {
        var diff = TextDiff.Unified(null, "a\nb\n", "new.md");
        Assert.Equal("--- /dev/null\n+++ b/new.md\n@@ -0,0 +1,2 @@\n+a\n+b\n", diff.Unified);
    }

    [Fact]
    public void Distant_changes_get_separate_hunks()
    {
        var before = string.Join('\n', Enumerable.Range(1, 30).Select(i => $"{i}"));
        var after = before.Replace("\n2\n", "\nTWO\n", StringComparison.Ordinal).Replace("\n28\n", "\nTWENTY-EIGHT\n", StringComparison.Ordinal);

        var diff = TextDiff.Unified(before, after, "n.txt");

        Assert.Equal(2, diff.Unified.Split('\n').Count(l => l.StartsWith("@@", StringComparison.Ordinal)));
        Assert.Equal((2, 2), (diff.Added, diff.Removed));
    }

    [Fact]
    public void Insertions_in_the_middle_keep_surrounding_lines()
    {
        var diff = TextDiff.Unified("a\nb\nc\n", "a\nb\nx\ny\nc\n", "f");
        Assert.Contains("@@ -1,3 +1,5 @@\n a\n b\n+x\n+y\n c\n", diff.Unified, StringComparison.Ordinal);
    }
}
