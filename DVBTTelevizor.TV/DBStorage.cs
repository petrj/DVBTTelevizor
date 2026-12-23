using LoggerService;
using Microsoft.Data.Sqlite;
using MPEGTS;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Text;
using System.Threading;

namespace DVBTTelevizor.TV
{
    public class DBStorage : IDisposable
    {
        protected string _publicDirectory;
        protected ILoggingService _log;

        private readonly ConcurrentQueue<(string Key, EventItem Item)> _insertQueue = new();
        private readonly ConcurrentQueue<Channel> _channelInsertQueue = new();
        private readonly object _flushLock = new();
        private readonly object _timerLock = new();
        private readonly Timer _flushTimer;
        private readonly TimeSpan _flushInterval;
        private int _flushScheduled;
        private bool _disposed;

        public DBStorage(IPublicDirectoryProvider publicDirectoryProvider, ILoggingService log, TimeSpan? flushInterval = null)
        {
            _publicDirectory = publicDirectoryProvider.GetPublicDirectoryPath();
            _log = log;
            _flushInterval = flushInterval ?? TimeSpan.FromSeconds(1);
            _flushTimer = new Timer(OnFlushTimer, null, Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
        }

        private string GetDBFullPath()
        {
            var folder = Path.Combine(_publicDirectory, "DB");
            if (!Directory.Exists(folder))
            {
                Directory.CreateDirectory(folder);
            }
            return Path.Combine(folder, $"app.sqllite");
        }

        public void Initialize()
        {
            try
            {
                using var connection = OpenConnection();
                using var cmd = connection?.CreateCommand();

                cmd?.CommandText = """
                CREATE TABLE IF NOT EXISTS EventItems (
                    key TEXT NOT NULL,
                    startTime TEXT NOT NULL,
                    finishTime TEXT NOT NULL,
                    eventName TEXT NOT NULL,
                    text TEXT,
                    PRIMARY KEY (key, startTime)
                );
                """;

                cmd?.ExecuteNonQuery();

                cmd?.CommandText = """
                CREATE TABLE IF NOT EXISTS PIDs (
                    key TEXT NOT NULL,
                    PID INT NOT NULL,
                    PRIMARY KEY (key, PID)
                );
                """;

                cmd?.ExecuteNonQuery();

                cmd?.CommandText = """
                CREATE TABLE IF NOT EXISTS Channels (
                    uniqueIdentifier TEXT NOT NULL PRIMARY KEY,
                    channelType INTEGER NOT NULL,
                    frequency INTEGER NOT NULL,
                    programMapPID INTEGER NOT NULL,
                    number TEXT NOT NULL,
                    channelId TEXT,
                    url TEXT,
                    iconUrl TEXT,
                    programNumber INTEGER NOT NULL,
                    serviceType INTEGER NOT NULL,
                    bandwidth INTEGER NOT NULL,
                    name TEXT,
                    providerName TEXT,
                    nonFree INTEGER NOT NULL,
                    position TEXT,
                    positionDescription TEXT,
                    selectedSubtitle TEXT,
                    selectedAudioTrack TEXT,
                    favourite INTEGER NOT NULL DEFAULT 0
                );
                """;

                cmd?.ExecuteNonQuery();
                EnsureChannelColumns(connection);
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

        private static void EnsureChannelColumns(SqliteConnection? connection)
        {
            if (connection == null)
            {
                return;
            }

            var columns = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var cmd = connection.CreateCommand())
            {
                cmd.CommandText = "PRAGMA table_info(Channels);";
                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    columns.Add(reader.GetString(1));
                }
            }

            if (!columns.Contains("selectedSubtitle"))
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "ALTER TABLE Channels ADD COLUMN selectedSubtitle TEXT;";
                cmd.ExecuteNonQuery();
            }

            if (!columns.Contains("selectedAudioTrack"))
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "ALTER TABLE Channels ADD COLUMN selectedAudioTrack TEXT;";
                cmd.ExecuteNonQuery();
            }

            if (!columns.Contains("favourite"))
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = "ALTER TABLE Channels ADD COLUMN favourite INTEGER NOT NULL DEFAULT 0;";
                cmd.ExecuteNonQuery();
            }
        }

        private SqliteConnection? OpenConnection()
        {
            try
            {
                _log.Debug($"[DBStorage] openning connection");

                var connectionString = $"Data Source={GetDBFullPath()}";
                var connection = new SqliteConnection(connectionString);
                connection.Open();

                using var pragmaCmd = connection.CreateCommand();
                pragmaCmd.CommandText = "PRAGMA foreign_keys = ON;";
                pragmaCmd.ExecuteNonQuery();

                return connection;

            } catch (Exception ex)
            {
                _log.Error(ex);
                return null;
            }
        }

        public async Task AddOnlineEvents(Dictionary<string, List<EventItem>> items, ObservableCollection<Channel>? Channels)
        {
            _log.Debug($"[DBStorage] Adding online events");

            foreach (var channelKey in items.Keys)
            {
                // find online channel by key
                var channel = Channels?.FirstOrDefault(c => (c.ChannelType == ChannelTypeEnum.SledovaniTV) && (c.ChannelId == channelKey));

                if (channel == null)
                {
                    //_log.Debug($"[DBStorage] Channel not found for key {channelKey}");
                    continue;
                }

                foreach (var ev in items[channelKey])
                {
                    InsertEvent(channel.UniqueIdentifier, ev);
                }
            }
        }

        /// <summary>
        /// Enqueues an event item to be inserted in bulk after the configured flush interval.
        /// </summary>
        public void InsertEvent(string key, EventItem item)
        {
            try
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key);
                ArgumentNullException.ThrowIfNull(item);

                if (_disposed)
                {
                    return;
                }

                _insertQueue.Enqueue((key, item));
                ScheduleFlush();
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

        /// <summary>
        /// Immediately flushes all queued events and channels to the database.
        /// </summary>
        public void Flush()
        {
            if (_insertQueue.IsEmpty && _channelInsertQueue.IsEmpty)
            {
                return;
            }

            lock (_flushLock)
            {
                try
                {
                    var eventBatch = new List<(string Key, EventItem Item)>();
                    while (_insertQueue.TryDequeue(out var entry))
                    {
                        eventBatch.Add(entry);
                    }

                    var channelBatch = new List<Channel>();
                    while (_channelInsertQueue.TryDequeue(out var channel))
                    {
                        channelBatch.Add(channel);
                    }

                    if (eventBatch.Count > 0)
                    {
                        try
                        {
                            InsertBatch(eventBatch);
                        }
                        catch (Exception ex)
                        {
                            _log.Error(ex);
                        }
                    }

                    if (channelBatch.Count > 0)
                    {
                        try
                        {
                            InsertChannelsBatch(channelBatch);
                        }
                        catch (Exception ex)
                        {
                            _log.Error(ex);
                        }
                    }
                }
                catch (Exception ex)
                {
                    _log.Error(ex);
                }
            }
        }

        public void AddChannel(Channel channel)
        {
            AddChannels(new[] { channel });
        }

        public void AddChannels(IEnumerable<Channel> channels)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(channels);

                if (_disposed)
                {
                    return;
                }

                var batch = new List<Channel>();
                foreach (var channel in channels)
                {
                    ArgumentNullException.ThrowIfNull(channel);
                    batch.Add(channel.Clone());
                }

                if (batch.Count == 0)
                {
                    return;
                }

                foreach (var channel in batch)
                {
                    _channelInsertQueue.Enqueue(channel);
                }

                ScheduleFlush();
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

        public void UpdateChannels(ObservableCollection<Channel> channels)
        {
            try
            {
                ArgumentNullException.ThrowIfNull(channels);

                var batch = new List<Channel>(channels.Count);
                foreach (var channel in channels)
                {
                    ArgumentNullException.ThrowIfNull(channel);
                    batch.Add(channel.Clone());
                }

                lock (_flushLock)
                {
                    Flush();

                    using var connection = OpenConnection();
                    if (connection == null)
                    {
                        return;
                    }

                    using var transaction = connection.BeginTransaction();

                    using (var tempTableCmd = connection.CreateCommand())
                    {
                        tempTableCmd.Transaction = transaction;
                        tempTableCmd.CommandText = """
                            CREATE TEMP TABLE IF NOT EXISTS ChannelsToKeep (
                                uniqueIdentifier TEXT NOT NULL PRIMARY KEY
                            );
                            DELETE FROM ChannelsToKeep;
                            """;
                        tempTableCmd.ExecuteNonQuery();
                    }

                    using var identifiersCmd = connection.CreateCommand();
                    identifiersCmd.Transaction = transaction;
                    identifiersCmd.CommandText = """
                        INSERT OR IGNORE INTO ChannelsToKeep (uniqueIdentifier)
                        VALUES ($uniqueIdentifier);
                        """;
                    var identifierParam = identifiersCmd.Parameters.Add("$uniqueIdentifier", SqliteType.Text);
                    identifiersCmd.Prepare();

                    using var upsertCmd = connection.CreateCommand();
                    upsertCmd.Transaction = transaction;
                    upsertCmd.CommandText = """
                        INSERT INTO Channels (
                            uniqueIdentifier,
                            channelType, frequency, programMapPID, number, channelId, url, iconUrl,
                            programNumber, serviceType, bandwidth, name, providerName, nonFree,
                            position, positionDescription, selectedSubtitle, selectedAudioTrack, favourite)
                        VALUES (
                            $uniqueIdentifier, $channelType, $frequency, $programMapPID, $number, $channelId, $url, $iconUrl,
                            $programNumber, $serviceType, $bandwidth, $name, $providerName, $nonFree,
                            $position, $positionDescription, $selectedSubtitle, $selectedAudioTrack, $favourite)
                        ON CONFLICT(uniqueIdentifier) DO UPDATE SET
                            channelType = excluded.channelType,
                            frequency = excluded.frequency,
                            programMapPID = excluded.programMapPID,
                            number = excluded.number,
                            channelId = excluded.channelId,
                            url = excluded.url,
                            iconUrl = excluded.iconUrl,
                            programNumber = excluded.programNumber,
                            serviceType = excluded.serviceType,
                            bandwidth = excluded.bandwidth,
                            name = excluded.name,
                            providerName = excluded.providerName,
                            nonFree = excluded.nonFree,
                            position = excluded.position,
                            positionDescription = excluded.positionDescription,
                            selectedSubtitle = excluded.selectedSubtitle,
                            selectedAudioTrack = excluded.selectedAudioTrack,
                            favourite = excluded.favourite;
                        """;
                    var uniqueIdentifierParam = upsertCmd.Parameters.Add("$uniqueIdentifier", SqliteType.Text);
                    var channelTypeParam = upsertCmd.Parameters.Add("$channelType", SqliteType.Integer);
                    var frequencyParam = upsertCmd.Parameters.Add("$frequency", SqliteType.Integer);
                    var programMapPIDParam = upsertCmd.Parameters.Add("$programMapPID", SqliteType.Integer);
                    var numberParam = upsertCmd.Parameters.Add("$number", SqliteType.Text);
                    var channelIdParam = upsertCmd.Parameters.Add("$channelId", SqliteType.Text);
                    var urlParam = upsertCmd.Parameters.Add("$url", SqliteType.Text);
                    var iconUrlParam = upsertCmd.Parameters.Add("$iconUrl", SqliteType.Text);
                    var programNumberParam = upsertCmd.Parameters.Add("$programNumber", SqliteType.Integer);
                    var serviceTypeParam = upsertCmd.Parameters.Add("$serviceType", SqliteType.Integer);
                    var bandwidthParam = upsertCmd.Parameters.Add("$bandwidth", SqliteType.Integer);
                    var nameParam = upsertCmd.Parameters.Add("$name", SqliteType.Text);
                    var providerNameParam = upsertCmd.Parameters.Add("$providerName", SqliteType.Text);
                    var nonFreeParam = upsertCmd.Parameters.Add("$nonFree", SqliteType.Integer);
                    var positionParam = upsertCmd.Parameters.Add("$position", SqliteType.Text);
                    var positionDescriptionParam = upsertCmd.Parameters.Add("$positionDescription", SqliteType.Text);
                    var selectedSubtitleParam = upsertCmd.Parameters.Add("$selectedSubtitle", SqliteType.Text);
                    var selectedAudioTrackParam = upsertCmd.Parameters.Add("$selectedAudioTrack", SqliteType.Text);
                    var favouriteParam = upsertCmd.Parameters.Add("$favourite", SqliteType.Integer);
                    upsertCmd.Prepare();

                    foreach (var channel in batch)
                    {
                        var uniqueIdentifier = channel.UniqueIdentifier;
                        identifierParam.Value = uniqueIdentifier;
                        identifiersCmd.ExecuteNonQuery();

                        uniqueIdentifierParam.Value = uniqueIdentifier;
                        channelTypeParam.Value = (int)channel.ChannelType;
                        frequencyParam.Value = channel.Frequency;
                        programMapPIDParam.Value = channel.ProgramMapPID;
                        numberParam.Value = channel.Number;
                        channelIdParam.Value = (object?)channel.ChannelId ?? DBNull.Value;
                        urlParam.Value = (object?)channel.Url ?? DBNull.Value;
                        iconUrlParam.Value = (object?)channel.IconUrl ?? DBNull.Value;
                        programNumberParam.Value = channel.ProgramNumber;
                        serviceTypeParam.Value = (int)channel.Type;
                        bandwidthParam.Value = channel.Bandwdith;
                        nameParam.Value = (object?)channel.Name ?? DBNull.Value;
                        providerNameParam.Value = (object?)channel.ProviderName ?? DBNull.Value;
                        nonFreeParam.Value = channel.NonFree ? 1 : 0;
                        positionParam.Value = (object?)channel.Position ?? DBNull.Value;
                        positionDescriptionParam.Value = (object?)channel.PositionDescription ?? DBNull.Value;
                        selectedSubtitleParam.Value = (object?)channel.SelectedSubtitle ?? DBNull.Value;
                        selectedAudioTrackParam.Value = (object?)channel.SelectedAudioTrack ?? DBNull.Value;
                        favouriteParam.Value = channel.Favourite ? 1 : 0;
                        upsertCmd.ExecuteNonQuery();
                    }

                    using (var deleteCmd = connection.CreateCommand())
                    {
                        deleteCmd.Transaction = transaction;
                        deleteCmd.CommandText = """
                            DELETE FROM Channels
                            WHERE NOT EXISTS (
                                SELECT 1
                                FROM ChannelsToKeep
                                WHERE ChannelsToKeep.uniqueIdentifier = Channels.uniqueIdentifier
                            );
                            """;
                        deleteCmd.ExecuteNonQuery();
                    }

                    transaction.Commit();
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

        public ObservableCollection<Channel> GetChannels()
        {
            var result = new ObservableCollection<Channel>();

            try
            {
                Flush();

                using var connection = OpenConnection();
                if (connection == null)
                {
                    return result;
                }

                using var cmd = connection.CreateCommand();
                cmd.CommandText = """
                    SELECT channelType, frequency, programMapPID, number, channelId, url, iconUrl,
                           programNumber, serviceType, bandwidth, name, providerName, nonFree,
                           position, positionDescription, selectedSubtitle, selectedAudioTrack, favourite
                    FROM Channels
                    ORDER BY
                        CASE
                            WHEN number <> '' AND number NOT GLOB '*[^0-9]*' THEN 0
                            ELSE 1
                        END,
                        CASE
                            WHEN number <> '' AND number NOT GLOB '*[^0-9]*'
                            THEN CAST(number AS INTEGER)
                        END,
                        number, frequency, programMapPID;
                    """;

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    result.Add(new Channel
                    {
                        ChannelType = (ChannelTypeEnum)reader.GetInt32(0),
                        Frequency = reader.GetInt64(1),
                        ProgramMapPID = reader.GetInt64(2),
                        Number = reader.GetString(3),
                        ChannelId = reader.IsDBNull(4) ? null : reader.GetString(4),
                        Url = reader.IsDBNull(5) ? null : reader.GetString(5),
                        IconUrl = reader.IsDBNull(6) ? null : reader.GetString(6),
                        ProgramNumber = reader.GetInt64(7),
                        Type = (ServiceTypeEnum)reader.GetInt32(8),
                        Bandwdith = reader.GetInt64(9),
                        Name = reader.IsDBNull(10) ? null : reader.GetString(10),
                        ProviderName = reader.IsDBNull(11) ? null : reader.GetString(11),
                        NonFree = reader.GetInt32(12) != 0,
                        Position = reader.IsDBNull(13) ? null : reader.GetString(13),
                        PositionDescription = reader.IsDBNull(14) ? null : reader.GetString(14),
                        SelectedSubtitle = reader.IsDBNull(15) ? null : reader.GetString(15),
                        SelectedAudioTrack = reader.IsDBNull(16) ? null : reader.GetString(16),
                        Favourite = reader.GetInt32(17) != 0
                    });
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }

            return result;
        }

        public void AddChannelPIDs(string key, List<long> PIDs)
        {
            try
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key);
                ArgumentNullException.ThrowIfNull(PIDs);

                using var connection = OpenConnection();
                if (connection == null)
                {
                    return;
                }

                using var transaction = connection.BeginTransaction();

                using (var deleteCmd = connection.CreateCommand())
                {
                    deleteCmd.Transaction = transaction;
                    deleteCmd.CommandText = "DELETE FROM PIDs WHERE key = $key;";
                    deleteCmd.Parameters.AddWithValue("$key", key);
                    deleteCmd.ExecuteNonQuery();
                }

                using (var insertCmd = connection.CreateCommand())
                {
                    insertCmd.Transaction = transaction;
                    insertCmd.CommandText = "INSERT OR IGNORE INTO PIDs (key, PID) VALUES ($key, $pid);";

                    var keyParam = insertCmd.Parameters.Add("$key", SqliteType.Text);
                    var pidParam = insertCmd.Parameters.Add("$pid", SqliteType.Integer);
                    insertCmd.Prepare();

                    foreach (var pid in PIDs)
                    {
                        keyParam.Value = key;
                        pidParam.Value = pid;
                        insertCmd.ExecuteNonQuery();
                    }
                }

                transaction.Commit();
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

        public List<long> GetChannelPIDs(string key)
        {
            var result = new List<long>();

            try
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key);

                using var connection = OpenConnection();
                if (connection == null)
                {
                    return result;
                }

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "SELECT PID FROM PIDs WHERE key = $key ORDER BY PID;";
                cmd.Parameters.AddWithValue("$key", key);

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    result.Add(reader.GetInt64(0));
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }

            return result;
        }

        public void ClearAllChannelPIDs()
        {
            try
            {
                using var connection = OpenConnection();
                if (connection == null)
                {
                    return;
                }

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "DELETE FROM PIDs;";
                cmd.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

        public void ClearAllChannelEITs()
        {
            try
            {
                using var connection = OpenConnection();
                if (connection == null)
                {
                    return;
                }

                using var cmd = connection.CreateCommand();
                cmd.CommandText = "DELETE FROM EventItems;";
                cmd.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

        /// <summary>
        /// Returns up to <paramref name="count"/> events for <paramref name="key"/> active at or after <paramref name="from"/>, sorted by start time.
        /// </summary>
        public List<EventItem> GetEvents(string key, DateTime from, int count)
        {
            var result = new List<EventItem>();

            try
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key);

                if (count <= 0)
                {
                    return result;
                }

                Flush();

                using var connection = OpenConnection();
                if (connection == null)
                {
                    return result;
                }

                var minSqlTime = from > DateTime.MinValue.AddDays(1)
                    ? from.AddDays(-1)
                    : DateTime.MinValue;

                using var cmd = connection.CreateCommand();
                cmd.CommandText = """
                    SELECT startTime, finishTime, eventName, text
                    FROM EventItems
                    WHERE key = $key
                      AND finishTime >= $fromMin
                    ORDER BY startTime ASC;
                    """;

                cmd.Parameters.AddWithValue("$key", key);
                cmd.Parameters.AddWithValue("$fromMin", minSqlTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    if (!TryReadEventItem(reader, 0, out var item) || item == null || item.FinishTime < from)
                    {
                        continue;
                    }

                    result.Add(item);
                }

                result.Sort((a, b) =>
                {
                    var cmp = a.StartTime.CompareTo(b.StartTime);
                    return cmp != 0 ? cmp : a.FinishTime.CompareTo(b.FinishTime);
                });

                if (result.Count > count)
                {
                    result.RemoveRange(count, result.Count - count);
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }

            return result;
        }

        /// <summary>
        /// Returns the current and next event (up to 2 events per channel key) active at or after <paramref name="from"/> (defaults to <see cref="DateTime.Now"/>) in a single query, optionally filtered to a single <paramref name="key"/>.
        /// </summary>
        public Dictionary<string, EPGCurrentEvent> GetCurrentAndNextEvents(DateTime? from = null, string? key = null)
        {
            var result = new Dictionary<string, EPGCurrentEvent>();

            try
            {
                if (key != null)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(key);
                }

                Flush();

                using var connection = OpenConnection();
                if (connection == null)
                {
                    return result;
                }

                var referenceTime = from ?? DateTime.Now;
                var keyFilter = key != null ? "key = $key AND " : string.Empty;

                using var cmd = connection.CreateCommand();
                cmd.CommandText = $"""
                    SELECT key, startTime, finishTime, eventName, text
                    FROM (
                        SELECT key, startTime, finishTime, eventName, text,
                               ROW_NUMBER() OVER (
                                   PARTITION BY key
                                   ORDER BY startTime ASC, finishTime ASC
                               ) AS rn
                        FROM EventItems
                        WHERE {keyFilter}finishTime >= $from
                    )
                    WHERE rn <= 2
                    ORDER BY key ASC, startTime ASC, finishTime ASC;
                    """;

                if (key != null)
                {
                    cmd.Parameters.AddWithValue("$key", key);
                }

                cmd.Parameters.AddWithValue("$from", referenceTime.ToString("yyyy-MM-ddTHH:mm:ss.fffffff", CultureInfo.InvariantCulture));

                using var reader = cmd.ExecuteReader();
                while (reader.Read())
                {
                    var rowKey = reader.GetString(0);
                    if (!TryReadEventItem(reader, 1, out var item) || item == null || item.FinishTime < referenceTime)
                    {
                        continue;
                    }

                    if (!result.TryGetValue(rowKey, out var channelEvents))
                    {
                        channelEvents = new EPGCurrentEvent();
                        result[rowKey] = channelEvents;
                    }

                    if (channelEvents.CurrentEventItem == null && item.StartTime <= referenceTime)
                    {
                        channelEvents.CurrentEventItem = item;
                    }
                    else if ((channelEvents.NextEventItem == null) && (channelEvents.CurrentEventItem != null))
                    {
                        // does item start right after CurrentEventItem?
                        if ((item.StartTime - channelEvents.CurrentEventItem.FinishTime).TotalSeconds <= 60)
                        {
                            channelEvents.NextEventItem = item;
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }

            return result;
        }

        private static bool TryReadEventItem(SqliteDataReader reader, int startTimeOrdinal, out EventItem? item)
        {
            item = null;

            var startTimeRaw = reader.GetString(startTimeOrdinal);
            var finishTimeRaw = reader.GetString(startTimeOrdinal + 1);

            if (!DateTime.TryParse(startTimeRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var startTime) ||
                !DateTime.TryParse(finishTimeRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var finishTime))
            {
                return false;
            }

            item = new EventItem
            {
                StartTime = startTime,
                FinishTime = finishTime,
                EventName = reader.GetString(startTimeOrdinal + 2),
                Text = reader.IsDBNull(startTimeOrdinal + 3) ? null : reader.GetString(startTimeOrdinal + 3)
            };

            return true;
        }

        /// <summary>
        /// Removes outdated events whose finish time is earlier than <paramref name="olderThan"/> (defaults to <see cref="DateTime.Now"/>).
        /// </summary>
        public int RemoveOutdatedEvents(DateTime? olderThan = null, string? key = null)
        {
            var deletedCount = 0;

            try
            {
                if (key != null)
                {
                    ArgumentException.ThrowIfNullOrWhiteSpace(key);
                }

                Flush();

                lock (_flushLock)
                {
                    using var connection = OpenConnection();
                    if (connection == null)
                    {
                        return 0;
                    }

                    var cutoff = olderThan ?? DateTime.Now;
                    var maxSqlTime = cutoff < DateTime.MaxValue.AddDays(-1)
                        ? cutoff.AddDays(1)
                        : DateTime.MaxValue;

                    using var transaction = connection.BeginTransaction();

                    var keysToDelete = new List<(string Key, string StartTime)>();

                    using (var selectCmd = connection.CreateCommand())
                    {
                        selectCmd.Transaction = transaction;
                        selectCmd.CommandText = key == null
                            ? """
                              SELECT key, startTime, finishTime
                              FROM EventItems
                              WHERE finishTime <= $cutoffMax;
                              """
                            : """
                              SELECT key, startTime, finishTime
                              FROM EventItems
                              WHERE key = $key
                                AND finishTime <= $cutoffMax;
                              """;

                        if (key != null)
                        {
                            selectCmd.Parameters.AddWithValue("$key", key);
                        }

                        selectCmd.Parameters.AddWithValue("$cutoffMax", maxSqlTime.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));

                        using var reader = selectCmd.ExecuteReader();
                        while (reader.Read())
                        {
                            var rowKey = reader.GetString(0);
                            var startTimeRaw = reader.GetString(1);
                            var finishTimeRaw = reader.GetString(2);

                            if (DateTime.TryParse(finishTimeRaw, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var finishTime) &&
                                finishTime < cutoff)
                            {
                                keysToDelete.Add((rowKey, startTimeRaw));
                            }
                        }
                    }

                    if (keysToDelete.Count > 0)
                    {
                        using var deleteCmd = connection.CreateCommand();
                        deleteCmd.Transaction = transaction;
                        deleteCmd.CommandText = """
                            DELETE FROM EventItems
                            WHERE key = $key
                              AND startTime = $startTime;
                            """;

                        var keyParam = deleteCmd.Parameters.Add("$key", SqliteType.Text);
                        var startParam = deleteCmd.Parameters.Add("$startTime", SqliteType.Text);
                        deleteCmd.Prepare();

                        foreach (var (rowKey, startTimeRaw) in keysToDelete)
                        {
                            keyParam.Value = rowKey;
                            startParam.Value = startTimeRaw;
                            deletedCount += deleteCmd.ExecuteNonQuery();
                        }
                    }

                    transaction.Commit();
                    _log.Debug($"[DBStorage] Removed {deletedCount} outdated events");
                }
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }

            return deletedCount;
        }

        private void ScheduleFlush()
        {
            if (Interlocked.CompareExchange(ref _flushScheduled, 1, 0) == 0)
            {
                lock (_timerLock)
                {
                    if (!_disposed)
                    {
                        _flushTimer.Change(_flushInterval, Timeout.InfiniteTimeSpan);
                    }
                }
            }
        }

        private void OnFlushTimer(object? state)
        {
            Interlocked.Exchange(ref _flushScheduled, 0);
            Flush();
        }

        private void InsertBatch(List<(string Key, EventItem Item)> batch)
        {
            using var connection = OpenConnection();
            if (connection == null)
            {
                return;
            }

            _log.Debug($"[DBStorage] Bulk inserting {batch.Count} events");

            using var transaction = connection.BeginTransaction();

            using var checkCmd = connection.CreateCommand();
            checkCmd.Transaction = transaction;
            checkCmd.CommandText = """
                SELECT 1
                FROM EventItems
                WHERE key = $key
                  AND startTime = $startTime
                  AND finishTime = $finishTime
                  AND eventName = $eventName
                  AND (text = $text OR (text IS NULL AND $text IS NULL))
                LIMIT 1;
                """;

            var checkKeyParam = checkCmd.Parameters.Add("$key", SqliteType.Text);
            var checkStartParam = checkCmd.Parameters.Add("$startTime", SqliteType.Text);
            var checkFinishParam = checkCmd.Parameters.Add("$finishTime", SqliteType.Text);
            var checkNameParam = checkCmd.Parameters.Add("$eventName", SqliteType.Text);
            var checkTextParam = checkCmd.Parameters.Add("$text", SqliteType.Text);
            checkCmd.Prepare();

            using var insertCmd = connection.CreateCommand();
            insertCmd.Transaction = transaction;
            insertCmd.CommandText = """
                INSERT INTO EventItems (key, startTime, finishTime, eventName, text)
                VALUES ($key, $startTime, $finishTime, $eventName, $text);
                """;

            var insertKeyParam = insertCmd.Parameters.Add("$key", SqliteType.Text);
            var insertStartParam = insertCmd.Parameters.Add("$startTime", SqliteType.Text);
            var insertFinishParam = insertCmd.Parameters.Add("$finishTime", SqliteType.Text);
            var insertNameParam = insertCmd.Parameters.Add("$eventName", SqliteType.Text);
            var insertTextParam = insertCmd.Parameters.Add("$text", SqliteType.Text);
            insertCmd.Prepare();

            foreach (var (key, item) in batch)
            {
                try
                {
                    string startTimeStr = item.StartTime.ToString("o");
                    string finishTimeStr = item.FinishTime.ToString("o");
                    object dbText = (object?)item.Text ?? DBNull.Value;

                    // 1. Check if a matching row already exists for this key
                    checkKeyParam.Value = key;
                    checkStartParam.Value = startTimeStr;
                    checkFinishParam.Value = finishTimeStr;
                    checkNameParam.Value = item.EventName;
                    checkTextParam.Value = dbText;

                    bool duplicateFound;
                    using (var reader = checkCmd.ExecuteReader())
                    {
                        duplicateFound = reader.Read();
                    }

                    if (duplicateFound)
                    {
                        continue; // Duplicate found; skip insert
                    }

                    // 2. Insert new row
                    insertKeyParam.Value = key;
                    insertStartParam.Value = startTimeStr;
                    insertFinishParam.Value = finishTimeStr;
                    insertNameParam.Value = item.EventName;
                    insertTextParam.Value = dbText;

                    insertCmd.ExecuteNonQuery();
                }
                catch (Exception ex)
                {
                    _log.Error(ex);
                }
            }

            transaction.Commit();
        }

        private void InsertChannelsBatch(List<Channel> batch)
        {
            using var connection = OpenConnection();
            if (connection == null)
            {
                return;
            }

            _log.Debug($"[DBStorage] Bulk inserting {batch.Count} channels");

            using var transaction = connection.BeginTransaction();
            using var cmd = connection.CreateCommand();
            cmd.Transaction = transaction;
            cmd.CommandText = """
                INSERT OR IGNORE INTO Channels (
                    uniqueIdentifier,
                    channelType, frequency, programMapPID, number, channelId, url, iconUrl,
                    programNumber, serviceType, bandwidth, name, providerName, nonFree,
                    position, positionDescription, selectedSubtitle, selectedAudioTrack, favourite)
                VALUES (
                    $uniqueIdentifier, $channelType, $frequency, $programMapPID, $number, $channelId, $url, $iconUrl,
                    $programNumber, $serviceType, $bandwidth, $name, $providerName, $nonFree,
                    $position, $positionDescription, $selectedSubtitle, $selectedAudioTrack, $favourite);
                """;

            var uniqueIdentifierParam = cmd.Parameters.Add("$uniqueIdentifier", SqliteType.Text);
            var channelTypeParam = cmd.Parameters.Add("$channelType", SqliteType.Integer);
            var frequencyParam = cmd.Parameters.Add("$frequency", SqliteType.Integer);
            var programMapPIDParam = cmd.Parameters.Add("$programMapPID", SqliteType.Integer);
            var numberParam = cmd.Parameters.Add("$number", SqliteType.Text);
            var channelIdParam = cmd.Parameters.Add("$channelId", SqliteType.Text);
            var urlParam = cmd.Parameters.Add("$url", SqliteType.Text);
            var iconUrlParam = cmd.Parameters.Add("$iconUrl", SqliteType.Text);
            var programNumberParam = cmd.Parameters.Add("$programNumber", SqliteType.Integer);
            var serviceTypeParam = cmd.Parameters.Add("$serviceType", SqliteType.Integer);
            var bandwidthParam = cmd.Parameters.Add("$bandwidth", SqliteType.Integer);
            var nameParam = cmd.Parameters.Add("$name", SqliteType.Text);
            var providerNameParam = cmd.Parameters.Add("$providerName", SqliteType.Text);
            var nonFreeParam = cmd.Parameters.Add("$nonFree", SqliteType.Integer);
            var positionParam = cmd.Parameters.Add("$position", SqliteType.Text);
            var positionDescriptionParam = cmd.Parameters.Add("$positionDescription", SqliteType.Text);
            var selectedSubtitleParam = cmd.Parameters.Add("$selectedSubtitle", SqliteType.Text);
            var selectedAudioTrackParam = cmd.Parameters.Add("$selectedAudioTrack", SqliteType.Text);
            var favouriteParam = cmd.Parameters.Add("$favourite", SqliteType.Integer);
            cmd.Prepare();

            foreach (var channel in batch)
            {
                uniqueIdentifierParam.Value = channel.UniqueIdentifier;
                channelTypeParam.Value = (int)channel.ChannelType;
                frequencyParam.Value = channel.Frequency;
                programMapPIDParam.Value = channel.ProgramMapPID;
                numberParam.Value = channel.Number;
                channelIdParam.Value = (object?)channel.ChannelId ?? DBNull.Value;
                urlParam.Value = (object?)channel.Url ?? DBNull.Value;
                iconUrlParam.Value = (object?)channel.IconUrl ?? DBNull.Value;
                programNumberParam.Value = channel.ProgramNumber;
                serviceTypeParam.Value = (int)channel.Type;
                bandwidthParam.Value = channel.Bandwdith;
                nameParam.Value = (object?)channel.Name ?? DBNull.Value;
                providerNameParam.Value = (object?)channel.ProviderName ?? DBNull.Value;
                nonFreeParam.Value = channel.NonFree ? 1 : 0;
                positionParam.Value = (object?)channel.Position ?? DBNull.Value;
                positionDescriptionParam.Value = (object?)channel.PositionDescription ?? DBNull.Value;
                selectedSubtitleParam.Value = (object?)channel.SelectedSubtitle ?? DBNull.Value;
                selectedAudioTrackParam.Value = (object?)channel.SelectedAudioTrack ?? DBNull.Value;
                favouriteParam.Value = channel.Favourite ? 1 : 0;

                cmd.ExecuteNonQuery();
            }

            transaction.Commit();
        }

        public void Dispose()
        {
            lock (_timerLock)
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                _flushTimer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                _flushTimer.Dispose();
            }

            Flush();
        }
    }
}
