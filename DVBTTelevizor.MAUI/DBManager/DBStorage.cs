using LoggerService;
using Microsoft.Data.Sqlite;
using MPEGTS;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace DVBTTelevizor.MAUI
{
    public class DBStorage
    {
        protected string _publicDirectory;
        protected ILoggingService _log;

        public DBStorage(IPublicDirectoryProvider publicDirectoryProvider, ILoggingService log)
        {
            _publicDirectory = publicDirectoryProvider.GetPublicDirectoryPath();
            _log = log;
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
            }
            catch (Exception ex)
            {
                _log.Error(ex);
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
                    _log.Debug($"[DBStorage] Channel not found for key {channelKey}");
                    continue;
                }

                foreach (var ev in items[channelKey])
                {
                    InsertEvent(channel.UniqueIdentifier, ev);
                }
            }
        }

        public void InsertEvent(string key, EventItem item)
        {
            try
            {
                ArgumentException.ThrowIfNullOrWhiteSpace(key);
                ArgumentNullException.ThrowIfNull(item);

                string startTimeStr = item.StartTime.ToString("o");
                string finishTimeStr = item.FinishTime.ToString("o");
                object dbText = (object?)item.Text ?? DBNull.Value;

                using var connection = OpenConnection();

                // 1. Check if a matching row already exists for this key
                using (var checkCmd = connection?.CreateCommand())
                {
                    checkCmd?.CommandText = """
                    SELECT 1
                    FROM EventItems
                    WHERE key = $key
                      AND startTime = $startTime
                      AND finishTime = $finishTime
                      AND eventName = $eventName
                      AND (text = $text OR (text IS NULL AND $text IS NULL))
                    LIMIT 1;
                    """;

                    checkCmd?.Parameters.AddWithValue("$key", key);
                    checkCmd?.Parameters.AddWithValue("$startTime", startTimeStr);
                    checkCmd?.Parameters.AddWithValue("$finishTime", finishTimeStr);
                    checkCmd?.Parameters.AddWithValue("$eventName", item.EventName);
                    checkCmd?.Parameters.AddWithValue("$text", dbText);

                    using var reader = checkCmd?.ExecuteReader();
                    if (reader.Read())
                    {
                        return; // Duplicate found; skip insert
                    }
                }

                // 2. Insert new row
                using var insertCmd = connection?.CreateCommand();
                insertCmd?.CommandText = """
                    INSERT INTO EventItems (key, startTime, finishTime, eventName, text)
                    VALUES ($key, $startTime, $finishTime, $eventName, $text);
                    """;

                insertCmd?.Parameters.AddWithValue("$key", key);
                insertCmd?.Parameters.AddWithValue("$startTime", startTimeStr);
                insertCmd?.Parameters.AddWithValue("$finishTime", finishTimeStr);
                insertCmd?.Parameters.AddWithValue("$eventName", item.EventName);
                insertCmd?.Parameters.AddWithValue("$text", dbText);

                insertCmd?.ExecuteNonQuery();
            }
            catch (Exception ex)
            {
                _log.Error(ex);
            }
        }

    }
}
