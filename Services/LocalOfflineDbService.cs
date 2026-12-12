using Microsoft.Data.Sqlite;
using Models.Agency;
using Models.Booking;
using Models.Chat;
using Models.Package;
using Models.Tour;
using Models.Tourist;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Services
{
    public class LocalOfflineDbService
    {
        private readonly string _dbPath;
        private readonly SemaphoreSlim _initLock = new(1, 1);
        private bool _isInitialized;

        private static readonly JsonSerializerOptions _jsonOptions = new()
        {
            PropertyNameCaseInsensitive = true
        };

        public LocalOfflineDbService(string? customDbPath = null)
        {
            if (!string.IsNullOrEmpty(customDbPath))
            {
                _dbPath = customDbPath;
            }
            else
            {
                var folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                Directory.CreateDirectory(folder);
                _dbPath = Path.Combine(folder, "ecoconnect_offline.db");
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

                using var walCmd = connection.CreateCommand();
                walCmd.CommandText = "PRAGMA journal_mode=WAL;";
                await walCmd.ExecuteNonQueryAsync();

                using var cmd = connection.CreateCommand();
                cmd.CommandText = @"
                    CREATE TABLE IF NOT EXISTS CachedTrips (
                        UserId TEXT NOT NULL,
                        BookingId INTEGER NOT NULL,
                        ScheduleId INTEGER,
                        Status TEXT NOT NULL,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL,
                        PRIMARY KEY (UserId, BookingId)
                    );
                    CREATE INDEX IF NOT EXISTS IX_CachedTrips_UserId ON CachedTrips(UserId);

                    CREATE TABLE IF NOT EXISTS CachedItineraries (
                        ScheduleId INTEGER NOT NULL PRIMARY KEY,
                        PackageId TEXT,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS CachedConversations (
                        UserId TEXT NOT NULL,
                        ConversationId INTEGER NOT NULL,
                        ScheduleId INTEGER NOT NULL,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL,
                        PRIMARY KEY (UserId, ConversationId)
                    );

                    CREATE TABLE IF NOT EXISTS CachedTripMembers (
                        ConversationId INTEGER NOT NULL PRIMARY KEY,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS CachedProfiles (
                        UserId TEXT NOT NULL PRIMARY KEY,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS CachedMarketplaceTours (
                        ScheduleId INTEGER NOT NULL PRIMARY KEY,
                        PackageId TEXT,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS OfflinePhotoQueue (
                        QueueId INTEGER PRIMARY KEY AUTOINCREMENT,
                        UserId TEXT NOT NULL,
                        ScheduleId INTEGER NOT NULL,
                        TripTitle TEXT,
                        LocalFilePath TEXT NOT NULL,
                        FileName TEXT NOT NULL,
                        ContentType TEXT NOT NULL,
                        Caption TEXT,
                        CreatedAtUtc TEXT NOT NULL,
                        SyncStatus TEXT NOT NULL DEFAULT 'Pending',
                        LastError TEXT
                    );

                    CREATE TABLE IF NOT EXISTS CachedTripWallMedia (
                        MediaId INTEGER NOT NULL PRIMARY KEY,
                        ScheduleId INTEGER NOT NULL,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_CachedTripWallMedia_ScheduleId ON CachedTripWallMedia(ScheduleId);

                    CREATE TABLE IF NOT EXISTS AgencyOfflineRoster (
                        BookingId INTEGER NOT NULL PRIMARY KEY,
                        AgencyId TEXT NOT NULL,
                        ScheduleId INTEGER NOT NULL,
                        PayloadJson TEXT NOT NULL,
                        IsCheckedIn INTEGER NOT NULL DEFAULT 0,
                        CheckedInAtUtc TEXT,
                        PendingCheckInSync INTEGER NOT NULL DEFAULT 0,
                        LastSyncedAtUtc TEXT NOT NULL
                    );
                    CREATE INDEX IF NOT EXISTS IX_AgencyOfflineRoster_AgencySchedule ON AgencyOfflineRoster(AgencyId, ScheduleId);

                    CREATE TABLE IF NOT EXISTS CachedAgencyProfiles (
                        UserId TEXT NOT NULL PRIMARY KEY,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL
                    );

                    CREATE TABLE IF NOT EXISTS CachedAgencySchedules (
                        AgencyId TEXT NOT NULL,
                        ScheduleId INTEGER NOT NULL,
                        PayloadJson TEXT NOT NULL,
                        LastSyncedAtUtc TEXT NOT NULL,
                        PRIMARY KEY (AgencyId, ScheduleId)
                    );
                ";
                await cmd.ExecuteNonQueryAsync();
                _isInitialized = true;
            }
            finally
            {
                _initLock.Release();
            }
        }

        public async Task SaveUserBookingsAsync(string userId, List<BookingResponseModel> bookings)
        {
            if (string.IsNullOrWhiteSpace(userId)) return;
            await InitializeDatabaseAsync();

            var nowUtc = DateTime.UtcNow;
            var nowStr = nowUtc.ToString("o");

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            using (var deleteCmd = connection.CreateCommand())
            {
                deleteCmd.Transaction = tx;
                deleteCmd.CommandText = "DELETE FROM CachedTrips WHERE UserId = @UserId;";
                deleteCmd.Parameters.AddWithValue("@UserId", userId);
                await deleteCmd.ExecuteNonQueryAsync();
            }

            if (bookings != null && bookings.Count > 0)
            {
                using var insertCmd = connection.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = @"
                    INSERT OR REPLACE INTO CachedTrips (UserId, BookingId, ScheduleId, Status, PayloadJson, LastSyncedAtUtc)
                    VALUES (@UserId, @BookingId, @ScheduleId, @Status, @PayloadJson, @LastSyncedAtUtc);
                ";
                var pUser = insertCmd.Parameters.Add("@UserId", SqliteType.Text);
                var pBookingId = insertCmd.Parameters.Add("@BookingId", SqliteType.Integer);
                var pScheduleId = insertCmd.Parameters.Add("@ScheduleId", SqliteType.Integer);
                var pStatus = insertCmd.Parameters.Add("@Status", SqliteType.Text);
                var pPayload = insertCmd.Parameters.Add("@PayloadJson", SqliteType.Text);
                var pSynced = insertCmd.Parameters.Add("@LastSyncedAtUtc", SqliteType.Text);

                foreach (var booking in bookings)
                {
                    booking.IsCachedOffline = true;
                    booking.LastSyncedAtUtc = nowUtc;

                    pUser.Value = userId;
                    pBookingId.Value = booking.BookingId;
                    pScheduleId.Value = booking.ScheduleId.HasValue ? booking.ScheduleId.Value : DBNull.Value;
                    pStatus.Value = booking.Status ?? string.Empty;
                    pPayload.Value = JsonSerializer.Serialize(booking, _jsonOptions);
                    pSynced.Value = nowStr;
                    await insertCmd.ExecuteNonQueryAsync();
                }
            }

            await tx.CommitAsync();
        }

        public async Task<List<BookingResponseModel>> GetUserBookingsAsync(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return new List<BookingResponseModel>();
            await InitializeDatabaseAsync();

            var list = new List<BookingResponseModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT PayloadJson, LastSyncedAtUtc
                FROM CachedTrips
                WHERE UserId = @UserId;
            ";
            cmd.Parameters.AddWithValue("@UserId", userId);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var json = reader.GetString(0);
                var syncedStr = reader.GetString(1);
                var syncedAt = ParseUtcTimestamp(syncedStr);

                try
                {
                    var booking = JsonSerializer.Deserialize<BookingResponseModel>(json, _jsonOptions);
                    if (booking == null) continue;

                    booking.IsCachedOffline = true;
                    booking.LastSyncedAtUtc = syncedAt;

                    // Re-evaluate dynamic Completed transition offline based on StartDate/StartTime/Days
                    if (string.Equals(booking.Status, "Confirmed", StringComparison.OrdinalIgnoreCase) &&
                        booking.StartDate.HasValue)
                    {
                        var days = Math.Max(1, booking.Days ?? 1);
                        var endDateTime = booking.StartDate.Value.Date
                            .Add(booking.StartTime ?? TimeSpan.Zero)
                            .AddDays(days);
                        if (DateTime.UtcNow > endDateTime)
                        {
                            booking.Status = "Completed";
                        }
                    }

                    list.Add(booking);
                }
                catch { }
            }

            return list.OrderByDescending(b => b.CreatedAt).ToList();
        }

        public async Task SaveItineraryAsync(TourDetailsModel details)
        {
            if (details == null || details.ScheduleId <= 0) return;
            await InitializeDatabaseAsync();

            var nowStr = DateTime.UtcNow.ToString("o");
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT OR REPLACE INTO CachedItineraries (ScheduleId, PackageId, PayloadJson, LastSyncedAtUtc)
                VALUES (@ScheduleId, @PackageId, @PayloadJson, @LastSyncedAtUtc);
            ";
            cmd.Parameters.AddWithValue("@ScheduleId", details.ScheduleId);
            cmd.Parameters.AddWithValue("@PackageId", (object?)details.PackageId ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@PayloadJson", JsonSerializer.Serialize(details, _jsonOptions));
            cmd.Parameters.AddWithValue("@LastSyncedAtUtc", nowStr);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<(TourDetailsModel? Details, DateTime? LastSyncedAtUtc)> GetItineraryAsync(int scheduleId)
        {
            if (scheduleId <= 0) return (null, null);
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT PayloadJson, LastSyncedAtUtc
                FROM CachedItineraries
                WHERE ScheduleId = @ScheduleId
                LIMIT 1;
            ";
            cmd.Parameters.AddWithValue("@ScheduleId", scheduleId);

            using var reader = await cmd.ExecuteReaderAsync();
            if (!await reader.ReadAsync())
                return (null, null);

            try
            {
                var details = JsonSerializer.Deserialize<TourDetailsModel>(reader.GetString(0), _jsonOptions);
                var synced = ParseUtcTimestamp(reader.GetString(1));
                return (details, synced);
            }
            catch
            {
                return (null, null);
            }
        }

        public async Task<Dictionary<int, DateTime>> GetCachedItineraryTimestampsAsync(IEnumerable<int> scheduleIds)
        {
            var result = new Dictionary<int, DateTime>();
            var distinctIds = scheduleIds?.Where(id => id > 0).Distinct().ToList() ?? new List<int>();
            if (distinctIds.Count == 0) return result;

            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            var paramNames = new List<string>(distinctIds.Count);
            for (int i = 0; i < distinctIds.Count; i++)
            {
                var pName = $"@id{i}";
                paramNames.Add(pName);
                cmd.Parameters.AddWithValue(pName, distinctIds[i]);
            }

            cmd.CommandText = $@"
                SELECT ScheduleId, LastSyncedAtUtc
                FROM CachedItineraries
                WHERE ScheduleId IN ({string.Join(",", paramNames)});
            ";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var schedId = reader.GetInt32(0);
                var syncedAt = ParseUtcTimestamp(reader.GetString(1));
                if (syncedAt.HasValue)
                {
                    result[schedId] = syncedAt.Value;
                }
            }

            return result;
        }

        public async Task SaveUserConversationsAsync(string userId, List<TripConversationModel> conversations)
        {
            if (string.IsNullOrWhiteSpace(userId)) return;
            await InitializeDatabaseAsync();

            var nowStr = DateTime.UtcNow.ToString("o");
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            using (var deleteCmd = connection.CreateCommand())
            {
                deleteCmd.Transaction = tx;
                deleteCmd.CommandText = "DELETE FROM CachedConversations WHERE UserId = @UserId;";
                deleteCmd.Parameters.AddWithValue("@UserId", userId);
                await deleteCmd.ExecuteNonQueryAsync();
            }

            if (conversations != null && conversations.Count > 0)
            {
                using var insertCmd = connection.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = @"
                    INSERT OR REPLACE INTO CachedConversations (UserId, ConversationId, ScheduleId, PayloadJson, LastSyncedAtUtc)
                    VALUES (@UserId, @ConversationId, @ScheduleId, @PayloadJson, @LastSyncedAtUtc);
                ";
                var pUser = insertCmd.Parameters.Add("@UserId", SqliteType.Text);
                var pConvId = insertCmd.Parameters.Add("@ConversationId", SqliteType.Integer);
                var pSchedId = insertCmd.Parameters.Add("@ScheduleId", SqliteType.Integer);
                var pPayload = insertCmd.Parameters.Add("@PayloadJson", SqliteType.Text);
                var pSynced = insertCmd.Parameters.Add("@LastSyncedAtUtc", SqliteType.Text);

                foreach (var conv in conversations)
                {
                    pUser.Value = userId;
                    pConvId.Value = conv.ConversationId;
                    pSchedId.Value = conv.ScheduleId;
                    pPayload.Value = JsonSerializer.Serialize(conv, _jsonOptions);
                    pSynced.Value = nowStr;
                    await insertCmd.ExecuteNonQueryAsync();
                }
            }

            await tx.CommitAsync();
        }

        public async Task<List<TripConversationModel>> GetUserConversationsAsync(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return new List<TripConversationModel>();
            await InitializeDatabaseAsync();

            var list = new List<TripConversationModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT PayloadJson
                FROM CachedConversations
                WHERE UserId = @UserId;
            ";
            cmd.Parameters.AddWithValue("@UserId", userId);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                try
                {
                    var conv = JsonSerializer.Deserialize<TripConversationModel>(reader.GetString(0), _jsonOptions);
                    if (conv != null) list.Add(conv);
                }
                catch { }
            }

            return list.OrderByDescending(c => c.StartDate).ToList();
        }

        public async Task SaveTripMembersAsync(long conversationId, List<TripMemberModel> members)
        {
            if (conversationId <= 0 || members == null) return;
            await InitializeDatabaseAsync();

            var nowStr = DateTime.UtcNow.ToString("o");
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT OR REPLACE INTO CachedTripMembers (ConversationId, PayloadJson, LastSyncedAtUtc)
                VALUES (@ConversationId, @PayloadJson, @LastSyncedAtUtc);
            ";
            cmd.Parameters.AddWithValue("@ConversationId", conversationId);
            cmd.Parameters.AddWithValue("@PayloadJson", JsonSerializer.Serialize(members, _jsonOptions));
            cmd.Parameters.AddWithValue("@LastSyncedAtUtc", nowStr);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<List<TripMemberModel>> GetTripMembersAsync(long conversationId)
        {
            if (conversationId <= 0) return new List<TripMemberModel>();
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT PayloadJson
                FROM CachedTripMembers
                WHERE ConversationId = @ConversationId
                LIMIT 1;
            ";
            cmd.Parameters.AddWithValue("@ConversationId", conversationId);

            var raw = await cmd.ExecuteScalarAsync() as string;
            if (string.IsNullOrWhiteSpace(raw)) return new List<TripMemberModel>();

            try
            {
                return JsonSerializer.Deserialize<List<TripMemberModel>>(raw, _jsonOptions) ?? new List<TripMemberModel>();
            }
            catch
            {
                return new List<TripMemberModel>();
            }
        }

        public async Task SaveTouristProfileAsync(string userId, TouristProfileModel profile)
        {
            if (string.IsNullOrWhiteSpace(userId) || profile == null) return;
            await InitializeDatabaseAsync();

            var nowStr = DateTime.UtcNow.ToString("o");
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT OR REPLACE INTO CachedProfiles (UserId, PayloadJson, LastSyncedAtUtc)
                VALUES (@UserId, @PayloadJson, @LastSyncedAtUtc);
            ";
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@PayloadJson", JsonSerializer.Serialize(profile, _jsonOptions));
            cmd.Parameters.AddWithValue("@LastSyncedAtUtc", nowStr);
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<TouristProfileModel?> GetTouristProfileAsync(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return null;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT PayloadJson
                FROM CachedProfiles
                WHERE UserId = @UserId
                LIMIT 1;
            ";
            cmd.Parameters.AddWithValue("@UserId", userId);

            var raw = await cmd.ExecuteScalarAsync() as string;
            if (string.IsNullOrWhiteSpace(raw)) return null;

            try
            {
                return JsonSerializer.Deserialize<TouristProfileModel>(raw, _jsonOptions);
            }
            catch
            {
                return null;
            }
        }

        public async Task SaveMarketplaceToursAsync(List<TourPackageModel> tours)
        {
            if (tours == null) return;
            await InitializeDatabaseAsync();

            var nowStr = DateTime.UtcNow.ToString("o");
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            using (var deleteCmd = connection.CreateCommand())
            {
                deleteCmd.Transaction = tx;
                deleteCmd.CommandText = "DELETE FROM CachedMarketplaceTours;";
                await deleteCmd.ExecuteNonQueryAsync();
            }

            if (tours.Count > 0)
            {
                using var insertCmd = connection.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = @"
                    INSERT OR REPLACE INTO CachedMarketplaceTours (ScheduleId, PackageId, PayloadJson, LastSyncedAtUtc)
                    VALUES (@ScheduleId, @PackageId, @PayloadJson, @LastSyncedAtUtc);
                ";
                var pSched = insertCmd.Parameters.Add("@ScheduleId", SqliteType.Integer);
                var pPkg = insertCmd.Parameters.Add("@PackageId", SqliteType.Text);
                var pPayload = insertCmd.Parameters.Add("@PayloadJson", SqliteType.Text);
                var pSynced = insertCmd.Parameters.Add("@LastSyncedAtUtc", SqliteType.Text);

                foreach (var tour in tours)
                {
                    pSched.Value = tour.ScheduleId;
                    pPkg.Value = (object?)tour.PackageId ?? DBNull.Value;
                    pPayload.Value = JsonSerializer.Serialize(tour, _jsonOptions);
                    pSynced.Value = nowStr;
                    await insertCmd.ExecuteNonQueryAsync();
                }
            }

            await tx.CommitAsync();
        }

        public async Task<List<TourPackageModel>> GetMarketplaceToursAsync()
        {
            await InitializeDatabaseAsync();

            var list = new List<TourPackageModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT PayloadJson FROM CachedMarketplaceTours;";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                try
                {
                    var tour = JsonSerializer.Deserialize<TourPackageModel>(reader.GetString(0), _jsonOptions);
                    if (tour != null) list.Add(tour);
                }
                catch { }
            }

            return list;
        }

        public async Task ClearUserOfflineDataAsync(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            foreach (var table in new[] { "CachedTrips", "CachedConversations", "CachedProfiles", "CachedAgencyProfiles" })
            {
                using var cmd = connection.CreateCommand();
                cmd.Transaction = tx;
                cmd.CommandText = $"DELETE FROM {table} WHERE UserId = @UserId;";
                cmd.Parameters.AddWithValue("@UserId", userId);
                await cmd.ExecuteNonQueryAsync();
            }

            await tx.CommitAsync();
        }

        // ── Trip Wall Media Cache & Offline Photo Queue ──

        public async Task SaveTripWallMediaAsync(IEnumerable<int> queriedScheduleIds, List<TripWallMediaModel> mediaList)
        {
            var ids = queriedScheduleIds?.Where(id => id > 0).Distinct().ToList() ?? new List<int>();
            if (ids.Count == 0) return;

            await InitializeDatabaseAsync();
            var nowStr = DateTime.UtcNow.ToString("o");

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            using (var deleteCmd = connection.CreateCommand())
            {
                deleteCmd.Transaction = tx;
                var pNames = new List<string>(ids.Count);
                for (int i = 0; i < ids.Count; i++)
                {
                    var p = $"@sid{i}";
                    pNames.Add(p);
                    deleteCmd.Parameters.AddWithValue(p, ids[i]);
                }
                deleteCmd.CommandText = $"DELETE FROM CachedTripWallMedia WHERE ScheduleId IN ({string.Join(",", pNames)});";
                await deleteCmd.ExecuteNonQueryAsync();
            }

            if (mediaList != null && mediaList.Count > 0)
            {
                using var insertCmd = connection.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = @"
                    INSERT OR REPLACE INTO CachedTripWallMedia (MediaId, ScheduleId, PayloadJson, LastSyncedAtUtc)
                    VALUES (@MediaId, @ScheduleId, @PayloadJson, @LastSyncedAtUtc);
                ";
                var pMediaId = insertCmd.Parameters.Add("@MediaId", SqliteType.Integer);
                var pSchedId = insertCmd.Parameters.Add("@ScheduleId", SqliteType.Integer);
                var pPayload = insertCmd.Parameters.Add("@PayloadJson", SqliteType.Text);
                var pSynced = insertCmd.Parameters.Add("@LastSyncedAtUtc", SqliteType.Text);

                foreach (var item in mediaList)
                {
                    pMediaId.Value = item.MediaId;
                    pSchedId.Value = item.ScheduleId;
                    pPayload.Value = JsonSerializer.Serialize(item, _jsonOptions);
                    pSynced.Value = nowStr;
                    await insertCmd.ExecuteNonQueryAsync();
                }
            }

            await tx.CommitAsync();
        }

        public async Task<List<TripWallMediaModel>> GetTripWallMediaAsync(IEnumerable<int> scheduleIds)
        {
            var ids = scheduleIds?.Where(id => id > 0).Distinct().ToList() ?? new List<int>();
            if (ids.Count == 0) return new List<TripWallMediaModel>();

            await InitializeDatabaseAsync();

            var list = new List<TripWallMediaModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            var pNames = new List<string>(ids.Count);
            for (int i = 0; i < ids.Count; i++)
            {
                var p = $"@sid{i}";
                pNames.Add(p);
                cmd.Parameters.AddWithValue(p, ids[i]);
            }
            cmd.CommandText = $@"
                SELECT PayloadJson
                FROM CachedTripWallMedia
                WHERE ScheduleId IN ({string.Join(",", pNames)});
            ";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                try
                {
                    var item = JsonSerializer.Deserialize<TripWallMediaModel>(reader.GetString(0), _jsonOptions);
                    if (item != null) list.Add(item);
                }
                catch { }
            }

            return list.OrderByDescending(m => m.CreatedAt).ToList();
        }

        public async Task UpsertSingleTripWallMediaAsync(TripWallMediaModel media)
        {
            if (media == null || media.MediaId <= 0) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT OR REPLACE INTO CachedTripWallMedia (MediaId, ScheduleId, PayloadJson, LastSyncedAtUtc)
                VALUES (@MediaId, @ScheduleId, @PayloadJson, @LastSyncedAtUtc);
            ";
            cmd.Parameters.AddWithValue("@MediaId", media.MediaId);
            cmd.Parameters.AddWithValue("@ScheduleId", media.ScheduleId);
            cmd.Parameters.AddWithValue("@PayloadJson", JsonSerializer.Serialize(media, _jsonOptions));
            cmd.Parameters.AddWithValue("@LastSyncedAtUtc", DateTime.UtcNow.ToString("o"));
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task EnqueueOfflinePhotoAsync(OfflinePhotoQueueItemModel item)
        {
            if (item == null) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO OfflinePhotoQueue (UserId, ScheduleId, TripTitle, LocalFilePath, FileName, ContentType, Caption, CreatedAtUtc, SyncStatus, LastError)
                VALUES (@UserId, @ScheduleId, @TripTitle, @LocalFilePath, @FileName, @ContentType, @Caption, @CreatedAtUtc, @SyncStatus, @LastError);
                SELECT last_insert_rowid();
            ";
            cmd.Parameters.AddWithValue("@UserId", item.UserId ?? string.Empty);
            cmd.Parameters.AddWithValue("@ScheduleId", item.ScheduleId);
            cmd.Parameters.AddWithValue("@TripTitle", (object?)item.TripTitle ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@LocalFilePath", item.LocalFilePath ?? string.Empty);
            cmd.Parameters.AddWithValue("@FileName", item.FileName ?? string.Empty);
            cmd.Parameters.AddWithValue("@ContentType", string.IsNullOrWhiteSpace(item.ContentType) ? "image/jpeg" : item.ContentType);
            cmd.Parameters.AddWithValue("@Caption", (object?)item.Caption ?? DBNull.Value);
            cmd.Parameters.AddWithValue("@CreatedAtUtc", item.CreatedAtUtc.ToString("o"));
            cmd.Parameters.AddWithValue("@SyncStatus", string.IsNullOrWhiteSpace(item.SyncStatus) ? "Pending" : item.SyncStatus);
            cmd.Parameters.AddWithValue("@LastError", (object?)item.LastError ?? DBNull.Value);

            var idObj = await cmd.ExecuteScalarAsync();
            if (idObj != null && long.TryParse(idObj.ToString(), out var qid))
            {
                item.QueueId = qid;
            }
        }

        public async Task<List<OfflinePhotoQueueItemModel>> GetOfflinePhotoQueueAsync(
            string? userId = null,
            bool includePreviewDataUri = false,
            bool oldestFirst = false)
        {
            await InitializeDatabaseAsync();

            var list = new List<OfflinePhotoQueueItemModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            var orderDir = oldestFirst ? "ASC" : "DESC";
            if (!string.IsNullOrWhiteSpace(userId))
            {
                cmd.CommandText = $@"
                    SELECT QueueId, UserId, ScheduleId, TripTitle, LocalFilePath, FileName, ContentType, Caption, CreatedAtUtc, SyncStatus, LastError
                    FROM OfflinePhotoQueue
                    WHERE UserId = @UserId
                    ORDER BY QueueId {orderDir};
                ";
                cmd.Parameters.AddWithValue("@UserId", userId);
            }
            else
            {
                cmd.CommandText = $@"
                    SELECT QueueId, UserId, ScheduleId, TripTitle, LocalFilePath, FileName, ContentType, Caption, CreatedAtUtc, SyncStatus, LastError
                    FROM OfflinePhotoQueue
                    ORDER BY QueueId {orderDir};
                ";
            }

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var item = new OfflinePhotoQueueItemModel
                {
                    QueueId = reader.GetInt64(0),
                    UserId = reader.GetString(1),
                    ScheduleId = reader.GetInt32(2),
                    TripTitle = reader.IsDBNull(3) ? null : reader.GetString(3),
                    LocalFilePath = reader.GetString(4),
                    FileName = reader.GetString(5),
                    ContentType = reader.GetString(6),
                    Caption = reader.IsDBNull(7) ? null : reader.GetString(7),
                    CreatedAtUtc = ParseUtcTimestamp(reader.GetString(8)) ?? DateTime.UtcNow,
                    SyncStatus = reader.IsDBNull(9) ? "Pending" : reader.GetString(9),
                    LastError = reader.IsDBNull(10) ? null : reader.GetString(10)
                };

                if (includePreviewDataUri && !string.IsNullOrWhiteSpace(item.LocalFilePath) && File.Exists(item.LocalFilePath))
                {
                    try
                    {
                        var info = new FileInfo(item.LocalFilePath);
                        if (info.Length > 0 && info.Length <= 8 * 1024 * 1024)
                        {
                            var bytes = await File.ReadAllBytesAsync(item.LocalFilePath);
                            item.PreviewDataUri = $"data:{item.ContentType};base64,{Convert.ToBase64String(bytes)}";
                        }
                    }
                    catch { }
                }

                list.Add(item);
            }

            return list;
        }

        public async Task<int> GetPendingPhotoQueueCountAsync()
        {
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM OfflinePhotoQueue WHERE SyncStatus = 'Pending';";
            var res = await cmd.ExecuteScalarAsync();
            return res != null && int.TryParse(res.ToString(), out var count) ? count : 0;
        }

        public async Task DeleteOfflinePhotoQueueItemAsync(long queueId, bool deleteLocalFile = true)
        {
            if (queueId <= 0) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            string? path = null;
            if (deleteLocalFile)
            {
                using var selectCmd = connection.CreateCommand();
                selectCmd.CommandText = "SELECT LocalFilePath FROM OfflinePhotoQueue WHERE QueueId = @QueueId LIMIT 1;";
                selectCmd.Parameters.AddWithValue("@QueueId", queueId);
                path = await selectCmd.ExecuteScalarAsync() as string;
            }

            using (var deleteCmd = connection.CreateCommand())
            {
                deleteCmd.CommandText = "DELETE FROM OfflinePhotoQueue WHERE QueueId = @QueueId;";
                deleteCmd.Parameters.AddWithValue("@QueueId", queueId);
                await deleteCmd.ExecuteNonQueryAsync();
            }

            if (deleteLocalFile && !string.IsNullOrWhiteSpace(path) && File.Exists(path))
            {
                try { File.Delete(path); } catch { }
            }
        }

        public async Task UpdateOfflinePhotoErrorAsync(long queueId, string error)
        {
            if (queueId <= 0) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "UPDATE OfflinePhotoQueue SET LastError = @Error WHERE QueueId = @QueueId;";
            cmd.Parameters.AddWithValue("@QueueId", queueId);
            cmd.Parameters.AddWithValue("@Error", error ?? string.Empty);
            await cmd.ExecuteNonQueryAsync();
        }

        // ── Agency Profiles, Schedules & Offline Passenger Roster ──

        public async Task SaveAgencyProfileAsync(string userId, AgencyResponseModel agency)
        {
            if (string.IsNullOrWhiteSpace(userId) || agency == null) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                INSERT OR REPLACE INTO CachedAgencyProfiles (UserId, PayloadJson, LastSyncedAtUtc)
                VALUES (@UserId, @PayloadJson, @LastSyncedAtUtc);
            ";
            cmd.Parameters.AddWithValue("@UserId", userId);
            cmd.Parameters.AddWithValue("@PayloadJson", JsonSerializer.Serialize(agency, _jsonOptions));
            cmd.Parameters.AddWithValue("@LastSyncedAtUtc", DateTime.UtcNow.ToString("o"));
            await cmd.ExecuteNonQueryAsync();
        }

        public async Task<AgencyResponseModel?> GetAgencyProfileAsync(string userId)
        {
            if (string.IsNullOrWhiteSpace(userId)) return null;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT PayloadJson FROM CachedAgencyProfiles WHERE UserId = @UserId LIMIT 1;";
            cmd.Parameters.AddWithValue("@UserId", userId);

            var raw = await cmd.ExecuteScalarAsync() as string;
            if (string.IsNullOrWhiteSpace(raw)) return null;

            try
            {
                return JsonSerializer.Deserialize<AgencyResponseModel>(raw, _jsonOptions);
            }
            catch
            {
                return null;
            }
        }

        public async Task SaveAgencySchedulesAsync(string agencyId, List<ScheduleResponseModel> schedules)
        {
            if (string.IsNullOrWhiteSpace(agencyId) || schedules == null) return;
            await InitializeDatabaseAsync();

            var nowStr = DateTime.UtcNow.ToString("o");
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            using (var deleteCmd = connection.CreateCommand())
            {
                deleteCmd.Transaction = tx;
                deleteCmd.CommandText = "DELETE FROM CachedAgencySchedules WHERE AgencyId = @AgencyId;";
                deleteCmd.Parameters.AddWithValue("@AgencyId", agencyId);
                await deleteCmd.ExecuteNonQueryAsync();
            }

            if (schedules.Count > 0)
            {
                using var insertCmd = connection.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = @"
                    INSERT OR REPLACE INTO CachedAgencySchedules (AgencyId, ScheduleId, PayloadJson, LastSyncedAtUtc)
                    VALUES (@AgencyId, @ScheduleId, @PayloadJson, @LastSyncedAtUtc);
                ";
                var pAgency = insertCmd.Parameters.Add("@AgencyId", SqliteType.Text);
                var pSched = insertCmd.Parameters.Add("@ScheduleId", SqliteType.Integer);
                var pPayload = insertCmd.Parameters.Add("@PayloadJson", SqliteType.Text);
                var pSynced = insertCmd.Parameters.Add("@LastSyncedAtUtc", SqliteType.Text);

                foreach (var sched in schedules)
                {
                    pAgency.Value = agencyId;
                    pSched.Value = sched.ScheduleId;
                    pPayload.Value = JsonSerializer.Serialize(sched, _jsonOptions);
                    pSynced.Value = nowStr;
                    await insertCmd.ExecuteNonQueryAsync();
                }
            }

            await tx.CommitAsync();
        }

        public async Task<List<ScheduleResponseModel>> GetAgencySchedulesAsync(string agencyId)
        {
            if (string.IsNullOrWhiteSpace(agencyId)) return new List<ScheduleResponseModel>();
            await InitializeDatabaseAsync();

            var list = new List<ScheduleResponseModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT PayloadJson FROM CachedAgencySchedules WHERE AgencyId = @AgencyId;";
            cmd.Parameters.AddWithValue("@AgencyId", agencyId);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                try
                {
                    var s = JsonSerializer.Deserialize<ScheduleResponseModel>(reader.GetString(0), _jsonOptions);
                    if (s != null) list.Add(s);
                }
                catch { }
            }

            return list.OrderBy(s => s.StartDate).ToList();
        }

        public async Task<List<BookingResponseModel>> SaveAgencyScheduleRosterAsync(
            string agencyId,
            int scheduleId,
            List<BookingResponseModel> onlineBookings)
        {
            var list = onlineBookings ?? new List<BookingResponseModel>();
            if (scheduleId <= 0) return list;

            await InitializeDatabaseAsync();
            var nowUtc = DateTime.UtcNow;
            var nowStr = nowUtc.ToString("o");

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();
            using var tx = connection.BeginTransaction();

            // Preserve any local offline check-in mutations that have not yet synced
            var pendingOverrides = new Dictionary<long, (bool IsCheckedIn, DateTime? CheckedInAtUtc)>();
            using (var pendingCmd = connection.CreateCommand())
            {
                pendingCmd.Transaction = tx;
                pendingCmd.CommandText = @"
                    SELECT BookingId, IsCheckedIn, CheckedInAtUtc
                    FROM AgencyOfflineRoster
                    WHERE ScheduleId = @ScheduleId AND PendingCheckInSync = 1;
                ";
                pendingCmd.Parameters.AddWithValue("@ScheduleId", scheduleId);
                using var reader = await pendingCmd.ExecuteReaderAsync();
                while (await reader.ReadAsync())
                {
                    var bid = reader.GetInt64(0);
                    var checkedIn = reader.GetInt32(1) == 1;
                    var checkedAt = reader.IsDBNull(2) ? null : ParseUtcTimestamp(reader.GetString(2));
                    pendingOverrides[bid] = (checkedIn, checkedAt);
                }
            }

            using (var deleteCmd = connection.CreateCommand())
            {
                deleteCmd.Transaction = tx;
                deleteCmd.CommandText = "DELETE FROM AgencyOfflineRoster WHERE ScheduleId = @ScheduleId AND PendingCheckInSync = 0;";
                deleteCmd.Parameters.AddWithValue("@ScheduleId", scheduleId);
                await deleteCmd.ExecuteNonQueryAsync();
            }

            if (list.Count > 0)
            {
                using var insertCmd = connection.CreateCommand();
                insertCmd.Transaction = tx;
                insertCmd.CommandText = @"
                    INSERT OR REPLACE INTO AgencyOfflineRoster
                        (BookingId, AgencyId, ScheduleId, PayloadJson, IsCheckedIn, CheckedInAtUtc, PendingCheckInSync, LastSyncedAtUtc)
                    VALUES
                        (@BookingId, @AgencyId, @ScheduleId, @PayloadJson, @IsCheckedIn, @CheckedInAtUtc, @PendingCheckInSync, @LastSyncedAtUtc);
                ";
                var pBid = insertCmd.Parameters.Add("@BookingId", SqliteType.Integer);
                var pAgency = insertCmd.Parameters.Add("@AgencyId", SqliteType.Text);
                var pSched = insertCmd.Parameters.Add("@ScheduleId", SqliteType.Integer);
                var pPayload = insertCmd.Parameters.Add("@PayloadJson", SqliteType.Text);
                var pChecked = insertCmd.Parameters.Add("@IsCheckedIn", SqliteType.Integer);
                var pCheckedAt = insertCmd.Parameters.Add("@CheckedInAtUtc", SqliteType.Text);
                var pPending = insertCmd.Parameters.Add("@PendingCheckInSync", SqliteType.Integer);
                var pSynced = insertCmd.Parameters.Add("@LastSyncedAtUtc", SqliteType.Text);

                foreach (var b in list)
                {
                    if (pendingOverrides.TryGetValue(b.BookingId, out var pending))
                    {
                        b.IsCheckedIn = pending.IsCheckedIn;
                        b.CheckedInAtUtc = pending.CheckedInAtUtc;
                        b.IsCheckInPendingSync = true;
                    }
                    else
                    {
                        b.IsCheckInPendingSync = false;
                    }

                    b.IsCachedOffline = true;
                    b.LastSyncedAtUtc = nowUtc;

                    pBid.Value = b.BookingId;
                    pAgency.Value = agencyId ?? string.Empty;
                    pSched.Value = scheduleId;
                    pPayload.Value = JsonSerializer.Serialize(b, _jsonOptions);
                    pChecked.Value = b.IsCheckedIn ? 1 : 0;
                    pCheckedAt.Value = b.CheckedInAtUtc.HasValue ? b.CheckedInAtUtc.Value.ToString("o") : DBNull.Value;
                    pPending.Value = b.IsCheckInPendingSync ? 1 : 0;
                    pSynced.Value = nowStr;
                    await insertCmd.ExecuteNonQueryAsync();
                }
            }

            await tx.CommitAsync();
            return list;
        }

        public async Task<List<BookingResponseModel>> GetAgencyScheduleRosterAsync(string agencyId, int scheduleId)
        {
            if (scheduleId <= 0) return new List<BookingResponseModel>();
            await InitializeDatabaseAsync();

            var list = new List<BookingResponseModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            if (!string.IsNullOrWhiteSpace(agencyId))
            {
                cmd.CommandText = @"
                    SELECT PayloadJson, IsCheckedIn, CheckedInAtUtc, PendingCheckInSync, LastSyncedAtUtc
                    FROM AgencyOfflineRoster
                    WHERE AgencyId = @AgencyId AND ScheduleId = @ScheduleId;
                ";
                cmd.Parameters.AddWithValue("@AgencyId", agencyId);
                cmd.Parameters.AddWithValue("@ScheduleId", scheduleId);
            }
            else
            {
                cmd.CommandText = @"
                    SELECT PayloadJson, IsCheckedIn, CheckedInAtUtc, PendingCheckInSync, LastSyncedAtUtc
                    FROM AgencyOfflineRoster
                    WHERE ScheduleId = @ScheduleId;
                ";
                cmd.Parameters.AddWithValue("@ScheduleId", scheduleId);
            }

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var booking = MapRosterReaderRow(reader);
                if (booking != null) list.Add(booking);
            }

            return list.OrderByDescending(b => b.CreatedAt).ToList();
        }

        public async Task<List<BookingResponseModel>> GetAgencyAllCachedRosterAsync(string agencyId)
        {
            if (string.IsNullOrWhiteSpace(agencyId)) return new List<BookingResponseModel>();
            await InitializeDatabaseAsync();

            var list = new List<BookingResponseModel>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT PayloadJson, IsCheckedIn, CheckedInAtUtc, PendingCheckInSync, LastSyncedAtUtc
                FROM AgencyOfflineRoster
                WHERE AgencyId = @AgencyId;
            ";
            cmd.Parameters.AddWithValue("@AgencyId", agencyId);

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var booking = MapRosterReaderRow(reader);
                if (booking != null) list.Add(booking);
            }

            return list.OrderByDescending(b => b.CreatedAt).ToList();
        }

        public async Task UpdatePassengerCheckInLocalAsync(
            long bookingId,
            bool isCheckedIn,
            DateTime? checkedInAtUtc,
            bool pendingSync)
        {
            if (bookingId <= 0) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            string? existingJson = null;
            using (var selectCmd = connection.CreateCommand())
            {
                selectCmd.CommandText = "SELECT PayloadJson FROM AgencyOfflineRoster WHERE BookingId = @BookingId LIMIT 1;";
                selectCmd.Parameters.AddWithValue("@BookingId", bookingId);
                existingJson = await selectCmd.ExecuteScalarAsync() as string;
            }

            if (string.IsNullOrWhiteSpace(existingJson))
                return;

            string updatedJson = existingJson;
            try
            {
                var model = JsonSerializer.Deserialize<BookingResponseModel>(existingJson, _jsonOptions);
                if (model != null)
                {
                    model.IsCheckedIn = isCheckedIn;
                    model.CheckedInAtUtc = checkedInAtUtc;
                    model.IsCheckInPendingSync = pendingSync;
                    updatedJson = JsonSerializer.Serialize(model, _jsonOptions);
                }
            }
            catch { }

            using var updateCmd = connection.CreateCommand();
            updateCmd.CommandText = @"
                UPDATE AgencyOfflineRoster
                SET PayloadJson = @PayloadJson,
                    IsCheckedIn = @IsCheckedIn,
                    CheckedInAtUtc = @CheckedInAtUtc,
                    PendingCheckInSync = @PendingCheckInSync
                WHERE BookingId = @BookingId;
            ";
            updateCmd.Parameters.AddWithValue("@BookingId", bookingId);
            updateCmd.Parameters.AddWithValue("@PayloadJson", updatedJson);
            updateCmd.Parameters.AddWithValue("@IsCheckedIn", isCheckedIn ? 1 : 0);
            updateCmd.Parameters.AddWithValue("@CheckedInAtUtc", checkedInAtUtc.HasValue ? checkedInAtUtc.Value.ToString("o") : DBNull.Value);
            updateCmd.Parameters.AddWithValue("@PendingCheckInSync", pendingSync ? 1 : 0);
            await updateCmd.ExecuteNonQueryAsync();
        }

        public async Task<List<(long BookingId, bool IsCheckedIn, DateTime? CheckedInAtUtc)>> GetPendingCheckInUpdatesAsync()
        {
            await InitializeDatabaseAsync();

            var list = new List<(long, bool, DateTime?)>();
            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = @"
                SELECT BookingId, IsCheckedIn, CheckedInAtUtc
                FROM AgencyOfflineRoster
                WHERE PendingCheckInSync = 1
                ORDER BY BookingId ASC;
            ";

            using var reader = await cmd.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                var bid = reader.GetInt64(0);
                var checkedIn = reader.GetInt32(1) == 1;
                var checkedAt = reader.IsDBNull(2) ? null : ParseUtcTimestamp(reader.GetString(2));
                list.Add((bid, checkedIn, checkedAt));
            }

            return list;
        }

        public async Task<int> GetPendingCheckInCountAsync()
        {
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            using var cmd = connection.CreateCommand();
            cmd.CommandText = "SELECT COUNT(*) FROM AgencyOfflineRoster WHERE PendingCheckInSync = 1;";
            var res = await cmd.ExecuteScalarAsync();
            return res != null && int.TryParse(res.ToString(), out var count) ? count : 0;
        }

        public async Task MarkPassengerCheckInSyncedAsync(long bookingId)
        {
            if (bookingId <= 0) return;
            await InitializeDatabaseAsync();

            using var connection = new SqliteConnection($"Data Source={_dbPath}");
            await connection.OpenAsync();

            string? existingJson = null;
            using (var selectCmd = connection.CreateCommand())
            {
                selectCmd.CommandText = "SELECT PayloadJson FROM AgencyOfflineRoster WHERE BookingId = @BookingId LIMIT 1;";
                selectCmd.Parameters.AddWithValue("@BookingId", bookingId);
                existingJson = await selectCmd.ExecuteScalarAsync() as string;
            }

            string? updatedJson = existingJson;
            if (!string.IsNullOrWhiteSpace(existingJson))
            {
                try
                {
                    var model = JsonSerializer.Deserialize<BookingResponseModel>(existingJson, _jsonOptions);
                    if (model != null)
                    {
                        model.IsCheckInPendingSync = false;
                        updatedJson = JsonSerializer.Serialize(model, _jsonOptions);
                    }
                }
                catch { }
            }

            using var updateCmd = connection.CreateCommand();
            updateCmd.CommandText = @"
                UPDATE AgencyOfflineRoster
                SET PendingCheckInSync = 0,
                    PayloadJson = COALESCE(@PayloadJson, PayloadJson)
                WHERE BookingId = @BookingId;
            ";
            updateCmd.Parameters.AddWithValue("@BookingId", bookingId);
            updateCmd.Parameters.AddWithValue("@PayloadJson", (object?)updatedJson ?? DBNull.Value);
            await updateCmd.ExecuteNonQueryAsync();
        }

        private BookingResponseModel? MapRosterReaderRow(SqliteDataReader reader)
        {
            try
            {
                var booking = JsonSerializer.Deserialize<BookingResponseModel>(reader.GetString(0), _jsonOptions);
                if (booking == null) return null;

                booking.IsCheckedIn = reader.GetInt32(1) == 1;
                booking.CheckedInAtUtc = reader.IsDBNull(2) ? null : ParseUtcTimestamp(reader.GetString(2));
                booking.IsCheckInPendingSync = reader.GetInt32(3) == 1;
                booking.IsCachedOffline = true;
                booking.LastSyncedAtUtc = ParseUtcTimestamp(reader.GetString(4));
                return booking;
            }
            catch
            {
                return null;
            }
        }

        private static DateTime? ParseUtcTimestamp(string? raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            if (DateTime.TryParse(raw, null, DateTimeStyles.RoundtripKind, out var parsed))
            {
                return parsed.Kind == DateTimeKind.Utc ? parsed : parsed.ToUniversalTime();
            }
            return null;
        }
    }
}
