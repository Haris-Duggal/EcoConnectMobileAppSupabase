using Microsoft.Data.Sqlite;
using Models.Chat;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Services
{
    public class LocalChatDbService
    {
        private readonly string _dbPath;
        private readonly SemaphoreSlim _initLock = new(1, 1);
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

            await _initLock.WaitAsync();
            try
            {
                if (_isInitialized) return;

                using var connection = new SqliteConnection($"Data Source={_dbPath}");
                await connection.OpenAsync();

                using (var walCmd = connection.CreateCommand())
                {
                    walCmd.CommandText = "PRAGMA journal_mode=WAL;";
                    await walCmd.ExecuteNonQueryAsync();
                }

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
                        SentAt TEXT NOT NULL,
                        SyncStatus TEXT NOT NULL DEFAULT 'Synced'
                    );
                    CREATE INDEX IF NOT EXISTS IX_LocalMessages_ConversationId ON LocalMessages(ConversationId);
                ";
                await createTableCmd.ExecuteNonQueryAsync();

                // Non-destructive migration for existing installs missing SyncStatus column
                bool hasSyncStatus = false;
                using (var pragmaCmd = connection.CreateCommand())
                {
                    pragmaCmd.CommandText = "PRAGMA table_info(LocalMessages);";
                    using var reader = await pragmaCmd.ExecuteReaderAsync();
                    while (await reader.ReadAsync())
                    {
                        var colName = reader.GetString(1);
                        if (string.Equals(colName, "SyncStatus", StringComparison.OrdinalIgnoreCase))
                        {
                            hasSyncStatus = true;
                            break;
                        }
                    }
                }

                if (!hasSyncStatus)
                {
                    using var alterCmd = connection.CreateCommand();
                    alterCmd.CommandText = "ALTER TABLE LocalMessages ADD COLUMN SyncStatus TEXT NOT NULL DEFAULT 'Synced';";
                    await alterCmd.ExecuteNonQueryAsync();
                }

                _isInitialized = true;
            }
            finally
            {
                _initLock.Release();
            }
        }

        public async Task SaveMessageAsync(ChatMessageModel message)
        {
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var syncStatus = string.IsNullOrWhiteSpace(message.SyncStatus) ? "Synced" : message.SyncStatus;

            var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO LocalMessages (ConversationId, SenderUserId, SenderName, SenderAvatar, Content, ReplyToId, SentAt, SyncStatus)
                VALUES (@ConversationId, @SenderUserId, @SenderName, @SenderAvatar, @Content, @ReplyToId, @SentAt, @SyncStatus);
                SELECT last_insert_rowid();
            ";
            cmd.Parameters.AddWithValue("@ConversationId", message.ConversationId);
            cmd.Parameters.AddWithValue("@SenderUserId", message.SenderUserId ?? string.Empty);
            cmd.Parameters.AddWithValue("@SenderName", message.SenderName ?? string.Empty);
            cmd.Parameters.AddWithValue("@SenderAvatar", (object?)message.SenderAvatar ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@Content", message.Content ?? string.Empty);
            cmd.Parameters.AddWithValue("@ReplyToId", (object?)message.ReplyToId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@SentAt", message.SentAt.ToString("o"));
            cmd.Parameters.AddWithValue("@SyncStatus", syncStatus);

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
                SELECT LocalId, ConversationId, SenderUserId, SenderName, SenderAvatar, Content, ReplyToId, SentAt, SyncStatus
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
                    IsMe = !string.IsNullOrEmpty(currentUserId) && string.Equals(senderUserId, currentUserId, StringComparison.OrdinalIgnoreCase),
                    SyncStatus = reader.IsDBNull(8) ? "Synced" : reader.GetString(8)
                });
            }

            return list;
        }

        public async Task<List<ChatMessageModel>> GetPendingMessagesAsync()
        {
            await InitializeDatabaseAsync();

            var list = new List<ChatMessageModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT LocalId, ConversationId, SenderUserId, SenderName, SenderAvatar, Content, ReplyToId, SentAt, SyncStatus
                FROM LocalMessages
                WHERE SyncStatus = 'Pending'
                ORDER BY LocalId ASC;
            ";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                list.Add(new ChatMessageModel
                {
                    LocalId = reader.GetInt64(0),
                    ConversationId = reader.GetInt64(1),
                    SenderUserId = reader.GetString(2),
                    SenderName = reader.GetString(3),
                    SenderAvatar = reader.IsDBNull(4) ? null : reader.GetString(4),
                    Content = reader.GetString(5),
                    ReplyToId = reader.IsDBNull(6) ? null : reader.GetInt64(6),
                    SentAt = DateTime.TryParse(reader.GetString(7), out var dt) ? dt : DateTime.UtcNow,
                    IsMe = true,
                    SyncStatus = reader.IsDBNull(8) ? "Pending" : reader.GetString(8)
                });
            }

            return list;
        }

        public async Task<int> GetPendingMessageCountAsync()
        {
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM LocalMessages WHERE SyncStatus = 'Pending';";
            var res = await cmd.ExecuteScalarAsync();
            return res != null && int.TryParse(res.ToString(), out var count) ? count : 0;
        }

        public async Task MarkMessageSyncedAsync(long localId)
        {
            if (localId <= 0) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE LocalMessages SET SyncStatus = 'Synced' WHERE LocalId = @LocalId;";
            cmd.Parameters.AddWithValue("@LocalId", localId);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task SyncRemoteMessagesAsync(long conversationId, List<ChatMessageModel> remoteMessages)
        {
            if (conversationId <= 0 || remoteMessages == null || remoteMessages.Count == 0)
                return;

            await InitializeDatabaseAsync();
            var existingMessages = await GetMessagesAsync(conversationId, string.Empty);

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            using var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = tx;
            insertCmd.CommandText = @"
                INSERT INTO LocalMessages (ConversationId, SenderUserId, SenderName, SenderAvatar, Content, ReplyToId, SentAt, SyncStatus)
                VALUES (@ConversationId, @SenderUserId, @SenderName, @SenderAvatar, @Content, @ReplyToId, @SentAt, 'Synced');
            ";

            var pConvId = insertCmd.Parameters.Add("@ConversationId", SqliteType.Integer);
            var pSenderId = insertCmd.Parameters.Add("@SenderUserId", SqliteType.Text);
            var pSenderName = insertCmd.Parameters.Add("@SenderName", SqliteType.Text);
            var pSenderAvatar = insertCmd.Parameters.Add("@SenderAvatar", SqliteType.Text);
            var pContent = insertCmd.Parameters.Add("@Content", SqliteType.Text);
            var pReplyTo = insertCmd.Parameters.Add("@ReplyToId", SqliteType.Integer);
            var pSentAt = insertCmd.Parameters.Add("@SentAt", SqliteType.Text);

            foreach (var r in remoteMessages.OrderBy(m => m.SentAt))
            {
                var alreadyCached = existingMessages.Any(existing =>
                    string.Equals(existing.SenderUserId, r.SenderUserId, StringComparison.OrdinalIgnoreCase) &&
                    string.Equals(existing.Content, r.Content, StringComparison.Ordinal) &&
                    Math.Abs((existing.SentAt - r.SentAt).TotalSeconds) < 10);

                if (alreadyCached) continue;

                pConvId.Value = conversationId;
                pSenderId.Value = r.SenderUserId ?? string.Empty;
                pSenderName.Value = r.SenderName ?? string.Empty;
                pSenderAvatar.Value = (object?)r.SenderAvatar ?? DBNull.Value;
                pContent.Value = r.Content ?? string.Empty;
                pReplyTo.Value = r.ReplyToId.HasValue ? r.ReplyToId.Value : DBNull.Value;
                pSentAt.Value = r.SentAt.ToString("o");
                await insertCmd.ExecuteNonQueryAsync();

                existingMessages.Add(r);
            }

            await tx.CommitAsync();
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
