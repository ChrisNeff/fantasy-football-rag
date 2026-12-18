using FantasyFootballRag.Retrieval;
using FantasyFootballRag.Tracing;
using Shouldly;
using Xunit;

namespace FantasyFootballRag.Tests.Tracing;

public sealed class TraceWriterTests : IDisposable
{
    private static readonly DateTimeOffset StartedAt = new(2026, 12, 18, 9, 5, 7, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
    }

    private static TraceRecord Record(string question, int turn = 1) =>
        new(
            TraceWriter.SchemaVersion,
            "trace-id",
            "session-id",
            turn,
            StartedAt,
            question,
            "hybrid",
            3,
            null,
            "model (stub)",
            "abc12345",
            0,
            [],
            null,
            "answer",
            null,
            1,
            2
        );

    // Reads the file while the writer still has it open, which only works if every write was flushed
    private static string[] ReadLines(string path)
    {
        using var stream = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite
        );
        using var reader = new StreamReader(stream);
        return reader
            .ReadToEnd()
            .Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    [Fact]
    public void Write_AppendsOneJsonLinePerRecord_AndFlushesImmediately()
    {
        using var writer = new TraceWriter(_dir, StartedAt);

        writer.Write(Record("first", 1));
        writer.Write(Record("second", 2));

        var lines = ReadLines(writer.Path);
        lines.Length.ShouldBe(2);
        lines[0].ShouldContain("\"question\":\"first\"");
        lines[1].ShouldContain("\"question\":\"second\"");
    }

    [Fact]
    public void SessionId_ComesFromStartedAt_AndNamesTheFile()
    {
        using var writer = new TraceWriter(_dir, StartedAt);

        writer.SessionId.ShouldBe("20261218-090507");
        System.IO.Path.GetFileName(writer.Path).ShouldBe("trace-20261218-090507.jsonl");
    }

    [Fact]
    public void Write_KeepsApostrophesUnescaped()
    {
        using var writer = new TraceWriter(_dir, StartedAt);

        writer.Write(Record("How did Ja'Marr Chase do?"));

        var line = ReadLines(writer.Path).Single();
        line.ShouldContain("Ja'Marr");
        line.ShouldNotContain("\\u0027");
    }

    [Fact]
    public void Hash_IsStableAndShort()
    {
        var first = TraceWriter.Hash("system prompt");

        first.ShouldBe(TraceWriter.Hash("system prompt"));
        first.Length.ShouldBe(8);
        first.ShouldBe(first.ToLowerInvariant());
        TraceWriter.Hash("system prompt v2").ShouldNotBe(first);
    }

    [Fact]
    public void ToTraceChunks_NumbersRanksFromOne()
    {
        var chunks = new List<ChunkResult>
        {
            new("a", "Player A", "T1", 5, "stats", "id-a", "s1", 0.9),
            new("b", null, null, null, "article"),
        };

        var traced = TraceWriter.ToTraceChunks(chunks);

        traced.Select(c => c.Rank).ShouldBe([1, 2]);
        traced[0].Id.ShouldBe("id-a");
        traced[0].Score.ShouldBe(0.9);
        traced[1].Content.ShouldBe("b");
    }
}
