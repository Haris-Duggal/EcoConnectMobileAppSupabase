using Microsoft.Data.Sqlite;
using Models.Chat;
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

namespace Services
{
    public class LocalChatDbService
    {
        private readonly string _dbPath;
        private bool _isInitialized;

        public LocalChatDbService(string? customDbPath = null)
        {
            if (!string.IsNullOrEmpty(customDbPath))
            {
                _dbPath = customDbPath;
            }
            else
            {
                var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                Directory.CreateDirectory(folder);
                _dbPath = Path.Combine(folder, "ecoconnect_trip_chat.db");
            }
        }

        public async Task InitializeDatabaseAsync()
        {
            if (_isInitialized) return;

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var createTableCmd = connection.CreateCommand();
            createTableCmd.CommandText = @"
                CREATE TABLE IF NOT EXISTS LocalMessages (
                    LocalId INTEGER PRIMARY KEY AUTOINCREMENT,
                    ConversationId INTEGER NOT NULL,
                    SenderUserId TEXT NOT NULL,
                    SenderName TEXT NOT NULL,
                    SenderAvatar TEXT,
                    Content TEXT NOT NULL,
                    ReplyToId INTEGER,
                    SentAt TEXT NOT NULL
                );
                CREATE INDEX IF NOT EXISTS IX_LocalMessages_ConversationId ON LocalMessages(ConversationId);
            ";
            await createTableCmd.ExecuteNonQueryAsync();
            _isInitialized = true;
        }

        public async Task SaveMessageAsync(ChatMessageModel message)
        {
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO LocalMessages (ConversationId, SenderUserId, SenderName, SenderAvatar, Content, ReplyToId, SentAt)
                VALUES (@ConversationId, @SenderUserId, @SenderName, @SenderAvatar, @Content, @ReplyToId, @SentAt);
                SELECT last_insert_rowid();
            ";
            cmd.Parameters.AddWithValue("@ConversationId", message.ConversationId);
            cmd.Parameters.AddWithValue("@SenderUserId", message.SenderUserId ?? string.Empty);
            cmd.Parameters.AddWithValue("@SenderName", message.SenderName ?? string.Empty);
            cmd.Parameters.AddWithValue("@SenderAvatar", (object?)message.SenderAvatar ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Content", message.Content ?? string.Empty);
            cmd.Parameters.AddWithValue("@ReplyToId", (object?)message.ReplyToId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@SentAt", message.SentAt.ToString("o"));

            var newId = await cmd.ExecuteScalarAsync();
            if (newId != null && long.TryParse(newId.ToString(), out var parsedId))
            {
                message.LocalId = parsedId;
            }
        }

        public async Task<List<ChatMessageModel>> GetMessagesAsync(long conversationId, string currentUserId)
        {
            await InitializeDatabaseAsync();

            var list = new List<ChatMessageModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT LocalId, ConversationId, SenderUserId, SenderName, SenderAvatar, Content, ReplyToId, SentAt
                FROM LocalMessages
                WHERE ConversationId = @ConversationId
                ORDER BY LocalId ASC
            ";
            cmd.Parameters.AddWithValue("@ConversationId", conversationId);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var senderUserId = reader.GetString(2);
                list.Add(new ChatMessageModel
                {
                    LocalId = reader.GetInt64(0),
                    ConversationId = reader.GetInt64(1),
                    SenderUserId = senderUserId,
                    SenderName = reader.GetString(3),
                    SenderAvatar = reader.IsDBNull(4) ? null : reader.GetString(4),
                    Content = reader.GetString(5),
                    ReplyToId = reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    SentAt = DateTime.TryParse(reader.GetString(7), out var dt) ? dt : DateTime.UtcNow,
                    IsMe = !string.IsNullOrEmpty(currentUserId) && string.Equals(senderUserId, currentUserId, StringComparison.OrdinalIgnoreCase)
                });
            }

            return list;
        }

        public async Task ClearMessagesAsync(long conversationId)
        {
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var cmd = connection.CreateCommand();
            cmd.CommandText = "DELETE FROM LocalMessages WHERE ConversationId = @ConversationId";
            cmd.Parameters.AddWithValue("@ConversationId", conversationId);
            await cmd.ExecuteNonQueryAsync();
        }
    }
}
