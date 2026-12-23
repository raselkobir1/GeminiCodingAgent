using System.Text.Json.Nodes;
using GeminiCodingAgent.Application.Features.Knowledge;
using GeminiCodingAgent.Application.Interfaces.AI;
using GeminiCodingAgent.Application.Options;
using GeminiCodingAgent.Infrastructure.AI.Fake;
using GeminiCodingAgent.Infrastructure.AI.Gemini;
using GeminiCodingAgent.Infrastructure.Knowledge;
using GeminiCodingAgent.Infrastructure.Repositories;

namespace GeminiCodingAgent.UnitTests.Knowledge;

public sealed class LineWindowChunkerTests
{
    [Fact]
    public void Windows_overlap_and_cover_every_line()
    {
        var lines = Enumerable.Range(1, 130).Select(i => $"line {i}").ToArray();

        var chunks = LineWindowChunker.Chunk(lines, 1, lines.Length, windowLines: 60, overlapLines: 10, maxChars: 100_000);

        Assert.Equal([(1, 60), (51, 110), (101, 130)], chunks.Select(c => (c.StartLine, c.EndLine)));
        Assert.StartsWith("line 51\n", chunks[1].Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Blank_edges_are_trimmed_and_blank_windows_dropped()
    {
        string[] lines = ["", "  ", "code();", "", ""];

        var chunk = Assert.Single(LineWindowChunker.Chunk(lines, 1, lines.Length, 60, 10, 1000));

        Assert.Equal((3, 3), (chunk.StartLine, chunk.EndLine));
        Assert.Empty(LineWindowChunker.Chunk(["", " "], 1, 2, 60, 10, 1000));
    }

    [Fact]
    public void Long_windows_are_split_on_whole_lines_within_the_size_limit()
    {
        var lines = Enumerable.Range(1, 10).Select(_ => new string('x', 40)).ToArray();

        var chunks = LineWindowChunker.Chunk(lines, 1, lines.Length, 60, 10, maxChars: 100);

        Assert.All(chunks, c => Assert.True(c.Content.Length <= 100));
        Assert.Equal(1, chunks[0].StartLine);
        Assert.Equal(10, chunks[^1].EndLine);
        Assert.Equal(Enumerable.Range(1, 10), chunks.SelectMany(c => Enumerable.Range(c.StartLine, c.EndLine - c.StartLine + 1)));
    }
}

public sealed class RoslynCodeChunkerTests
{
    private static RoslynCodeChunker Create(int maxChars = 6000) =>
        new(Microsoft.Extensions.Options.Options.Create(new KnowledgeOptions { MaxChunkChars = maxChars }));

    [Fact]
    public void Small_types_become_one_chunk_each_with_their_doc_comments()
    {
        const string code = """
            using System;

            namespace Shop;

            /// <summary>Places orders.</summary>
            public sealed class OrderService
            {
                public void Place() { }
            }

            public record Order(int Id);
            """;

        var chunks = Create().Chunk("src/OrderService.cs", code);

        Assert.Equal(2, chunks.Count);
        Assert.Equal("OrderService", chunks[0].Symbol);
        Assert.Equal(5, chunks[0].StartLine);
        Assert.Equal(9, chunks[0].EndLine);
        Assert.StartsWith("/// <summary>Places orders.", chunks[0].Content, StringComparison.Ordinal);
        Assert.Equal("Order", chunks[1].Symbol);
    }

    [Fact]
    public void Large_types_are_split_into_member_groups_with_qualified_names()
    {
        var methods = string.Join("\n", Enumerable.Range(1, 12).Select(i =>
            $"    public int Method{i}()\n    {{\n        return {i} + {new string('1', 120)};\n    }}\n"));
        var code = $"public class Big\n{{\n{methods}}}\n";

        var chunks = Create(maxChars: 1000).Chunk("Big.cs", code);

        Assert.True(chunks.Count > 2);
        Assert.Equal("Big", chunks[0].Symbol);
        Assert.Contains(chunks, c => c.Symbol is not null && c.Symbol.StartsWith("Big.Method1", StringComparison.Ordinal));
        Assert.All(chunks, c => Assert.True(c.Content.Length <= 1000));
        var lines = code.Split('\n');
        foreach (var chunk in chunks)
        {
            Assert.Equal(lines[chunk.StartLine - 1].Trim(), chunk.Content.Split('\n')[0].Trim());
        }
    }

    [Fact]
    public void Other_files_and_top_level_code_use_line_windows()
    {
        var chunks = Create().Chunk("README.md", "# Title\n\nSome text.");
        var chunk = Assert.Single(chunks);
        Assert.Null(chunk.Symbol);

        var script = Create().Chunk("Program.cs", "using System;\n\nConsole.WriteLine(\"hi\");\n");
        Assert.Contains("Console.WriteLine(\"hi\");", Assert.Single(script).Content, StringComparison.Ordinal);
    }

    [Fact]
    public void Code_with_syntax_errors_is_still_chunked()
    {
        var chunks = Create().Chunk("Broken.cs", "public class Broken {\n  void M( {\n}\n");

        Assert.NotEmpty(chunks);
    }
}

public sealed class EmbeddingTests
{
    [Fact]
    public void Gemini_inputs_carry_the_task_in_the_text()
    {
        Assert.Equal("task: code retrieval | query: where are orders saved",
            GeminiEmbeddingService.Format(new EmbeddingInput("where are orders saved"), EmbeddingPurpose.Query));
        Assert.Equal("title: src/A.cs Foo | text: class Foo {}",
            GeminiEmbeddingService.Format(new EmbeddingInput("class Foo {}", "src/A.cs Foo"), EmbeddingPurpose.Document));
        Assert.Equal("title: none | text: hi", GeminiEmbeddingService.Format(new EmbeddingInput("hi"), EmbeddingPurpose.Document));
    }

    [Fact]
    public void Gemini_batch_body_has_one_request_per_text_with_768_dimensions()
    {
        var body = GeminiEmbeddingService.BuildBody("gemini-embedding-2", ["a", "b"], 768);

        var requests = Assert.IsType<JsonArray>(body["requests"]);
        Assert.Equal(2, requests.Count);
        Assert.Equal("models/gemini-embedding-2", (string?)requests[0]!["model"]);
        Assert.Equal(768, (int)requests[1]!["outputDimensionality"]!);
        Assert.Equal("b", (string?)requests[1]!["content"]!["parts"]![0]!["text"]);
        Assert.Null(requests[0]!["taskType"]);
    }

    [Fact]
    public void Gemini_vectors_are_read_in_order_normalized_and_size_checked()
    {
        var vectors = GeminiEmbeddingService.ParseVectors("""{"embeddings":[{"values":[3,4]},{"values":[0,2]}]}""", 2);

        Assert.Equal([0.6f, 0.8f], vectors[0]);
        Assert.Equal([0f, 1f], vectors[1]);
        Assert.Throws<GeminiCodingAgent.Application.Common.AIProviderException>(
            () => GeminiEmbeddingService.ParseVectors("""{"embeddings":[{"values":[1,2,3]}]}""", 2));
        Assert.Throws<GeminiCodingAgent.Application.Common.AIProviderException>(
            () => GeminiEmbeddingService.ParseVectors("""{"error":{}}""", 2));
    }

    [Fact]
    public void Fake_embeddings_are_more_similar_for_texts_that_share_words()
    {
        var query = FakeEmbeddingService.Embed("validate the order before saving", 768);
        var related = FakeEmbeddingService.Embed("public bool ValidateOrder(Order order) { ... SaveOrder ... }", 768);
        var unrelated = FakeEmbeddingService.Embed("render the login page header", 768);

        Assert.True(Dot(query, related) > Dot(query, unrelated));
        Assert.Equal(1.0, Math.Sqrt(Dot(query, query)), 3);
    }

    [Fact]
    public void Vector_literal_uses_invariant_culture()
    {
        Assert.Equal("[0.5,-1,0]", KnowledgeRepository.ToVectorLiteral([0.5f, -1f, float.NaN]));
    }

    private static double Dot(float[] a, float[] b) => a.Zip(b, (x, y) => (double)x * y).Sum();
}

public sealed class IndexJobTrackerTests
{
    [Fact]
    public void A_workspace_is_queued_once_until_its_run_finishes()
    {
        var tracker = new IndexJobTracker();
        var id = Guid.NewGuid();
        var now = DateTime.UtcNow;

        Assert.True(tracker.TryQueue(id, now));
        Assert.False(tracker.TryQueue(id, now));
        var progress = tracker.Start(id, now);
        progress.FilesIndexed = 3;
        Assert.False(tracker.TryQueue(id, now));
        tracker.Finish(id, now, error: null);

        Assert.Equal(IndexState.Completed, tracker.Get(id)!.State);
        Assert.Equal(3, tracker.Get(id)!.FilesIndexed);
        Assert.True(tracker.TryQueue(id, now));
    }

    [Fact]
    public void Summary_jobs_are_not_queued_twice_for_the_same_conversation()
    {
        var queue = new KnowledgeQueue();
        var id = Guid.NewGuid();
        queue.Enqueue(new SummarizeConversationJob(Guid.NewGuid(), id));
        queue.Enqueue(new SummarizeConversationJob(Guid.NewGuid(), id));

        Assert.True(queue.Reader.TryRead(out var job));
        Assert.False(queue.Reader.TryRead(out _));
        queue.Taken((SummarizeConversationJob)job);
        queue.Enqueue(new SummarizeConversationJob(Guid.NewGuid(), id));
        Assert.True(queue.Reader.TryRead(out _));
    }
}
