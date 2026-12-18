using System.ClientModel.Primitives;
using Azure.AI.OpenAI;
using Azure.Core;
using Microsoft.Extensions.Configuration;

namespace FantasyFootballRag.Foundry;

/// <summary>
/// Single place that builds the Foundry client. Foundry:Mode = Live (default) talks to Azure;
/// Foundry:Mode = Stub answers locally from the stub file. Switch without editing the file:
/// <c>Foundry__Mode=Stub just chat</c>. Azure AI Search is not affected by this switch.
/// </summary>
public static class FoundryClientFactory
{
    public static bool IsStub(IConfiguration config) =>
        string.Equals(config["Foundry:Mode"], "Stub", StringComparison.OrdinalIgnoreCase);

    public static AzureOpenAIClient Create(
        IConfiguration config,
        string endpoint,
        TokenCredential liveCredential
    )
    {
        if (!IsStub(config))
            return new AzureOpenAIClient(new Uri(endpoint), liveCredential);

        var stub = StubFoundryConfig.Load(
            config["Foundry:StubFile"] ?? StubFoundryConfig.DefaultPath
        );
        var options = new AzureOpenAIClientOptions
        {
            Transport = new HttpClientPipelineTransport(
                new HttpClient(new StubFoundryHandler(stub))
            ),
            // A stubbed 429/500 should surface at once, not sit through SDK retry back-off
            RetryPolicy = new ClientRetryPolicy(maxRetries: 0),
        };
        return new AzureOpenAIClient(new Uri(endpoint), new StubCredential(), options);
    }

    /// <summary>Satisfies the SDK's bearer-token policy without touching Entra ID.</summary>
    private sealed class StubCredential : TokenCredential
    {
        // Fixed far-future expiry: the stub never needs a refresh, and this avoids reading the clock
        private static readonly AccessToken Token = new(
            "stub-token",
            new DateTimeOffset(2099, 12, 31, 0, 0, 0, TimeSpan.Zero)
        );

        public override AccessToken GetToken(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => Token;

        public override ValueTask<AccessToken> GetTokenAsync(
            TokenRequestContext requestContext,
            CancellationToken cancellationToken
        ) => new(Token);
    }
}
