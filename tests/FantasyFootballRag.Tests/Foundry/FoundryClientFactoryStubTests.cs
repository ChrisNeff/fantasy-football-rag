using System.ClientModel;
using Azure.Core;
using FantasyFootballRag.Foundry;
using Microsoft.Extensions.Configuration;
using OpenAI.Chat;
using Shouldly;
using Xunit;

namespace FantasyFootballRag.Tests.Foundry;

public sealed class FoundryClientFactoryStubTests : IDisposable
{
    private readonly string _stubFile = Path.Combine(
        Path.GetTempPath(),
        $"{Guid.NewGuid():N}-stub.json"
    );

    public FoundryClientFactoryStubTests() =>
        File.WriteAllText(
            _stubFile,
            """
            {
              "defaultAnswer": "default answer",
              "rules": [
                { "match": "simulate-429", "status": 429 },
                { "match": "Week 5", "answer": "week answer" }
              ]
            }
            """
        );

    public void Dispose() => File.Delete(_stubFile);

    private ChatClient CreateChatClient()
    {
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(
                new Dictionary<string, string?>
                {
                    ["Foundry:Mode"] = "Stub",
                    ["Foundry:StubFile"] = _stubFile,
                }
            )
            .Build();

        // The live credential must never be used in stub mode
        var client = FoundryClientFactory.Create(
            config,
            "https://stub.test/",
            new ThrowingCredential()
        );
        return client.GetChatClient("stub-deployment");
    }

    [Fact]
    public async Task Chat_ThroughRealSdkClient_ReturnsStubAnswer()
    {
        var chat = CreateChatClient();

        var result = await chat.CompleteChatAsync(
            [new UserChatMessage("CONTEXT: x\nQUESTION: Who led Week 5?")],
            cancellationToken: TestContext.Current.CancellationToken
        );

        result.Value.Content[0].Text.ShouldBe("week answer");
    }

    [Fact]
    public async Task Chat_429Rule_SurfacesAsClientResultException()
    {
        var chat = CreateChatClient();

        var ex = await Should.ThrowAsync<ClientResultException>(() =>
            chat.CompleteChatAsync(
                [new UserChatMessage("QUESTION: simulate-429 please")],
                cancellationToken: TestContext.Current.CancellationToken
            )
        );

        ex.Status.ShouldBe(429);
    }

    private sealed class ThrowingCredential : TokenCredential
    {
        public override AccessToken GetToken(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Live credential used in stub mode");

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => throw new InvalidOperationException("Live credential used in stub mode");
    }
}
