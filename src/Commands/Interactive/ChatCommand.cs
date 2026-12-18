using System.ClientModel;
using System.Diagnostics;
using Azure;
using Azure.AI.OpenAI;
using Azure.Identity;
using Azure.Search.Documents.Indexes;
using FantasyFootballRag.Foundry;
using FantasyFootballRag.Retrieval;
using FantasyFootballRag.Tracing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Microsoft.SemanticKernel.ChatCompletion;
using OpenAI.Chat;
using OpenAI.Embeddings;
using Spectre.Console;

namespace FantasyFootballRag.Commands.Interactive;

/// <summary>
/// Interactive RAG chat loop with grounded answers and citations.
/// Session Q&A is written to logs/session-{timestamp}.log for eval traceability; a full per-question
/// trace (retrieved chunks, prompt, answer, timings) goes to eval/traces/trace-{timestamp}.jsonl.
/// </summary>
public class ChatCommand
{
    private readonly IConfiguration _config;
    private readonly ILogger<ChatCommand> _logger;
    private readonly TimeProvider _time;
    private readonly IRetriever? _retriever;

    public ChatCommand(
        IConfiguration config,
        ILoggerFactory loggerFactory,
        TimeProvider? timeProvider = null,
        IRetriever? retriever = null
    )
    {
        _config = config;
        _logger = loggerFactory.CreateLogger<ChatCommand>();
        _time = timeProvider ?? TimeProvider.System;
        _retriever = retriever;
    }

    public async Task ExecuteAsync()
    {
        string foundryEndpoint = _config["Foundry:Endpoint"]
            ?? throw new InvalidOperationException("Set Foundry:Endpoint in appsettings.json.");
        string chatDeployment = _config["Foundry:ChatDeployment"]
            ?? throw new InvalidOperationException(
                "Set Foundry:ChatDeployment in appsettings.json."
            );
        string embeddingDeployment = _config["Foundry:EmbeddingDeployment"]
            ?? throw new InvalidOperationException(
                "Set Foundry:EmbeddingDeployment in appsettings.json."
            );
        string searchEndpoint = _config["Search:Endpoint"]
            ?? throw new InvalidOperationException("Set Search:Endpoint in appsettings.json.");
        string indexName = _config["Search:IndexName"]
            ?? throw new InvalidOperationException("Set Search:IndexName in appsettings.json.");

        var credential = new DefaultAzureCredential();
        var openAiClient = FoundryClientFactory.Create(_config, foundryEndpoint, credential);
        var chatClient = openAiClient.GetChatClient(chatDeployment);
        // An injected retriever (tests) replaces the Azure AI Search one
        IRetriever retriever = _retriever
            ?? new HybridRetriever(
                new SearchIndexClient(new Uri(searchEndpoint), credential).GetSearchClient(
                    indexName
                ),
                openAiClient.GetEmbeddingClient(embeddingDeployment),
                _logger
            );

        var history = new ChatHistory();
        history.AddSystemMessage(ContextFormatter.SystemPrompt);

        // Session log — written regardless of interactive vs. batch mode, useful for eval sweeps
        string logDir = Path.Combine(AppContext.BaseDirectory, "logs");
        Directory.CreateDirectory(logDir);
        // One start time for the session log and the trace file, so the two can be paired by name
        DateTimeOffset startedAt = _time.GetLocalNow();
        string logPath = Path.Combine(logDir, $"session-{startedAt:yyyyMMdd-HHmmss}.log");
        await using var sessionLog = new StreamWriter(logPath, append: false) { AutoFlush = true };
        await sessionLog.WriteLineAsync($"# FF RAG Session — {startedAt:yyyy-MM-dd HH:mm:ss}");
        await sessionLog.WriteLineAsync($"# Model: {chatDeployment}  Index: {indexName}");
        await sessionLog.WriteLineAsync();

        _logger.LogInformation("Session log: {LogPath}", logPath);

        // Trace log — relative paths resolve against the working directory (repo root under `just`)
        using var traceWriter = new TraceWriter(
            _config["Tracing:Directory"] ?? "eval/traces",
            startedAt
        );
        // Stub runs must never be mistaken for real model output when reading traces later
        string chatModelLabel = FoundryClientFactory.IsStub(_config)
            ? $"{chatDeployment} (stub)"
            : chatDeployment;
        const string mode = "hybrid";
        const int topK = 3;
        int turn = 0;

        AnsiConsole.MarkupLine(
            "[green]Fantasy Football RAG — Chat[/]  (type [grey]exit[/] to quit)"
        );
        AnsiConsole.MarkupLine($"[grey]Session log:[/] {logPath}");
        AnsiConsole.MarkupLine($"[grey]Trace log:[/]   {traceWriter.Path}");
        AnsiConsole.WriteLine();

        while (true)
        {
            // AnsiConsole.Ask throws on redirected stdin — fall back to plain read for batch eval runs
            string? question;
            if (Console.IsInputRedirected)
            {
                AnsiConsole.Markup("[blue]You:[/] ");
                question = Console.ReadLine();
                if (question != null)
                    AnsiConsole.WriteLine(question);
            }
            else
            {
                question = AnsiConsole.Ask<string>("[blue]You:[/]");
            }

            if (
                string.IsNullOrWhiteSpace(question)
                || question.Trim().Equals("exit", StringComparison.OrdinalIgnoreCase)
            )
                break;

            await sessionLog.WriteLineAsync($"Q: {question}");
            turn++;

            // Builds one trace line; chunks/userMessage are null-safe so error paths can reuse it
            TraceRecord NewTrace(
                List<ChunkResult>? retrieved,
                string? userMsg,
                string? answer,
                string? error,
                long retrievalMs,
                long generationMs
            ) =>
                new(
                    TraceWriter.SchemaVersion,
                    Guid.NewGuid().ToString("N")[..12],
                    traceWriter.SessionId,
                    turn,
                    _time.GetLocalNow(),
                    question,
                    mode,
                    topK,
                    null,
                    chatModelLabel,
                    TraceWriter.Hash(ContextFormatter.SystemPrompt),
                    history.Count / 2,
                    retrieved is null ? [] : TraceWriter.ToTraceChunks(retrieved),
                    userMsg,
                    answer,
                    error,
                    retrievalMs,
                    generationMs
                );

            // Retrieve fresh chunks for this question
            List<ChunkResult> chunks;
            var retrievalClock = Stopwatch.StartNew();
            try
            {
                chunks = await retriever.RetrieveAsync(question, mode: mode, topK: topK);
                retrievalClock.Stop();
            }
            // Search throws RequestFailedException; the embedding call (OpenAI SDK) throws ClientResultException
            catch (Exception ex) when (ex is RequestFailedException or ClientResultException)
            {
                int status = HttpStatus(ex);
                _logger.LogError(ex, "Retrieval failed for question: {Question}", question);
                AnsiConsole.MarkupLine($"[red]✗ Retrieval error (HTTP {status}):[/] {ex.Message}");
                await sessionLog.WriteLineAsync($"A: [RETRIEVAL ERROR: {status} — {ex.Message}]");
                traceWriter.Write(
                    NewTrace(
                        null,
                        null,
                        null,
                        $"retrieval HTTP {status}: {ex.Message}",
                        retrievalClock.ElapsedMilliseconds,
                        0
                    )
                );
                continue;
            }

            string userMessage = ContextFormatter.FormatUserMessage(question, chunks);

            // Build message list for this turn
            var messages = new List<OpenAI.Chat.ChatMessage>
            {
                new OpenAI.Chat.SystemChatMessage(ContextFormatter.SystemPrompt),
            };
            foreach (var msg in history)
            {
                if (msg.Role == AuthorRole.User)
                    messages.Add(new OpenAI.Chat.UserChatMessage(msg.Content));
                else if (msg.Role == AuthorRole.Assistant && !string.IsNullOrEmpty(msg.Content))
                    messages.Add(new OpenAI.Chat.AssistantChatMessage(msg.Content));
            }
            messages.Add(new OpenAI.Chat.UserChatMessage(userMessage));

            string response;
            var generationClock = Stopwatch.StartNew();
            try
            {
                var completion = await chatClient.CompleteChatAsync(messages);
                response = completion.Value.Content[0].Text;
                generationClock.Stop();
            }
            catch (Exception ex) when (ex is RequestFailedException or ClientResultException)
            {
                int status = HttpStatus(ex);
                _logger.LogError(ex, "Chat completion failed");
                AnsiConsole.MarkupLine($"[red]✗ Model error (HTTP {status}):[/] {ex.Message}");
                await sessionLog.WriteLineAsync($"A: [MODEL ERROR: {status} — {ex.Message}]");
                traceWriter.Write(
                    NewTrace(
                        chunks,
                        userMessage,
                        null,
                        $"model HTTP {status}: {ex.Message}",
                        retrievalClock.ElapsedMilliseconds,
                        generationClock.ElapsedMilliseconds
                    )
                );
                continue;
            }

            // Trace before history grows so historyTurns counts only the turns the model saw as context
            traceWriter.Write(
                NewTrace(
                    chunks,
                    userMessage,
                    response,
                    null,
                    retrievalClock.ElapsedMilliseconds,
                    generationClock.ElapsedMilliseconds
                )
            );

            history.AddUserMessage(userMessage);
            history.AddAssistantMessage(response);

            AnsiConsole.MarkupLine($"[green]Assistant:[/] {response}");
            AnsiConsole.WriteLine();

            await sessionLog.WriteLineAsync($"A: {response}");
            await sessionLog.WriteLineAsync();
        }

        await sessionLog.WriteLineAsync(
            $"# Session ended {_time.GetLocalNow():HH:mm:ss} — {history.Count / 2} turns"
        );
        AnsiConsole.MarkupLine($"[grey]Session saved:[/] {logPath}");
    }

    private static int HttpStatus(Exception ex) =>
        ex switch
        {
            RequestFailedException r => r.Status,
            ClientResultException c => c.Status,
            _ => 0,
        };
}
