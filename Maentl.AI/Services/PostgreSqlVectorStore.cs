using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Threading.Tasks;
using Maentl.AI.Interfaces;
using Maentl.AI.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Npgsql;

namespace Maentl.AI.Services
{
    /// <summary>
    /// Vector store implementation using PostgreSQL with pgvector extension
    /// </summary>
    public class PostgreSqlVectorStore : IVectorStore
    {
        private readonly string _connectionString;
        private readonly ILogger<PostgreSqlVectorStore> _logger;
        private readonly string _tableName = "document_vectors";
        
        /// <summary>
        /// Constructor
        /// </summary>
        public PostgreSqlVectorStore(string connectionString, ILogger<PostgreSqlVectorStore> logger)
        {
            _connectionString = connectionString;
            _logger = logger;
        }

        /// <summary>
        /// Initialize the vector store, creating tables if they don't exist
        /// </summary>
        public async Task InitializeAsync()
        {
            try
            {
                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();
                    
                    // Check if pgvector extension is installed
                    using (var cmd = new NpgsqlCommand("CREATE EXTENSION IF NOT EXISTS vector;", connection))
                    {
                        await cmd.ExecuteNonQueryAsync();
                    }
                    
                    // Create table if it doesn't exist
                    var createTableSql = $@"
                        CREATE TABLE IF NOT EXISTS {_tableName} (
                            id TEXT PRIMARY KEY,
                            vector vector(1536),
                            metadata JSONB,
                            created_at TIMESTAMP DEFAULT CURRENT_TIMESTAMP
                        );
                    ";
                    
                    using (var cmd = new NpgsqlCommand(createTableSql, connection))
                    {
                        await cmd.ExecuteNonQueryAsync();
                    }
                    
                    // Create index for fast similarity search
                    var createIndexSql = $@"
                        CREATE INDEX IF NOT EXISTS {_tableName}_vector_idx 
                        ON {_tableName} 
                        USING ivfflat (vector vector_cosine_ops)
                        WITH (lists = 100);
                    ";
                    
                    using (var cmd = new NpgsqlCommand(createIndexSql, connection))
                    {
                        await cmd.ExecuteNonQueryAsync();
                    }
                    
                    _logger.LogInformation("Vector store initialized successfully");
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error initializing vector store: {Message}", ex.Message);
                throw;
            }
        }

        /// <inheritdoc/>
        public async Task StoreVectorAsync(string id, float[] vector, Dictionary<string, object> metadata)
        {
            try
            {
                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();
                    
                    // Convert vector to PostgreSQL vector format
                    string vectorStr = $"[{string.Join(",", vector)}]";
                    string metadataJson = JsonSerializer.Serialize(metadata);
                    
                    // Use upsert (insert or update)
                    var sql = $@"
                        INSERT INTO {_tableName} (id, vector, metadata)
                        VALUES (@id, @vector, @metadata::jsonb)
                        ON CONFLICT (id) DO UPDATE
                        SET vector = @vector, metadata = @metadata::jsonb;
                    ";
                    
                    using (var cmd = new NpgsqlCommand(sql, connection))
                    {
                        cmd.Parameters.AddWithValue("id", id);
                        cmd.Parameters.AddWithValue("vector", vectorStr);
                        cmd.Parameters.AddWithValue("metadata", metadataJson);
                        
                        await cmd.ExecuteNonQueryAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error storing vector: {Message}", ex.Message);
                throw;
            }
        }

        /// <inheritdoc/>
        public async Task<List<VectorSearchResult>> SearchAsync(float[] queryVector, int maxResults = 5)
        {
            try
            {
                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();
                    
                    // Convert query vector to PostgreSQL vector format
                    string vectorStr = $"[{string.Join(",", queryVector)}]";
                    
                    // Perform cosine similarity search
                    var sql = $@"
                        SELECT id, metadata, 1 - (vector <=> @queryVector::vector) as score
                        FROM {_tableName}
                        ORDER BY score DESC
                        LIMIT @limit;
                    ";
                    
                    using (var cmd = new NpgsqlCommand(sql, connection))
                    {
                        cmd.Parameters.AddWithValue("queryVector", vectorStr);
                        cmd.Parameters.AddWithValue("limit", maxResults);
                        
                        var results = new List<VectorSearchResult>();
                        
                        using (var reader = await cmd.ExecuteReaderAsync())
                        {
                            while (await reader.ReadAsync())
                            {
                                var id = reader.GetString(0);
                                var metadataJson = reader.GetString(1);
                                var score = reader.GetDouble(2);
                                
                                var metadata = JsonSerializer.Deserialize<Dictionary<string, object>>(
                                    metadataJson,
                                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true }
                                );
                                
                                results.Add(new VectorSearchResult
                                {
                                    Id = id,
                                    Metadata = metadata,
                                    Score = score
                                });
                            }
                        }
                        
                        return results;
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error searching vectors: {Message}", ex.Message);
                throw;
            }
        }

        /// <inheritdoc/>
        public async Task DeleteVectorAsync(string id)
        {
            try
            {
                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();
                    
                    var sql = $"DELETE FROM {_tableName} WHERE id = @id;";
                    
                    using (var cmd = new NpgsqlCommand(sql, connection))
                    {
                        cmd.Parameters.AddWithValue("id", id);
                        await cmd.ExecuteNonQueryAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error deleting vector: {Message}", ex.Message);
                throw;
            }
        }

        /// <inheritdoc/>
        public async Task ClearAllVectorsAsync()
        {
            try
            {
                using (var connection = new NpgsqlConnection(_connectionString))
                {
                    await connection.OpenAsync();
                    
                    var sql = $"TRUNCATE TABLE {_tableName};";
                    
                    using (var cmd = new NpgsqlCommand(sql, connection))
                    {
                        await cmd.ExecuteNonQueryAsync();
                    }
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error clearing vectors: {Message}", ex.Message);
                throw;
            }
        }
    }
}
