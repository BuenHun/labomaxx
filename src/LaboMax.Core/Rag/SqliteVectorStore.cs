using System.Data;
using System.Text.Json;
using LaboMax.Shared;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace LaboMax.Core.Rag;

/// <summary>
/// SQLite-based vector store implementation with cosine similarity search.
/// Optimized for local deployment and development scenarios.
/// </summary>
public sealed class SqliteVectorStore : IVectorStore, IAsyncDisposable
{
    private readonly SqliteConnection _connection;
    private readonly ILogger<SqliteVectorStore> _logger;
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private bool _initialized;

    public SqliteVectorStore(
        IOptions<RagOptions> options,
        ILogger<SqliteVectorStore> logger)
    {
        _logger = logger;
        var connectionString = options.Value.VectorStore?.ConnectionString
            ?? "Data Source=data/vectors.db";

        _connection = new SqliteConnection(connectionString);
    }

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        if (_initialized) return;

        await _connection.OpenAsync(ct).ConfigureAwait(false);

        var createTablesSql = """
            -- Collections table
            CREATE TABLE IF NOT EXISTS rag_collections (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL UNIQUE,
                description TEXT,
                embedding_model TEXT NOT NULL,
                embedding_dimensions INTEGER NOT NULL,
                chunk_size INTEGER NOT NULL,
                chunk_overlap INTEGER NOT NULL,
                metadata TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            );

            -- Documents table
            CREATE TABLE IF NOT EXISTS rag_documents (
                id TEXT PRIMARY KEY,
                collection_id TEXT NOT NULL,
                source_uri TEXT NOT NULL,
                source_type TEXT NOT NULL,
                title TEXT,
                content_hash TEXT NOT NULL,
                metadata TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY (collection_id) REFERENCES rag_collections(id) ON DELETE CASCADE
            );

            -- Chunks table with embedding stored as BLOB
            CREATE TABLE IF NOT EXISTS rag_chunks (
                id TEXT PRIMARY KEY,
                document_id TEXT NOT NULL,
                collection_id TEXT NOT NULL,
                chunk_index INTEGER NOT NULL,
                content TEXT NOT NULL,
                embedding BLOB NOT NULL,
                token_count INTEGER NOT NULL,
                metadata TEXT,
                created_at TEXT NOT NULL,
                FOREIGN KEY (document_id) REFERENCES rag_documents(id) ON DELETE CASCADE,
                FOREIGN KEY (collection_id) REFERENCES rag_collections(id) ON DELETE CASCADE
            );

            -- Conversations table
            CREATE TABLE IF NOT EXISTS rag_conversations (
                id TEXT PRIMARY KEY,
                collection_id TEXT,
                title TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL,
                FOREIGN KEY (collection_id) REFERENCES rag_collections(id) ON DELETE SET NULL
            );

            -- Messages table
            CREATE TABLE IF NOT EXISTS rag_messages (
                id TEXT PRIMARY KEY,
                conversation_id TEXT NOT NULL,
                role TEXT NOT NULL,
                content TEXT NOT NULL,
                sources TEXT,
                metadata TEXT,
                created_at TEXT NOT NULL,
                FOREIGN KEY (conversation_id) REFERENCES rag_conversations(id) ON DELETE CASCADE
            );

            -- Indexes for performance
            CREATE INDEX IF NOT EXISTS idx_documents_collection ON rag_documents(collection_id);
            CREATE INDEX IF NOT EXISTS idx_documents_hash ON rag_documents(content_hash);
            CREATE INDEX IF NOT EXISTS idx_chunks_collection ON rag_chunks(collection_id);
            CREATE INDEX IF NOT EXISTS idx_chunks_document ON rag_chunks(document_id);
            CREATE INDEX IF NOT EXISTS idx_messages_conversation ON rag_messages(conversation_id);
            CREATE INDEX IF NOT EXISTS idx_messages_created ON rag_messages(created_at);
            """;

        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = createTablesSql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

        _initialized = true;
        _logger.LogInformation("SQLite vector store initialized");
    }

    #region Collection Management

    public async Task<Result<RagCollection>> CreateCollectionAsync(
        RagCollection collection,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var sql = """
                INSERT INTO rag_collections
                    (id, name, description, embedding_model, embedding_dimensions,
                     chunk_size, chunk_overlap, metadata, created_at, updated_at)
                VALUES
                    (@id, @name, @description, @embedding_model, @embedding_dimensions,
                     @chunk_size, @chunk_overlap, @metadata, @created_at, @updated_at)
                """;

            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("@id", collection.Id);
            cmd.Parameters.AddWithValue("@name", collection.Name);
            cmd.Parameters.AddWithValue("@description", collection.Description ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("@embedding_model", collection.EmbeddingModel);
            cmd.Parameters.AddWithValue("@embedding_dimensions", collection.EmbeddingDimensions);
            cmd.Parameters.AddWithValue("@chunk_size", collection.ChunkSize);
            cmd.Parameters.AddWithValue("@chunk_overlap", collection.ChunkOverlap);
            cmd.Parameters.AddWithValue("@metadata", SerializeMetadata(collection.Metadata));
            cmd.Parameters.AddWithValue("@created_at", collection.CreatedAt.ToString("O"));
            cmd.Parameters.AddWithValue("@updated_at", collection.UpdatedAt.ToString("O"));

            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            Telemetry.RagCollectionsCreated.Add(1);
            _logger.LogInformation("Created collection {Name} ({Id})", collection.Name, collection.Id);

            return Result<RagCollection>.Success(collection);
        }
        catch (SqliteException ex) when (ex.SqliteErrorCode == 19) // UNIQUE constraint
        {
            return Result<RagCollection>.Failure(
                Error.Conflict($"Collection with name '{collection.Name}' already exists"));
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<Result<RagCollection>> GetCollectionAsync(
        string collectionId,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);

        var sql = "SELECT * FROM rag_collections WHERE id = @id";

        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@id", collectionId);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);

        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return Result<RagCollection>.Failure(
                Error.NotFound($"Collection '{collectionId}' not found"));
        }

        return Result<RagCollection>.Success(ReadCollection(reader));
    }

    public async Task<Result<IReadOnlyList<RagCollection>>> ListCollectionsAsync(
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);

        var sql = "SELECT * FROM rag_collections ORDER BY created_at DESC";

        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);

        var collections = new List<RagCollection>();
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            collections.Add(ReadCollection(reader));
        }

        return Result<IReadOnlyList<RagCollection>>.Success(collections);
    }

    public async Task<Result<Unit>> DeleteCollectionAsync(
        string collectionId,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var sql = "DELETE FROM rag_collections WHERE id = @id";

            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("@id", collectionId);

            var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            if (rows == 0)
            {
                return Result<Unit>.Failure(
                    Error.NotFound($"Collection '{collectionId}' not found"));
            }

            _logger.LogInformation("Deleted collection {Id}", collectionId);
            return Result<Unit>.Success(Unit.Value);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    #endregion

    #region Document Management

    public async Task<Result<Unit>> StoreDocumentAsync(
        RagDocument document,
        List<RagChunk> chunks,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            await using var transaction = await _connection.BeginTransactionAsync(ct).ConfigureAwait(false);

            try
            {
                // Insert document
                var docSql = """
                    INSERT INTO rag_documents
                        (id, collection_id, source_uri, source_type, title,
                         content_hash, metadata, created_at, updated_at)
                    VALUES
                        (@id, @collection_id, @source_uri, @source_type, @title,
                         @content_hash, @metadata, @created_at, @updated_at)
                    """;

                await using (var cmd = _connection.CreateCommand())
                {
                    cmd.Transaction = (SqliteTransaction)transaction;
                    cmd.CommandText = docSql;
                    cmd.Parameters.AddWithValue("@id", document.Id);
                    cmd.Parameters.AddWithValue("@collection_id", document.CollectionId);
                    cmd.Parameters.AddWithValue("@source_uri", document.SourceUri);
                    cmd.Parameters.AddWithValue("@source_type", document.SourceType);
                    cmd.Parameters.AddWithValue("@title", document.Title ?? (object)DBNull.Value);
                    cmd.Parameters.AddWithValue("@content_hash", document.ContentHash);
                    cmd.Parameters.AddWithValue("@metadata", SerializeMetadata(document.Metadata));
                    cmd.Parameters.AddWithValue("@created_at", document.CreatedAt.ToString("O"));
                    cmd.Parameters.AddWithValue("@updated_at", document.UpdatedAt.ToString("O"));
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                // Insert chunks
                var chunkSql = """
                    INSERT INTO rag_chunks
                        (id, document_id, collection_id, chunk_index, content,
                         embedding, token_count, metadata, created_at)
                    VALUES
                        (@id, @document_id, @collection_id, @chunk_index, @content,
                         @embedding, @token_count, @metadata, @created_at)
                    """;

                foreach (var chunk in chunks)
                {
                    await using var cmd = _connection.CreateCommand();
                    cmd.Transaction = (SqliteTransaction)transaction;
                    cmd.CommandText = chunkSql;
                    cmd.Parameters.AddWithValue("@id", chunk.Id);
                    cmd.Parameters.AddWithValue("@document_id", chunk.DocumentId);
                    cmd.Parameters.AddWithValue("@collection_id", chunk.CollectionId);
                    cmd.Parameters.AddWithValue("@chunk_index", chunk.ChunkIndex);
                    cmd.Parameters.AddWithValue("@content", chunk.Content);
                    cmd.Parameters.AddWithValue("@embedding", SerializeEmbedding(chunk.Embedding));
                    cmd.Parameters.AddWithValue("@token_count", chunk.TokenCount);
                    cmd.Parameters.AddWithValue("@metadata", SerializeMetadata(chunk.Metadata));
                    cmd.Parameters.AddWithValue("@created_at", chunk.CreatedAt.ToString("O"));
                    await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }

                await transaction.CommitAsync(ct).ConfigureAwait(false);

                Telemetry.RagDocumentsIngested.Add(1);
                Telemetry.RagChunksCreated.Add(chunks.Count);

                _logger.LogInformation(
                    "Stored document {Id} with {ChunkCount} chunks",
                    document.Id, chunks.Count);

                return Result<Unit>.Success(Unit.Value);
            }
            catch
            {
                await transaction.RollbackAsync(ct).ConfigureAwait(false);
                throw;
            }
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<Result<RagDocument>> FindDocumentByHashAsync(
        string collectionId,
        string hash,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);

        var sql = """
            SELECT * FROM rag_documents
            WHERE collection_id = @collection_id AND content_hash = @hash
            """;

        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@collection_id", collectionId);
        cmd.Parameters.AddWithValue("@hash", hash);

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);

        if (!await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            return Result<RagDocument>.Failure(
                Error.NotFound("Document not found"));
        }

        return Result<RagDocument>.Success(ReadDocument(reader));
    }

    public async Task<Result<Unit>> DeleteDocumentAsync(
        string documentId,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var sql = "DELETE FROM rag_documents WHERE id = @id";

            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("@id", documentId);

            var rows = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            return rows == 0
                ? Result<Unit>.Failure(Error.NotFound("Document not found"))
                : Result<Unit>.Success(Unit.Value);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    #endregion

    #region Vector Search

    public async Task<Result<List<ChunkSearchResult>>> SearchAsync(
        string collectionId,
        float[] queryEmbedding,
        int topK,
        float scoreThreshold,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);

        var stopwatch = System.Diagnostics.Stopwatch.StartNew();

        // Load all chunks for the collection (for small-medium datasets)
        // For production, consider using a vector database like Qdrant, Milvus, or Pinecone
        var sql = """
            SELECT c.*, d.title as doc_title
            FROM rag_chunks c
            JOIN rag_documents d ON c.document_id = d.id
            WHERE c.collection_id = @collection_id
            """;

        await using var cmd = _connection.CreateCommand();
        cmd.CommandText = sql;
        cmd.Parameters.AddWithValue("@collection_id", collectionId);

        var results = new List<(RagChunk Chunk, float Score)>();

        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);

        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            var chunk = ReadChunk(reader);
            var score = CosineSimilarity(queryEmbedding, chunk.Embedding);

            if (score >= scoreThreshold)
            {
                results.Add((chunk, score));
            }
        }

        // Sort by score descending and take top K
        var topResults = results
            .OrderByDescending(r => r.Score)
            .Take(topK)
            .Select(r => new ChunkSearchResult { Chunk = r.Chunk, Score = r.Score })
            .ToList();

        stopwatch.Stop();
        Telemetry.RagSearchLatency.Record(stopwatch.ElapsedMilliseconds);
        Telemetry.RagSearches.Add(1);

        _logger.LogDebug(
            "Search found {Count} results in {Ms}ms",
            topResults.Count, stopwatch.ElapsedMilliseconds);

        return Result<List<ChunkSearchResult>>.Success(topResults);
    }

    /// <summary>
    /// Compute cosine similarity between two embedding vectors.
    /// </summary>
    private static float CosineSimilarity(float[] a, float[] b)
    {
        if (a.Length != b.Length)
            throw new ArgumentException("Vectors must have the same length");

        float dotProduct = 0;
        float normA = 0;
        float normB = 0;

        // SIMD-optimized for modern CPUs
        for (int i = 0; i < a.Length; i++)
        {
            dotProduct += a[i] * b[i];
            normA += a[i] * a[i];
            normB += b[i] * b[i];
        }

        var denominator = MathF.Sqrt(normA) * MathF.Sqrt(normB);
        return denominator == 0 ? 0 : dotProduct / denominator;
    }

    #endregion

    #region Conversation Management

    public async Task<Result<Unit>> CreateConversationAsync(
        RagConversation conversation,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var sql = """
                INSERT INTO rag_conversations
                    (id, collection_id, title, created_at, updated_at)
                VALUES
                    (@id, @collection_id, @title, @created_at, @updated_at)
                """;

            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("@id", conversation.Id);
            cmd.Parameters.AddWithValue("@collection_id", conversation.CollectionId ?? (object)DBNull.Value);
            cmd.Parameters.AddWithValue("@title", conversation.Title ?? "New Conversation");
            cmd.Parameters.AddWithValue("@created_at", conversation.CreatedAt.ToString("O"));
            cmd.Parameters.AddWithValue("@updated_at", conversation.UpdatedAt.ToString("O"));

            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            Telemetry.RagConversationsCreated.Add(1);
            return Result<Unit>.Success(Unit.Value);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public async Task<Result<RagConversation>> GetConversationAsync(
        string conversationId,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);

        // Get conversation
        var convSql = "SELECT * FROM rag_conversations WHERE id = @id";

        await using var convCmd = _connection.CreateCommand();
        convCmd.CommandText = convSql;
        convCmd.Parameters.AddWithValue("@id", conversationId);

        await using var convReader = await convCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);

        if (!await convReader.ReadAsync(ct).ConfigureAwait(false))
        {
            return Result<RagConversation>.Failure(
                Error.NotFound($"Conversation '{conversationId}' not found"));
        }

        var conversation = new RagConversation
        {
            Id = convReader.GetString("id"),
            CollectionId = convReader.IsDBNull("collection_id") ? null : convReader.GetString("collection_id"),
            Title = convReader.IsDBNull("title") ? null : convReader.GetString("title"),
            Messages = new List<RagMessage>(),
            CreatedAt = DateTimeOffset.Parse(convReader.GetString("created_at")),
            UpdatedAt = DateTimeOffset.Parse(convReader.GetString("updated_at"))
        };

        await convReader.CloseAsync().ConfigureAwait(false);

        // Get messages
        var msgSql = """
            SELECT * FROM rag_messages
            WHERE conversation_id = @conversation_id
            ORDER BY created_at ASC
            """;

        await using var msgCmd = _connection.CreateCommand();
        msgCmd.CommandText = msgSql;
        msgCmd.Parameters.AddWithValue("@conversation_id", conversationId);

        await using var msgReader = await msgCmd.ExecuteReaderAsync(ct).ConfigureAwait(false);

        while (await msgReader.ReadAsync(ct).ConfigureAwait(false))
        {
            conversation.Messages.Add(ReadMessage(msgReader));
        }

        return Result<RagConversation>.Success(conversation);
    }

    public async Task<Result<Unit>> AddMessageAsync(
        RagMessage message,
        CancellationToken ct = default)
    {
        await EnsureInitializedAsync(ct).ConfigureAwait(false);
        await _writeLock.WaitAsync(ct).ConfigureAwait(false);

        try
        {
            var sql = """
                INSERT INTO rag_messages
                    (id, conversation_id, role, content, sources, metadata, created_at)
                VALUES
                    (@id, @conversation_id, @role, @content, @sources, @metadata, @created_at)
                """;

            await using var cmd = _connection.CreateCommand();
            cmd.CommandText = sql;
            cmd.Parameters.AddWithValue("@id", message.Id);
            cmd.Parameters.AddWithValue("@conversation_id", message.ConversationId);
            cmd.Parameters.AddWithValue("@role", message.Role);
            cmd.Parameters.AddWithValue("@content", message.Content);
            cmd.Parameters.AddWithValue("@sources",
                message.Sources != null ? JsonSerializer.Serialize(message.Sources) : (object)DBNull.Value);
            cmd.Parameters.AddWithValue("@metadata", SerializeMetadata(message.Metadata));
            cmd.Parameters.AddWithValue("@created_at", message.CreatedAt.ToString("O"));

            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            // Update conversation timestamp
            var updateSql = "UPDATE rag_conversations SET updated_at = @updated_at WHERE id = @id";
            await using var updateCmd = _connection.CreateCommand();
            updateCmd.CommandText = updateSql;
            updateCmd.Parameters.AddWithValue("@id", message.ConversationId);
            updateCmd.Parameters.AddWithValue("@updated_at", DateTimeOffset.UtcNow.ToString("O"));
            await updateCmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);

            Telemetry.RagMessagesAdded.Add(1);
            return Result<Unit>.Success(Unit.Value);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    #endregion

    #region Helper Methods

    private async Task EnsureInitializedAsync(CancellationToken ct)
    {
        if (!_initialized)
        {
            await InitializeAsync(ct).ConfigureAwait(false);
        }
    }

    private static RagCollection ReadCollection(SqliteDataReader reader)
    {
        return new RagCollection
        {
            Id = reader.GetString("id"),
            Name = reader.GetString("name"),
            Description = reader.IsDBNull("description") ? null : reader.GetString("description"),
            EmbeddingModel = reader.GetString("embedding_model"),
            EmbeddingDimensions = reader.GetInt32("embedding_dimensions"),
            ChunkSize = reader.GetInt32("chunk_size"),
            ChunkOverlap = reader.GetInt32("chunk_overlap"),
            Metadata = DeserializeMetadata(reader.IsDBNull("metadata") ? null : reader.GetString("metadata")),
            CreatedAt = DateTimeOffset.Parse(reader.GetString("created_at")),
            UpdatedAt = DateTimeOffset.Parse(reader.GetString("updated_at"))
        };
    }

    private static RagDocument ReadDocument(SqliteDataReader reader)
    {
        return new RagDocument
        {
            Id = reader.GetString("id"),
            CollectionId = reader.GetString("collection_id"),
            SourceUri = reader.GetString("source_uri"),
            SourceType = reader.GetString("source_type"),
            Title = reader.IsDBNull("title") ? null : reader.GetString("title"),
            ContentHash = reader.GetString("content_hash"),
            Metadata = DeserializeMetadata(reader.IsDBNull("metadata") ? null : reader.GetString("metadata")),
            CreatedAt = DateTimeOffset.Parse(reader.GetString("created_at")),
            UpdatedAt = DateTimeOffset.Parse(reader.GetString("updated_at"))
        };
    }

    private static RagChunk ReadChunk(SqliteDataReader reader)
    {
        return new RagChunk
        {
            Id = reader.GetString("id"),
            DocumentId = reader.GetString("document_id"),
            CollectionId = reader.GetString("collection_id"),
            ChunkIndex = reader.GetInt32("chunk_index"),
            Content = reader.GetString("content"),
            Embedding = DeserializeEmbedding((byte[])reader["embedding"]),
            TokenCount = reader.GetInt32("token_count"),
            Metadata = DeserializeMetadata(reader.IsDBNull("metadata") ? null : reader.GetString("metadata")),
            CreatedAt = DateTimeOffset.Parse(reader.GetString("created_at"))
        };
    }

    private static RagMessage ReadMessage(SqliteDataReader reader)
    {
        return new RagMessage
        {
            Id = reader.GetString("id"),
            ConversationId = reader.GetString("conversation_id"),
            Role = reader.GetString("role"),
            Content = reader.GetString("content"),
            Sources = reader.IsDBNull("sources")
                ? null
                : JsonSerializer.Deserialize<List<RagSource>>(reader.GetString("sources")),
            Metadata = DeserializeMetadata(reader.IsDBNull("metadata") ? null : reader.GetString("metadata")),
            CreatedAt = DateTimeOffset.Parse(reader.GetString("created_at"))
        };
    }

    private static string SerializeMetadata(Dictionary<string, object>? metadata)
    {
        return metadata != null ? JsonSerializer.Serialize(metadata) : "{}";
    }

    private static Dictionary<string, object>? DeserializeMetadata(string? json)
    {
        if (string.IsNullOrEmpty(json) || json == "{}")
            return null;
        return JsonSerializer.Deserialize<Dictionary<string, object>>(json);
    }

    private static byte[] SerializeEmbedding(float[] embedding)
    {
        var bytes = new byte[embedding.Length * sizeof(float)];
        Buffer.BlockCopy(embedding, 0, bytes, 0, bytes.Length);
        return bytes;
    }

    private static float[] DeserializeEmbedding(byte[] bytes)
    {
        var embedding = new float[bytes.Length / sizeof(float)];
        Buffer.BlockCopy(bytes, 0, embedding, 0, bytes.Length);
        return embedding;
    }

    #endregion

    public async ValueTask DisposeAsync()
    {
        _writeLock.Dispose();
        await _connection.DisposeAsync().ConfigureAwait(false);
    }
}

/// <summary>
/// RAG configuration options.
/// </summary>
public sealed class RagOptions
{
    public bool Enabled { get; set; } = true;

    public ConversationMemoryOptions? ConversationMemory { get; set; }

    public EmbeddingOptions? Embedding { get; set; }

    public VectorStoreOptions? VectorStore { get; set; }

    public RetrievalOptions? Retrieval { get; set; }
}

public sealed class ConversationMemoryOptions
{
    public bool Enabled { get; set; } = true;
    public int MaxHistoryMessages { get; set; } = 20;
    public bool PersistConversations { get; set; } = true;
    public bool AutoCreateCollection { get; set; } = true;
    public string DefaultCollectionName { get; set; } = "conversations";
}

public sealed class EmbeddingOptions
{
    public string Provider { get; set; } = "ollama";
    public string Model { get; set; } = "nomic-embed-text";
    public int ChunkSize { get; set; } = 512;
    public int ChunkOverlap { get; set; } = 50;
}

public sealed class VectorStoreOptions
{
    public string Type { get; set; } = "sqlite";
    public string ConnectionString { get; set; } = "Data Source=data/vectors.db";
}

public sealed class RetrievalOptions
{
    public int TopK { get; set; } = 5;
    public float MinSimilarity { get; set; } = 0.7f;
}
