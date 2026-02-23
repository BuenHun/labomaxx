using Microsoft.Data.Sqlite;

namespace LaboMax.Core.Data.Migrations;

/// <summary>
/// Add vector store tables for RAG capabilities.
/// </summary>
public sealed class M002_RagVectorStore : MigrationBase
{
    public override long Version => 2;
    public override string Name => "RagVectorStore";

    public override Task UpAsync(SqliteConnection connection, CancellationToken ct = default)
    {
        var statements = new[]
        {
            // Document collections
            """
            CREATE TABLE rag_collections (
                id TEXT PRIMARY KEY,
                name TEXT NOT NULL UNIQUE,
                description TEXT,
                embedding_model TEXT NOT NULL,
                embedding_dimensions INTEGER NOT NULL,
                chunk_size INTEGER NOT NULL DEFAULT 512,
                chunk_overlap INTEGER NOT NULL DEFAULT 50,
                metadata TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            )
            """,

            // Documents
            """
            CREATE TABLE rag_documents (
                id TEXT PRIMARY KEY,
                collection_id TEXT NOT NULL REFERENCES rag_collections(id) ON DELETE CASCADE,
                source_uri TEXT NOT NULL,
                source_type TEXT NOT NULL,
                title TEXT,
                content_hash TEXT NOT NULL,
                metadata TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            )
            """,

            "CREATE INDEX idx_rag_docs_collection ON rag_documents(collection_id)",
            "CREATE INDEX idx_rag_docs_source ON rag_documents(source_uri)",
            "CREATE UNIQUE INDEX idx_rag_docs_hash ON rag_documents(collection_id, content_hash)",

            // Document chunks with embeddings
            """
            CREATE TABLE rag_chunks (
                id TEXT PRIMARY KEY,
                document_id TEXT NOT NULL REFERENCES rag_documents(id) ON DELETE CASCADE,
                collection_id TEXT NOT NULL REFERENCES rag_collections(id) ON DELETE CASCADE,
                chunk_index INTEGER NOT NULL,
                content TEXT NOT NULL,
                embedding BLOB NOT NULL,
                token_count INTEGER NOT NULL,
                metadata TEXT,
                created_at TEXT NOT NULL
            )
            """,

            "CREATE INDEX idx_rag_chunks_document ON rag_chunks(document_id)",
            "CREATE INDEX idx_rag_chunks_collection ON rag_chunks(collection_id)",

            // Chat history for RAG conversations
            """
            CREATE TABLE rag_conversations (
                id TEXT PRIMARY KEY,
                collection_id TEXT REFERENCES rag_collections(id),
                title TEXT,
                created_at TEXT NOT NULL,
                updated_at TEXT NOT NULL
            )
            """,

            // Conversation messages
            """
            CREATE TABLE rag_messages (
                id TEXT PRIMARY KEY,
                conversation_id TEXT NOT NULL REFERENCES rag_conversations(id) ON DELETE CASCADE,
                role TEXT NOT NULL,
                content TEXT NOT NULL,
                sources TEXT,
                metadata TEXT,
                created_at TEXT NOT NULL
            )
            """,

            "CREATE INDEX idx_rag_messages_conv ON rag_messages(conversation_id)",

            // Retrieval cache for frequently accessed chunks
            """
            CREATE TABLE rag_retrieval_cache (
                query_hash TEXT PRIMARY KEY,
                collection_id TEXT NOT NULL,
                chunk_ids TEXT NOT NULL,
                scores TEXT NOT NULL,
                created_at TEXT NOT NULL,
                expires_at TEXT NOT NULL
            )
            """,

            "CREATE INDEX idx_rag_cache_expires ON rag_retrieval_cache(expires_at)"
        };

        return ExecuteAsync(connection, statements, ct);
    }

    public override Task DownAsync(SqliteConnection connection, CancellationToken ct = default)
    {
        var statements = new[]
        {
            "DROP TABLE IF EXISTS rag_retrieval_cache",
            "DROP TABLE IF EXISTS rag_messages",
            "DROP TABLE IF EXISTS rag_conversations",
            "DROP TABLE IF EXISTS rag_chunks",
            "DROP TABLE IF EXISTS rag_documents",
            "DROP TABLE IF EXISTS rag_collections"
        };

        return ExecuteAsync(connection, statements, ct);
    }
}
