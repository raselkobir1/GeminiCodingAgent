using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.Application.Interfaces.Knowledge;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Application.Security;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.Extensions.Options;

namespace GeminiCodingAgent.Infrastructure.Knowledge;

/// <summary>
/// C# files are split by type and member using the Roslyn syntax tree (small neighbouring members are grouped);
/// everything else, and code outside types, uses line windows.
/// </summary>
internal sealed class RoslynCodeChunker(IOptions<KnowledgeOptions> options) : ICodeChunker
{
    private readonly KnowledgeOptions _options = options.Value;

    public IReadOnlyList<CodeChunk> Chunk(string path, string text)
    {
        var lines = TextFileDecoder.SplitLines(text);
        if (lines.Length == 0)
        {
            return [];
        }

        if (!path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
        {
            return Windows(lines, 1, lines.Length, null);
        }

        // Parsing never throws; syntax errors give a partial tree, which is still fine for chunking.
        var root = CSharpSyntaxTree.ParseText(text, path: path).GetRoot();
        var chunks = new List<CodeChunk>();
        var covered = new List<(int Start, int End)>();
        foreach (var type in root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                     .OfType<BaseTypeDeclarationSyntax>())
        {
            AddType(type, lines, chunks, covered, prefix: null);
        }

        foreach (var del in root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax)
                     .OfType<DelegateDeclarationSyntax>())
        {
            var (s, e) = LineRange(del);
            LineWindowChunker.AddTrimmed(chunks, lines, s, e, del.Identifier.Text, _options.MaxChunkChars);
            covered.Add((s, e));
        }

        // Top-level statements and other code outside types.
        foreach (var (s, e) in Gaps(covered, lines.Length))
        {
            if (Enumerable.Range(s, e - s + 1).Any(i => IsCode(lines[i - 1])))
            {
                chunks.AddRange(Windows(lines, s, e, null));
            }
        }

        return [.. chunks.OrderBy(c => c.StartLine).ThenBy(c => c.EndLine)];
    }

    private void AddType(BaseTypeDeclarationSyntax type, string[] lines, List<CodeChunk> chunks, List<(int, int)> covered, string? prefix)
    {
        var name = prefix is null ? type.Identifier.Text : prefix + "." + type.Identifier.Text;
        var (start, end) = LineRange(type);
        covered.Add((start, end));
        if (CharCount(lines, start, end) <= _options.MaxChunkChars || type is not TypeDeclarationSyntax withMembers)
        {
            LineWindowChunker.AddTrimmed(chunks, lines, start, end, name, _options.MaxChunkChars);
            return;
        }

        // The type is too big: a header chunk (declaration up to the first member), then groups of members.
        var members = withMembers.Members;
        var headerEnd = members.Count > 0 ? LineRange(members[0]).Start - 1 : end;
        LineWindowChunker.AddTrimmed(chunks, lines, start, Math.Max(start, headerEnd), name, _options.MaxChunkChars);

        var groupLimit = _options.MaxChunkChars / 2;
        var group = new List<MemberDeclarationSyntax>();
        var groupChars = 0;

        void Flush()
        {
            if (group.Count == 0)
            {
                return;
            }

            var (s, _) = LineRange(group[0]);
            var (_, e) = LineRange(group[^1]);
            var symbol = name + "." + string.Join(", ", group.Select(MemberName));
            if (symbol.Length > 200)
            {
                symbol = symbol[..200] + "…";
            }

            if (CharCount(lines, s, e) <= _options.MaxChunkChars)
            {
                LineWindowChunker.AddTrimmed(chunks, lines, s, e, symbol, _options.MaxChunkChars);
            }
            else
            {
                chunks.AddRange(Windows(lines, s, e, symbol));
            }

            group.Clear();
            groupChars = 0;
        }

        foreach (var member in members)
        {
            if (member is BaseTypeDeclarationSyntax nested)
            {
                Flush();
                AddType(nested, lines, chunks, covered, name);
                continue;
            }

            var (s, e) = LineRange(member);
            var size = CharCount(lines, s, e);
            if (groupChars + size > groupLimit)
            {
                Flush();
            }

            group.Add(member);
            groupChars += size;
        }

        Flush();
    }

    private List<CodeChunk> Windows(string[] lines, int start, int end, string? symbol) =>
        LineWindowChunker.Chunk(lines, start, end, _options.WindowLines, _options.OverlapLines, _options.MaxChunkChars, symbol);

    /// <summary>1-based lines of a node, including its doc comments and attributes.</summary>
    private static (int Start, int End) LineRange(SyntaxNode node)
    {
        var leading = node.GetLeadingTrivia().FirstOrDefault(t =>
            !t.IsKind(SyntaxKind.WhitespaceTrivia) && !t.IsKind(SyntaxKind.EndOfLineTrivia));
        var startPosition = leading == default ? node.SpanStart : leading.SpanStart;
        var tree = node.SyntaxTree;
        var start = tree.GetLineSpan(new Microsoft.CodeAnalysis.Text.TextSpan(startPosition, 0)).StartLinePosition.Line + 1;
        var end = tree.GetLineSpan(node.Span).EndLinePosition.Line + 1;
        return (start, Math.Max(start, end));
    }

    private static string MemberName(MemberDeclarationSyntax member) => member switch
    {
        MethodDeclarationSyntax m => m.Identifier.Text,
        ConstructorDeclarationSyntax c => c.Identifier.Text,
        PropertyDeclarationSyntax p => p.Identifier.Text,
        EventDeclarationSyntax ev => ev.Identifier.Text,
        BaseFieldDeclarationSyntax f => string.Join(", ", f.Declaration.Variables.Select(v => v.Identifier.Text)),
        IndexerDeclarationSyntax => "this[]",
        OperatorDeclarationSyntax o => "operator " + o.OperatorToken.Text,
        ConversionOperatorDeclarationSyntax => "conversion",
        DestructorDeclarationSyntax d => "~" + d.Identifier.Text,
        EnumMemberDeclarationSyntax e => e.Identifier.Text,
        _ => member.Kind().ToString(),
    };

    private static int CharCount(string[] lines, int start, int end)
    {
        var total = 0;
        for (var i = start; i <= end && i <= lines.Length; i++)
        {
            total += lines[i - 1].Length + 1;
        }

        return total;
    }

    private static bool IsCode(string line)
    {
        var t = line.Trim();
        return t.Length > 0 && !t.StartsWith("using ", StringComparison.Ordinal) && !t.StartsWith("//", StringComparison.Ordinal)
            && !t.StartsWith("namespace ", StringComparison.Ordinal) && t is not "{" and not "}" and not "#nullable enable";
    }

    private static IEnumerable<(int Start, int End)> Gaps(List<(int Start, int End)> covered, int lineCount)
    {
        var next = 1;
        foreach (var (s, e) in covered.OrderBy(c => c.Start))
        {
            if (s > next)
            {
                yield return (next, s - 1);
            }

            next = Math.Max(next, e + 1);
        }

        if (next <= lineCount)
        {
            yield return (next, lineCount);
        }
    }
}
