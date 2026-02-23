using System.Security.Cryptography;
using System.Text;
using LaboMax.Shared;
using Microsoft.Extensions.Logging;

namespace LaboMax.Core.Rag;

/// <summary>
/// RAG (Retrieval-Augmented Generation) service for document-based Q&A.
/// </summary>
public sealed class RagService : IAsyncDisposable
{
    private readonly IVectorStore _vectorStore;
    private readonly IDocumentProcessor _documentProcessor;
    private readonly IEmbeddingProvider _embeddingProvider;
    private readonly ILlmProvider _llmProvider;
    private readonly ILogger<RagService> _logger;

    public RagService(
        IVectorStore vectorStore,
        IDocumentProcessor documentProcessor,
        IEmbeddingProvider embeddingProvider,
        ILlmProvider llmProvider,
        ILogger<RagService> logger)
    {
        _vectorStore = vectorStore;
        _documentProcessor = documentProcessor;
        _embeddingProvider = embeddingProvider;
        _llmProvider = llmProvider;
        _logger = logger;
    }

    #region Collection Management

    /// <summary>
    /// Create a new document collection.
    /// </summary>
    public async Task<Result<RagCollection>> CreateCollectionAsync(
        CreateCollectionRequest request,
        CancellationToken ct = default)
    {
        var collection = new RagCollection
        {
            Id = Guid.NewGuid().ToString(),
            Name = request.Name,
            Description = request.Description,
            EmbeddingModel = request.EmbeddingModel ?? "text-embedding-3-small",
            EmbeddingDimensions = request.EmbeddingDimensions ?? 1536,
            ChunkSize = request.ChunkSize ?? 512,
            ChunkOverlap = request.ChunkOverlap ?? 50,
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var result = await _vectorStore.CreateCollectionAsync(collection, ct);

        if (result.IsFailure)
            return result;

        _logger.LogInformation("Created collection {Name} with ID {Id}", collection.Name, collection.Id);

        return Result<RagCollection>.Success(collection);
    }

    /// <summary>
    /// Get a collection by ID.
    /// </summary>
    public Task<Result<RagCollection>> GetCollectionAsync(
        string collectionId,
        CancellationToken ct = default)
    {
        return _vectorStore.GetCollectionAsync(collectionId, ct);
    }

    /// <summary>
    /// List all collections.
    /// </summary>
    public Task<Result<IReadOnlyList<RagCollection>>> ListCollectionsAsync(
        CancellationToken ct = default)
    {
        return _vectorStore.ListCollectionsAsync(ct);
    }

    /// <summary>
    /// Delete a collection.
    /// </summary>
    public async Task<Result<Unit>> DeleteCollectionAsync(
        string collectionId,
        CancellationToken ct = default)
    {
        var result = await _vectorStore.DeleteCollectionAsync(collectionId, ct);

        if (result.IsSuccess)
            _logger.LogInformation("Deleted collection {Id}", collectionId);

        return result;
    }

    #endregion

    #region Document Ingestion

    /// <summary>
    /// Ingest a document into a collection.
    /// </summary>
    public async Task<Result<RagDocument>> IngestDocumentAsync(
        string collectionId,
        IngestDocumentRequest request,
        IProgress<double>? progress = null,
        CancellationToken ct = default)
    {
        // Get collection settings
        var collectionResult = await _vectorStore.GetCollectionAsync(collectionId, ct);
        if (collectionResult.IsFailure)
            return Result<RagDocument>.Failure(collectionResult.Error);

        var collection = collectionResult.Value;

        // Process document
        _logger.LogInformation("Processing document {Source}", request.SourceUri);
        progress?.Report(0.1);

        var processResult = await _documentProcessor.ProcessAsync(request.SourceUri, request.SourceType, ct);
        if (processResult.IsFailure)
            return Result<RagDocument>.Failure(processResult.Error);

        var content = processResult.Value;
        var contentHash = ComputeHash(content);

        // Check for duplicates
        var existingDoc = await _vectorStore.FindDocumentByHashAsync(collectionId, contentHash, ct);
        if (existingDoc.IsSuccess)
        {
            _logger.LogInformation("Document already exists with hash {Hash}", contentHash);
            return Result<RagDocument>.Success(existingDoc.Value);
        }

        progress?.Report(0.2);

        // Create document
        var document = new RagDocument
        {
            Id = Guid.NewGuid().ToString(),
            CollectionId = collectionId,
            SourceUri = request.SourceUri,
            SourceType = request.SourceType,
            Title = request.Title ?? ExtractTitle(content),
            ContentHash = contentHash,
            Metadata = request.Metadata ?? new(),
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        // Chunk the content
        _logger.LogInformation("Chunking document into segments");
        var chunks = ChunkContent(content, collection.ChunkSize, collection.ChunkOverlap);
        progress?.Report(0.4);

        // Generate embeddings
        _logger.LogInformation("Generating embeddings for {Count} chunks", chunks.Count);
        var ragChunks = new List<RagChunk>();

        for (int i = 0; i < chunks.Count; i++)
        {
            ct.ThrowIfCancellationRequested();

            var embeddingResult = await _embeddingProvider.EmbedAsync(
                chunks[i],
                collection.EmbeddingModel,
                ct);

            if (embeddingResult.IsFailure)
            {
                _logger.LogWarning("Failed to embed chunk {Index}: {Error}", i, embeddingResult.Error);
                continue;
            }

            ragChunks.Add(new RagChunk
            {
                Id = Guid.NewGuid().ToString(),
                DocumentId = document.Id,
                CollectionId = collectionId,
                ChunkIndex = i,
                Content = chunks[i],
                Embedding = embeddingResult.Value,
                TokenCount = EstimateTokens(chunks[i]),
                CreatedAt = DateTimeOffset.UtcNow
            });

            progress?.Report(0.4 + (0.5 * (i + 1) / chunks.Count));
        }

        // Store document and chunks
        var storeResult = await _vectorStore.StoreDocumentAsync(document, ragChunks, ct);
        if (storeResult.IsFailure)
            return Result<RagDocument>.Failure(storeResult.Error);

        progress?.Report(1.0);

        _logger.LogInformation(
            "Ingested document {Id} with {ChunkCount} chunks",
            document.Id, ragChunks.Count);

        return Result<RagDocument>.Success(document);
    }

    /// <summary>
    /// Delete a document from a collection.
    /// </summary>
    public Task<Result<Unit>> DeleteDocumentAsync(
        string documentId,
        CancellationToken ct = default)
    {
        return _vectorStore.DeleteDocumentAsync(documentId, ct);
    }

    #endregion

    #region Querying

    /// <summary>
    /// Query a collection with natural language.
    /// </summary>
    public async Task<Result<RagQueryResult>> QueryAsync(
        string collectionId,
        RagQuery query,
        CancellationToken ct = default)
    {
        // Get collection
        var collectionResult = await _vectorStore.GetCollectionAsync(collectionId, ct);
        if (collectionResult.IsFailure)
            return Result<RagQueryResult>.Failure(collectionResult.Error);

        var collection = collectionResult.Value;

        // Generate query embedding
        var embeddingResult = await _embeddingProvider.EmbedAsync(
            query.Question,
            collection.EmbeddingModel,
            ct);

        if (embeddingResult.IsFailure)
            return Result<RagQueryResult>.Failure(embeddingResult.Error);

        // Search for relevant chunks
        var searchResult = await _vectorStore.SearchAsync(
            collectionId,
            embeddingResult.Value,
            query.TopK ?? 5,
            query.ScoreThreshold ?? 0.7f,
            ct);

        if (searchResult.IsFailure)
            return Result<RagQueryResult>.Failure(searchResult.Error);

        var relevantChunks = searchResult.Value;

        if (relevantChunks.Count == 0)
        {
            return Result<RagQueryResult>.Success(new RagQueryResult
            {
                Answer = "I couldn't find any relevant information to answer your question.",
                Sources = [],
                Confidence = 0
            });
        }

        // Build context from relevant chunks
        var context = BuildContext(relevantChunks);

        // Generate answer using LLM
        var answerResult = await GenerateAnswerAsync(query.Question, context, query.ConversationHistory, ct);

        if (answerResult.IsFailure)
            return Result<RagQueryResult>.Failure(answerResult.Error);

        var result = new RagQueryResult
        {
            Answer = answerResult.Value,
            Sources = relevantChunks.Select(c => new RagSource
            {
                DocumentId = c.Chunk.DocumentId,
                ChunkId = c.Chunk.Id,
                Content = c.Chunk.Content,
                Score = c.Score
            }).ToList(),
            Confidence = relevantChunks.Average(c => c.Score)
        };

        return Result<RagQueryResult>.Success(result);
    }

    /// <summary>
    /// Query with streaming response.
    /// </summary>
    public async IAsyncEnumerable<Result<string>> QueryStreamAsync(
        string collectionId,
        RagQuery query,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct = default)
    {
        // Get collection
        var collectionResult = await _vectorStore.GetCollectionAsync(collectionId, ct);
        if (collectionResult.IsFailure)
        {
            yield return Result<string>.Failure(collectionResult.Error);
            yield break;
        }

        var collection = collectionResult.Value;

        // Generate query embedding
        var embeddingResult = await _embeddingProvider.EmbedAsync(
            query.Question,
            collection.EmbeddingModel,
            ct);

        if (embeddingResult.IsFailure)
        {
            yield return Result<string>.Failure(embeddingResult.Error);
            yield break;
        }

        // Search for relevant chunks
        var searchResult = await _vectorStore.SearchAsync(
            collectionId,
            embeddingResult.Value,
            query.TopK ?? 5,
            query.ScoreThreshold ?? 0.7f,
            ct);

        if (searchResult.IsFailure)
        {
            yield return Result<string>.Failure(searchResult.Error);
            yield break;
        }

        var relevantChunks = searchResult.Value;
        var context = BuildContext(relevantChunks);

        // Stream the answer
        await foreach (var chunk in GenerateAnswerStreamAsync(query.Question, context, query.ConversationHistory, ct))
        {
            yield return chunk;
        }
    }

    #endregion

    #region Conversations

    /// <summary>
    /// Create a new conversation.
    /// </summary>
    public async Task<Result<RagConversation>> CreateConversationAsync(
        string? collectionId,
        string? title = null,
        CancellationToken ct = default)
    {
        var conversation = new RagConversation
        {
            Id = Guid.NewGuid().ToString(),
            CollectionId = collectionId,
            Title = title ?? "New Conversation",
            Messages = [],
            CreatedAt = DateTimeOffset.UtcNow,
            UpdatedAt = DateTimeOffset.UtcNow
        };

        var result = await _vectorStore.CreateConversationAsync(conversation, ct);

        return result.IsSuccess
            ? Result<RagConversation>.Success(conversation)
            : Result<RagConversation>.Failure(result.Error);
    }

    /// <summary>
    /// Add a message to a conversation and get a response.
    /// </summary>
    public async Task<Result<RagMessage>> ChatAsync(
        string conversationId,
        string message,
        CancellationToken ct = default)
    {
        var convResult = await _vectorStore.GetConversationAsync(conversationId, ct);
        if (convResult.IsFailure)
            return Result<RagMessage>.Failure(convResult.Error);

        var conversation = convResult.Value;

        // Add user message
        var userMessage = new RagMessage
        {
            Id = Guid.NewGuid().ToString(),
            ConversationId = conversationId,
            Role = "user",
            Content = message,
            CreatedAt = DateTimeOffset.UtcNow
        };
        await _vectorStore.AddMessageAsync(userMessage, ct);

        // Query if collection is set
        string answer;
        List<RagSource>? sources = null;

        if (!string.IsNullOrEmpty(conversation.CollectionId))
        {
            var queryResult = await QueryAsync(
                conversation.CollectionId,
                new RagQuery
                {
                    Question = message,
                    ConversationHistory = conversation.Messages
                        .TakeLast(10)
                        .Select(m => (m.Role, m.Content))
                        .ToList()
                },
                ct);

            if (queryResult.IsFailure)
                return Result<RagMessage>.Failure(queryResult.Error);

            answer = queryResult.Value.Answer;
            sources = queryResult.Value.Sources;
        }
        else
        {
            // Direct LLM response without RAG
            var llmResult = await _llmProvider.CompleteAsync(
                new LlmRequest
                {
                    Messages = conversation.Messages
                        .Select(m => new LlmMessage { Role = m.Role, Content = m.Content })
                        .Append(new LlmMessage { Role = "user", Content = message })
                        .ToList()
                },
                ct);

            if (llmResult.IsFailure)
                return Result<RagMessage>.Failure(llmResult.Error);

            answer = llmResult.Value.Content ?? "";
        }

        // Add assistant message
        var assistantMessage = new RagMessage
        {
            Id = Guid.NewGuid().ToString(),
            ConversationId = conversationId,
            Role = "assistant",
            Content = answer,
            Sources = sources,
            CreatedAt = DateTimeOffset.UtcNow
        };
        await _vectorStore.AddMessageAsync(assistantMessage, ct);

        return Result<RagMessage>.Success(assistantMessage);
    }

    #endregion

    #region Private Methods

    private static List<string> ChunkContent(string content, int chunkSize, int overlap)
    {
        var chunks = new List<string>();
        var sentences = SplitIntoSentences(content);
        var currentChunk = new StringBuilder();
        var currentTokens = 0;

        foreach (var sentence in sentences)
        {
            var sentenceTokens = EstimateTokens(sentence);

            if (currentTokens + sentenceTokens > chunkSize && currentChunk.Length > 0)
            {
                chunks.Add(currentChunk.ToString().Trim());

                // Keep overlap
                var overlapText = GetOverlapText(currentChunk.ToString(), overlap);
                currentChunk.Clear();
                currentChunk.Append(overlapText);
                currentTokens = EstimateTokens(overlapText);
            }

            currentChunk.Append(sentence).Append(' ');
            currentTokens += sentenceTokens;
        }

        if (currentChunk.Length > 0)
        {
            chunks.Add(currentChunk.ToString().Trim());
        }

        return chunks;
    }

    private static List<string> SplitIntoSentences(string text)
    {
        var sentences = new List<string>();
        var current = new StringBuilder();

        foreach (var c in text)
        {
            current.Append(c);

            if (c == '.' || c == '!' || c == '?' || c == '\n')
            {
                var sentence = current.ToString().Trim();
                if (!string.IsNullOrWhiteSpace(sentence))
                {
                    sentences.Add(sentence);
                }
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            sentences.Add(current.ToString().Trim());
        }

        return sentences;
    }

    private static string GetOverlapText(string text, int overlapTokens)
    {
        var words = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var overlapWords = Math.Min(overlapTokens, words.Length / 2);
        return string.Join(' ', words.TakeLast(overlapWords));
    }

    private static int EstimateTokens(string text)
    {
        // Rough estimate: ~4 characters per token
        return (int)Math.Ceiling(text.Length / 4.0);
    }

    private static string ComputeHash(string content)
    {
        var bytes = SHA256.HashData(Encoding.UTF8.GetBytes(content));
        return Convert.ToHexString(bytes);
    }

    private static string ExtractTitle(string content)
    {
        var firstLine = content.Split('\n').FirstOrDefault()?.Trim() ?? "";
        return firstLine.Length > 100 ? firstLine[..100] + "..." : firstLine;
    }

    private static string BuildContext(List<ChunkSearchResult> chunks)
    {
        var sb = new StringBuilder();
        sb.AppendLine("Relevant information:");
        sb.AppendLine();

        foreach (var chunk in chunks)
        {
            sb.AppendLine($"[Source {chunk.Chunk.ChunkIndex + 1}]");
            sb.AppendLine(chunk.Chunk.Content);
            sb.AppendLine();
        }

        return sb.ToString();
    }

    private async Task<Result<string>> GenerateAnswerAsync(
        string question,
        string context,
        List<(string Role, string Content)>? history,
        CancellationToken ct)
    {
        var systemPrompt = """
            You are a helpful assistant that answers questions based on the provided context.

            Guidelines:
            - Only use information from the provided context
            - If the context doesn't contain relevant information, say so
            - Be concise and accurate
            - Cite sources when possible using [Source N] notation
            """;

        var messages = new List<LlmMessage>
        {
            new() { Role = "system", Content = systemPrompt }
        };

        if (history is { Count: > 0 })
        {
            foreach (var (role, content) in history)
            {
                messages.Add(new LlmMessage { Role = role, Content = content });
            }
        }

        messages.Add(new LlmMessage
        {
            Role = "user",
            Content = $"""
                Context:
                {context}

                Question: {question}

                Answer based on the context above:
                """
        });

        var result = await _llmProvider.CompleteAsync(
            new LlmRequest { Messages = messages },
            ct);

        return result.IsSuccess
            ? Result<string>.Success(result.Value.Content ?? "")
            : Result<string>.Failure(result.Error);
    }

    private async IAsyncEnumerable<Result<string>> GenerateAnswerStreamAsync(
        string question,
        string context,
        List<(string Role, string Content)>? history,
        [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken ct)
    {
        var systemPrompt = """
            You are a helpful assistant that answers questions based on the provided context.
            Only use information from the provided context.
            """;

        var messages = new List<LlmMessage>
        {
            new() { Role = "system", Content = systemPrompt },
            new()
            {
                Role = "user",
                Content = $"Context:\n{context}\n\nQuestion: {question}"
            }
        };

        await foreach (var chunk in _llmProvider.StreamAsync(new LlmRequest { Messages = messages }, ct))
        {
            yield return chunk;
        }
    }

    #endregion

    public ValueTask DisposeAsync()
    {
        return ValueTask.CompletedTask;
    }
}

#region Models

public record CreateCollectionRequest
{
    public required string Name { get; init; }
    public string? Description { get; init; }
    public string? EmbeddingModel { get; init; }
    public int? EmbeddingDimensions { get; init; }
    public int? ChunkSize { get; init; }
    public int? ChunkOverlap { get; init; }
}

public record RagCollection
{
    public required string Id { get; init; }
    public required string Name { get; init; }
    public string? Description { get; init; }
    public required string EmbeddingModel { get; init; }
    public required int EmbeddingDimensions { get; init; }
    public int ChunkSize { get; init; }
    public int ChunkOverlap { get; init; }
    public Dictionary<string, object>? Metadata { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public record IngestDocumentRequest
{
    public required string SourceUri { get; init; }
    public required string SourceType { get; init; }
    public string? Title { get; init; }
    public Dictionary<string, object>? Metadata { get; init; }
}

public record RagDocument
{
    public required string Id { get; init; }
    public required string CollectionId { get; init; }
    public required string SourceUri { get; init; }
    public required string SourceType { get; init; }
    public string? Title { get; init; }
    public required string ContentHash { get; init; }
    public Dictionary<string, object>? Metadata { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public record RagChunk
{
    public required string Id { get; init; }
    public required string DocumentId { get; init; }
    public required string CollectionId { get; init; }
    public int ChunkIndex { get; init; }
    public required string Content { get; init; }
    public required float[] Embedding { get; init; }
    public int TokenCount { get; init; }
    public Dictionary<string, object>? Metadata { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public record RagQuery
{
    public required string Question { get; init; }
    public int? TopK { get; init; }
    public float? ScoreThreshold { get; init; }
    public List<(string Role, string Content)>? ConversationHistory { get; init; }
}

public record RagQueryResult
{
    public required string Answer { get; init; }
    public required List<RagSource> Sources { get; init; }
    public double Confidence { get; init; }
}

public record RagSource
{
    public required string DocumentId { get; init; }
    public required string ChunkId { get; init; }
    public required string Content { get; init; }
    public float Score { get; init; }
}

public record RagConversation
{
    public required string Id { get; init; }
    public string? CollectionId { get; init; }
    public string? Title { get; init; }
    public List<RagMessage> Messages { get; init; } = [];
    public DateTimeOffset CreatedAt { get; init; }
    public DateTimeOffset UpdatedAt { get; init; }
}

public record RagMessage
{
    public required string Id { get; init; }
    public required string ConversationId { get; init; }
    public required string Role { get; init; }
    public required string Content { get; init; }
    public List<RagSource>? Sources { get; init; }
    public Dictionary<string, object>? Metadata { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
}

public record ChunkSearchResult
{
    public required RagChunk Chunk { get; init; }
    public float Score { get; init; }
}

#endregion

#region Interfaces

public interface IVectorStore
{
    Task<Result<RagCollection>> CreateCollectionAsync(RagCollection collection, CancellationToken ct = default);
    Task<Result<RagCollection>> GetCollectionAsync(string collectionId, CancellationToken ct = default);
    Task<Result<IReadOnlyList<RagCollection>>> ListCollectionsAsync(CancellationToken ct = default);
    Task<Result<Unit>> DeleteCollectionAsync(string collectionId, CancellationToken ct = default);

    Task<Result<Unit>> StoreDocumentAsync(RagDocument document, List<RagChunk> chunks, CancellationToken ct = default);
    Task<Result<RagDocument>> FindDocumentByHashAsync(string collectionId, string hash, CancellationToken ct = default);
    Task<Result<Unit>> DeleteDocumentAsync(string documentId, CancellationToken ct = default);

    Task<Result<List<ChunkSearchResult>>> SearchAsync(string collectionId, float[] queryEmbedding, int topK, float scoreThreshold, CancellationToken ct = default);

    Task<Result<Unit>> CreateConversationAsync(RagConversation conversation, CancellationToken ct = default);
    Task<Result<RagConversation>> GetConversationAsync(string conversationId, CancellationToken ct = default);
    Task<Result<Unit>> AddMessageAsync(RagMessage message, CancellationToken ct = default);
}

public interface IDocumentProcessor
{
    Task<Result<string>> ProcessAsync(string sourceUri, string sourceType, CancellationToken ct = default);
}

public interface IEmbeddingProvider
{
    Task<Result<float[]>> EmbedAsync(string text, string model, CancellationToken ct = default);
}

public interface ILlmProvider
{
    Task<Result<LlmResponse>> CompleteAsync(LlmRequest request, CancellationToken ct = default);
    IAsyncEnumerable<Result<string>> StreamAsync(LlmRequest request, CancellationToken ct = default);
}

public record LlmRequest
{
    public List<LlmMessage> Messages { get; init; } = [];
}

public record LlmMessage
{
    public required string Role { get; init; }
    public required string Content { get; init; }
}

public record LlmResponse
{
    public string? Content { get; init; }
}

#endregion
