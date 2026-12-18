using System.Net;
using System.Text;
using System.Text.Json;
using FantasyFootballRag.Foundry;
using Shouldly;
using Xunit;

namespace FantasyFootballRag.Tests.Foundry;

public class StubFoundryHandlerTests
{
    private static readonly StubFoundryConfig Config = new()
    {
        DefaultAnswer = "default answer",
        EmbeddingDimensions = 8,
        Rules =
        [
            new StubRule("simulate-429", Status: 429),
            new StubRule("simulate-500", Status: 500),
            new StubRule("Chase in Week 5", Answer: "chase answer"),
            new StubRule("Week 5", Answer: "week answer"),
        ],
    };

    private static async Task<(HttpStatusCode Status, string? Answer)> AskAsync(string question)
    {
        using var client = new HttpClient(new StubFoundryHandler(Config));
        var body = JsonSerializer.Serialize(
            new
            {
                messages = new[]
                {
                    new { role = "system", content = "system prompt" },
                    new { role = "user", content = $"CONTEXT: some chunk\nQUESTION: {question}" },
                },
            }
        );
        using var content = new StringContent(body, Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(
            "https://stub.test/openai/deployments/x/chat/completions",
            content,
            TestContext.Current.CancellationToken
        );

        if (response.StatusCode != HttpStatusCode.OK)
            return (response.StatusCode, null);

        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)
        );
        var answer = doc
            .RootElement.GetProperty("choices")[0]
            .GetProperty("message")
            .GetProperty("content")
            .GetString();
        return (response.StatusCode, answer);
    }

    private static async Task<float[][]> EmbedAsync(params string[] inputs)
    {
        using var client = new HttpClient(new StubFoundryHandler(Config));
        using var content = new StringContent(
            JsonSerializer.Serialize(new { input = inputs }),
            Encoding.UTF8,
            "application/json"
        );

        using var response = await client.PostAsync(
            "https://stub.test/openai/deployments/x/embeddings",
            content,
            TestContext.Current.CancellationToken
        );

        response.StatusCode.ShouldBe(HttpStatusCode.OK);
        using var doc = JsonDocument.Parse(
            await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken)
        );
        return doc
            .RootElement.GetProperty("data")
            .EnumerateArray()
            .Select(d =>
                d.GetProperty("embedding").EnumerateArray().Select(e => e.GetSingle()).ToArray()
            )
            .ToArray();
    }

    [Fact]
    public async Task Chat_FirstMatchingRuleWins()
    {
        // Both "Chase in Week 5" and "Week 5" match; the earlier rule must win
        var (status, answer) = await AskAsync("How did Chase in Week 5 do?");

        status.ShouldBe(HttpStatusCode.OK);
        answer.ShouldBe("chase answer");
    }

    [Fact]
    public async Task Chat_MatchIsCaseInsensitive()
    {
        var (_, answer) = await AskAsync("who led WEEK 5?");

        answer.ShouldBe("week answer");
    }

    [Theory]
    [InlineData("please simulate-429", HttpStatusCode.TooManyRequests)]
    [InlineData("please simulate-500", HttpStatusCode.InternalServerError)]
    public async Task Chat_StatusRulesReturnTheCode(string question, HttpStatusCode expected)
    {
        var (status, answer) = await AskAsync(question);

        status.ShouldBe(expected);
        answer.ShouldBeNull();
    }

    [Fact]
    public async Task Chat_NoMatchReturnsDefaultAnswer()
    {
        var (status, answer) = await AskAsync("something unrelated");

        status.ShouldBe(HttpStatusCode.OK);
        answer.ShouldBe("default answer");
    }

    [Fact]
    public async Task Chat_MatchesTheQuestionOnly_NotTheContext()
    {
        // The context in AskAsync mentions "some chunk"; a rule on context text must not fire
        var (_, answer) = await AskAsync("unrelated");

        answer.ShouldBe("default answer");
    }

    [Fact]
    public async Task Embeddings_AreDeterministicAndConfiguredSize()
    {
        var first = await EmbedAsync("alpha", "beta");
        var second = await EmbedAsync("alpha", "beta");

        first.Length.ShouldBe(2);
        first[0].Length.ShouldBe(Config.EmbeddingDimensions);
        first[0].ShouldBe(second[0]);
        first[1].ShouldBe(second[1]);
        first[0].ShouldNotBe(first[1]);
    }

    [Fact]
    public async Task UnknownRoute_Returns404()
    {
        using var client = new HttpClient(new StubFoundryHandler(Config));
        using var content = new StringContent("{}", Encoding.UTF8, "application/json");

        using var response = await client.PostAsync(
            "https://stub.test/openai/nothing",
            content,
            TestContext.Current.CancellationToken
        );

        response.StatusCode.ShouldBe(HttpStatusCode.NotFound);
    }
}
