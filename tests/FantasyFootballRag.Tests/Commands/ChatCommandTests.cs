using System.Text.Json;
using FantasyFootballRag.Commands.Interactive;
using FantasyFootballRag.Retrieval;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using Shouldly;
using Xunit;

namespace FantasyFootballRag.Tests.Commands;

// Console.SetIn is process-wide, so every test that touches the console shares one collection
[Collection("Console")]
public sealed class ChatCommandTests : IDisposable
{
    private static readonly DateTimeOffset StartedAt = new(2026, 12, 18, 9, 5, 7, TimeSpan.Zero);

    private readonly string _dir = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"));
    private readonly TextReader _originalIn = Console.In;
    private readonly string _sessionLog = Path.Combine(
        AppContext.BaseDirectory,
        "logs",
        "session-20261218-090507.log"
    );

    public ChatCommandTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        Console.SetIn(_originalIn);
        if (Directory.Exists(_dir))
            Directory.Delete(_dir, recursive: true);
        if (File.Exists(_sessionLog))
            File.Delete(_sessionLog);
    }

    private sealed class FakeRetriever : IRetriever
    {
        public Task<List<ChunkResult>> RetrieveAsync(
            string question,
            string mode = "hybrid",
            int topK = 3,
            string? filter = null
        ) =>
            Task.FromResult(
                new List<ChunkResult>
                {
                    new(
                        "Chase had 193 yards.",
                        "Ja'Marr Chase",
                        "CIN",
                        5,
                        "stats",
                        "c1",
                        null,
                        0.9
                    ),
                }
            );
    }

    private async Task<List<JsonElement>> RunAsync(params string[] lines)
    {
        var stubFile = Path.Combine(_dir, "stub.json");
        await File.WriteAllTextAsync(
            stubFile,
            """
            {
              "defaultAnswer": "default answer",
              "rules": [
                { "match": "simulate-429", "status": 429 },
                { "match": "Week 5", "answer": "week answer" }
              ]
            }
            """,
            TestContext.Current.CancellationToken
        );
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Foundry:Mode"] = "Stub",
                    ["Foundry:StubFile"] = stubFile,
                    ["Foundry:Endpoint"] = "https://stub.test/",
                    ["Foundry:ChatDeployment"] = "chat",
                    ["Foundry:EmbeddingDeployment"] = "embed",
                    ["Search:Endpoint"] = "https://search.test/",
                    ["Search:IndexName"] = "idx",
                    ["Tracing:Directory"] = Path.Combine(_dir, "traces"),
                }
            )
            .Build();
        var time = new FakeTimeProvider(StartedAt);
        time.SetLocalTimeZone(TimeZoneInfo.Utc);

        Console.SetIn(new StringReader(string.Join('\n', lines.Append("exit")) + "\n"));
        await new ChatCommand(
            config,
            NullLoggerFactory.Instance,
            time,
            new FakeRetriever()
        ).ExecuteAsync();

        var tracePath = Directory.GetFiles(Path.Combine(_dir, "traces"), "trace-*.jsonl").Single();
        Path.GetFileName(tracePath).ShouldBe("trace-20261218-090507.jsonl");
        return File.ReadAllLines(tracePath)
            .Select(l => JsonDocument.Parse(l).RootElement.Clone())
            .ToList();
    }

    [Fact]
    public async Task FourQuestionScript_RecordsHistoryTurns_0_1_1_2()
    {
        var traces = await RunAsync(
            "Who led Week 5?",
            "simulate-429 please",
            "Chase in Week 5",
            "Week 5 again"
        );

        traces.Select(t => t.GetProperty("historyTurns").GetInt32()).ShouldBe([0, 1, 1, 2]);
        traces.Select(t => t.GetProperty("turn").GetInt32()).ShouldBe([1, 2, 3, 4]);
    }

    [Fact]
    public async Task Turn429_HasErrorNoAnswer_AndStillCounts()
    {
        var traces = await RunAsync("Who led Week 5?", "simulate-429 please");

        var failed = traces[1];
        failed.GetProperty("error").GetString().ShouldStartWith("model HTTP 429");
        failed.GetProperty("answer").ValueKind.ShouldBe(JsonValueKind.Null);
        traces[0].GetProperty("answer").GetString().ShouldBe("week answer");
        traces[0].GetProperty("error").ValueKind.ShouldBe(JsonValueKind.Null);
    }

    [Fact]
    public async Task SessionLogAndTrace_ShareOneTimestamp_FromTheClock()
    {
        var traces = await RunAsync("Who led Week 5?");

        traces[0].GetProperty("sessionId").GetString().ShouldBe("20261218-090507");
        File.Exists(_sessionLog).ShouldBeTrue();
        DateTimeOffset.Parse(traces[0].GetProperty("timestamp").GetString()!).ShouldBe(StartedAt);
    }

    [Fact]
    public async Task Trace_CarriesRetrievedChunks_AndNonNegativeTimings()
    {
        var traces = await RunAsync("Who led Week 5?");

        var chunk = traces[0].GetProperty("chunks")[0];
        chunk.GetProperty("rank").GetInt32().ShouldBe(1);
        chunk.GetProperty("player").GetString().ShouldBe("Ja'Marr Chase");
        traces[0].GetProperty("retrievalMs").GetInt64().ShouldBeGreaterThanOrEqualTo(0);
        traces[0].GetProperty("generationMs").GetInt64().ShouldBeGreaterThanOrEqualTo(0);
        traces[0].GetProperty("chatModel").GetString().ShouldBe("chat (stub)");
    }
}
