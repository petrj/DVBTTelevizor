using DVBTTelevizor.MAUI;
using DVBTTelevizor.TV;
using LoggerService;
using Microsoft.Data.Sqlite;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading.Tasks;

namespace DVBTTelevizor
{
    public class SQLiteTVConfiguration : ITVConfiguration
    {
        private readonly ILoggingService _loggingService;
        private readonly string _configDBPath = string.Empty;
        private string _configDirectory = string.Empty;

        public SQLiteTVConfiguration(ILoggingProvider loggingProvider, IPublicDirectoryProvider publicDirectoryProvider)
        {
            _loggingService = loggingProvider.GetLoggingService();
            _configDirectory = publicDirectoryProvider.GetPublicDirectoryPath();
            _configDBPath = Path.Join(_configDirectory, "DVBTTelevizor.MAUI.config.sqlite");

            InitDB();
        }

        private string ConnectionString
        {
            get
            {
                return $"Data Source={_configDBPath};";
            }
        }

        private void InitDB()
        {
            try
            {
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();

                    string createTableQuery = "CREATE TABLE IF NOT EXISTS Configuration (Key TEXT PRIMARY KEY, Value TEXT);";
                    using (var command = new SqliteCommand(createTableQuery, connection))
                    {
                        command.ExecuteNonQuery();
                    }
                }
            } catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        protected string GetPersistingSettingStringValue(string key, string defaultValue = "")
        {
            try
            {
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();

                    string selectQuery = "SELECT Value FROM Configuration WHERE Key = @key;";
                    using (var command = new SqliteCommand(selectQuery, connection))
                    {
                        command.Parameters.AddWithValue("@key", key);
                        object result = command.ExecuteScalar();
                        return result?.ToString() ?? "";
                    }

                    connection.Close();
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }

            return defaultValue;
        }

        protected T GetPersistingSettingValue<T>(string key, T defaultValue = default(T))
        {
            T result = defaultValue;

            try
            {
                var stringVal = GetPersistingSettingStringValue(key);
                if (String.IsNullOrEmpty(stringVal))
                {
                    return defaultValue;
                }

                object val;

                if (typeof(T) == typeof(string))
                {
                    val = stringVal;
                }
                else if (typeof(T) == typeof(bool))
                {
                    val = Convert.ToBoolean(stringVal);
                }
                else if (typeof(T) == typeof(int))
                {
                    val = Convert.ToInt32(stringVal);
                }
                else if (typeof(T) == typeof(long))
                {
                    val = Convert.ToInt64(stringVal);
                }
                else
                {
                    return defaultValue;
                }

                result = (T)Convert.ChangeType(val, typeof(T));

            }
            catch (Exception ex)
            {
                result = defaultValue;

                _loggingService.Error(ex);
            }

            return result;
        }

        protected void SavePersistingStringValue(string key, string value)
        {
            try
            {
                using (var connection = new SqliteConnection(ConnectionString))
                {
                    connection.Open();

                    string insertQuery = "INSERT INTO Configuration (Key, Value) VALUES (@key, @value) " +
                               "ON CONFLICT(Key) DO UPDATE SET Value = excluded.Value;";
                    using (var command = new SqliteCommand(insertQuery, connection))
                    {
                        command.Parameters.AddWithValue("@key", key);
                        command.Parameters.AddWithValue("@value", value);
                        command.ExecuteNonQuery();
                    }

                    connection.Close();
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        protected void SavePersistingSettingValue<T>(string key, T value)
        {
            try
            {
                if (typeof(T) == typeof(string))
                {
                    SavePersistingStringValue(key, value as string);
                }
                if (typeof(T) == typeof(bool))
                {
                    SavePersistingStringValue(key, value?.ToString() ?? string.Empty);
                }
                if (typeof(T) == typeof(int))
                {
                    SavePersistingStringValue(key, value?.ToString() ?? string.Empty);
                }
                if (typeof(T) == typeof(long))
                {
                    SavePersistingStringValue(key, value?.ToString() ?? string.Empty);
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        public string AutoPlayedChannelUniqueID
        {
            get
            {
                return GetPersistingSettingValue<string>("ChannelAutoPlayedAfterStart");
            }
            set
            {
                SavePersistingSettingValue<string>("ChannelAutoPlayedAfterStart", value);
            }
        }

        public AppDriverTypeEnum AppDriverType
        {
            get
            {
                var index = GetPersistingSettingValue<int>("AppDriverType");
                return (AppDriverTypeEnum)index;
            }
            set
            {
                SavePersistingSettingValue<int>("AppDriverType", (int)value);
            }
        }

        public long DVBTBandwidthKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("DVBTBandwidthKHz", 8000);
            }
            set
            {
                SavePersistingSettingValue<long>("DVBTBandwidthKHz", value);
            }
        }

        public long FMDVBTBandwidthKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("FMDVBTBandwidthKHz", 100);
            }
            set
            {
                SavePersistingSettingValue<long>("FMDVBTBandwidthKHz", value);
            }
        }

        public AppFontSizeEnum AppFontSize
        {
            get
            {
                var index = GetPersistingSettingValue<int>("AppFontSize");
                return (AppFontSizeEnum)index;
            }
            set
            {
                SavePersistingSettingValue<int>("AppFontSize", (int)value);
            }
        }

        public bool Fullscreen
        {
            get
            {
                return GetPersistingSettingValue<bool>("Fullscreen");
            }
            set
            {
                SavePersistingSettingValue<bool>("Fullscreen", value);
            }
        }

        public bool PlayOnBackground
        {
            get
            {
                return GetPersistingSettingValue<bool>("PlayOnBackground");
            }
            set
            {
                SavePersistingSettingValue<bool>("PlayOnBackground", value);
            }
        }

        public bool ShowTVChannels
        {
            get
            {
                return !HideTVChannels;
            }
            set
            {
                HideTVChannels = !value;
            }
        }

        public bool HideTVChannels
        {
            get
            {
                return GetPersistingSettingValue<bool>("HideTVChannels", false);
            }
            set
            {
                SavePersistingSettingValue<bool>("HideTVChannels", value);
            }
        }

        public bool ShowOnlyFavouriteChannels
        {
            get
            {
                return GetPersistingSettingValue<bool>("ShowOnlyFavouriteChannels", false);
            }
            set
            {
                SavePersistingSettingValue<bool>("ShowOnlyFavouriteChannels", value);
            }
        }

        public bool TuneDVBTEnabled
        {
            get
            {
                return GetPersistingSettingValue<bool>("TuneDVBTEnabled", true);
            }
            set
            {
                SavePersistingSettingValue<bool>("TuneDVBTEnabled", value);
            }
        }

        public bool TuneDVBT2Enabled
        {
            get
            {
                return GetPersistingSettingValue<bool>("TuneDVBT2Enabled", true);
            }
            set
            {
                SavePersistingSettingValue<bool>("TuneDVBT2Enabled", value);
            }
        }

        public bool TuneDVBTPreferred
        {
            get
            {
                return GetPersistingSettingValue<bool>("TuneDVBTPreferred", true);
            }
            set
            {
                SavePersistingSettingValue<bool>("TuneDVBTPreferred", value);
            }
        }


        public bool ShowNonFreeChannels
        {
            get
            {
                return GetPersistingSettingValue<bool>("ShowNonFreeChannels", true);
            }
            set
            {
                SavePersistingSettingValue<bool>("ShowNonFreeChannels", value);
            }
        }

        public bool ShowRadioChannels
        {
            get
            {
                return GetPersistingSettingValue<bool>("ShowRadioChannels", true);
            }
            set
            {
                SavePersistingSettingValue<bool>("ShowRadioChannels", value);
            }
        }

        public bool ShowOtherChannels
        {
            get
            {
                return GetPersistingSettingValue<bool>("ShowOtherChannels");
            }
            set
            {
                SavePersistingSettingValue<bool>("ShowOtherChannels", value);
            }
        }


        public bool AllowRemoteAccessService
        {
            get
            {
                return GetPersistingSettingValue<bool>("AllowRemoteAccessService");
            }
            set
            {
                SavePersistingSettingValue<bool>("AllowRemoteAccessService", value);
            }
        }

        public string RemoteAccessServiceIP
        {
            get
            {
                var ip = GetPersistingSettingValue<string>("RemoteAccessServiceIP");
                if (ip == default(string))
                {
                    try
                    {
                        var ipHostInfo = Dns.GetHostEntry(Dns.GetHostName());
                        ip = ipHostInfo.AddressList[0].ToString();
                    }
                    catch
                    {
                        ip = "192.168.1.10";
                    }
                }

                return ip;
            }
            set { SavePersistingSettingValue<string>("RemoteAccessServiceIP", value); }
        }

        public int RemoteAccessServicePort
        {
            get
            {
                var port = GetPersistingSettingValue<int>("RemoteAccessServicePort", 49152);
                return port;
            }
            set
            {
                SavePersistingSettingValue<int>("RemoteAccessServicePort", value);
            }
        }

        public string RemoteAccessServiceSecurityKey
        {
            get
            {
                var key = GetPersistingSettingValue<string>("RemoteAccessServiceSecurityKey", "DVBTTelevizor");
                return key;
            }
            set { SavePersistingSettingValue<string>("RemoteAccessServiceSecurityKey", value); }
        }

        public bool EnableLogging
        {
            get
            {
                return GetPersistingSettingValue<bool>("EnableLogging");
            }
            set
            {
                SavePersistingSettingValue<bool>("EnableLogging", value);
            }
        }

        public string ConfigDirectory
        {
            get
            {
                return _configDirectory;
            }
            set
            {
                _configDirectory = value;
            }
        }

        private string ChannelsConfigFileName
        {
            get
            {
                return Path.Join(ConfigDirectory, "DVBTTelevizor.MAUI.channels.json");
            }
        }

        public ObservableCollection<Channel> GetChannels()
        {
            try
            {
                _loggingService.Debug("Loading channels");

                var json = GetPersistingSettingValue<string>("ChannelsJson");

                if (!string.IsNullOrEmpty(json))
                {
                    var loadedChannels = JsonConvert.DeserializeObject<ObservableCollection<Channel>>(json);

                    if (loadedChannels != null && loadedChannels.Count > 0)
                    {
                        var sortedChannels = loadedChannels.OrderBy(p => p.Number.ToString().PadLeft(4, '0'));
                        return new ObservableCollection<Channel>(sortedChannels);
                    }
                }

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }

            return new ObservableCollection<Channel>();
        }

        public void ClearChannels()
        {
            try
            {
                _loggingService.Debug("Clearing channels");
                SavePersistingSettingValue<string>("ChannelsJson", JsonConvert.SerializeObject(new ObservableCollection<Channel>()));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }


        public long FrequencyFromKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("FrequencyFromKHz", 474000);
            }
            set
            {
                SavePersistingSettingValue<long>("FrequencyFromKHz", value);
            }
        }

        public long FrequencyToKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("FrequencyToKHz", 852000);
            }
            set
            {
                SavePersistingSettingValue<long>("FrequencyToKHz", value);
            }
        }

        public long FrequencyKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("FrequencyKHz", 474000);
            }
            set
            {
                SavePersistingSettingValue<long>("FrequencyKHz", value);
            }
        }

        public long FMFrequencyFromKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("FMFrequencyFromKHz", 88000);
            }
            set
            {
                SavePersistingSettingValue<long>("FMFrequencyFromKHz", value);
            }
        }

        public long FMFrequencyToKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("FMFrequencyToKHz", 108000);
            }
            set
            {
                SavePersistingSettingValue<long>("FMFrequencyToKHz", value);
            }
        }
        public long FMFrequencyKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("FMFrequencyKHz", 104000);
            }
            set
            {
                SavePersistingSettingValue<long>("FMFrequencyKHz", value);
            }
        }

        public long DABFrequencyFromKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("DABFrequencyFromKHz", 174928);
            }
            set
            {
                SavePersistingSettingValue<long>("DABFrequencyFromKHz", value);
            }
        }

        public long DABFrequencyToKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("DABFrequencyToKHz", 239200);
            }
            set
            {
                SavePersistingSettingValue<long>("DABFrequencyToKHz", value);
            }
        }
        public long DABFrequencyKHz
        {
            get
            {
                return GetPersistingSettingValue<long>("DABFrequencyKHz", 174928);
            }
            set
            {
                SavePersistingSettingValue<long>("DABFrequencyKHz", value);
            }
        }

        public int SDRDriverStreamPort
        {
            get
            {
                return GetPersistingSettingValue<int>("SDRDriverStreamPort", 5659);
            }
            set
            {
                SavePersistingSettingValue<int>("SDRDriverStreamPort", value);
            }
        }


        public int SDRDriverPort
        {
            get
            {
                return GetPersistingSettingValue<int>("SDRDriverPort", 5658);
            }
            set
            {
                SavePersistingSettingValue<int>("SDRDriverPort", value);
            }
        }

        public int SDRSampleRate
        {
            get
            {
                return GetPersistingSettingValue<int>("SDRSampleRate", 1024000);
            }
            set
            {
                SavePersistingSettingValue<int>("SDRSampleRate", value);
            }
        }

        public string Language
        {
            get
            {
                return GetPersistingSettingValue<string>("Language");
            }
            set
            {
                SavePersistingSettingValue<string>("Language", value);
            }
        }

        public string LoggingUDPIP
        {
            get
            {
                return GetPersistingSettingValue<string>("LoggingUDPIP", "10.0.0.2");
            }
            set
            {
                SavePersistingSettingValue<string>("LoggingUDPIP", value);
            }
        }

        public bool WriteToExternalDevice
        {
            get
            {
                return GetPersistingSettingValue<bool>("WriteToExternalDevice", false);
            }
            set
            {
                SavePersistingSettingValue<bool>("WriteToExternalDevice", value);
            }
        }

        public string ExternalDevicePath
        {
            get
            {
                return GetPersistingSettingValue<string>("ExternalDevicePath");
            }
            set
            {
                SavePersistingSettingValue<string>("ExternalDevicePath", value);
            }
        }

        public string ExternalDevicePathUri
        {
            get
            {
                return GetPersistingSettingValue<string>("ExternalDevicePathUri");
            }
            set
            {
                SavePersistingSettingValue<string>("ExternalDevicePathUri", value);
            }
        }

        public string OutputDirectory
        {
            get
            {
                // Windows output directory
                return ConfigDirectory;
            }
        }

        public string LastSelectedChannelUniqueIdentifier
        {
            get
            {
                return GetPersistingSettingValue<string>("LastSelectedChannelUniqueIdentifier");
            }
            set
            {
                SavePersistingSettingValue<string>("LastSelectedChannelUniqueIdentifier", value);
            }
        }

        public bool SledovaniTVEnabled
        {
            get
            {
                return GetPersistingSettingValue<bool>("SledovaniTVEnabled");
            }
            set
            {
                SavePersistingSettingValue<bool>("SledovaniTVEnabled", value);
            }
        }

        public bool SledovaniTVShowAdultChannels
        {
            get
            {
                return GetPersistingSettingValue<bool>("SledovaniTVShowAdultChannels");
            }
            set
            {
                SavePersistingSettingValue<bool>("SledovaniTVShowAdultChannels", value);
            }
        }

        public string SledovaniTVUserName
        {
            get
            {
                return GetPersistingSettingValue<string>("SledovaniTVUserName");
            }
            set
            {
                SavePersistingSettingValue<string>("SledovaniTVUserName", value);
            }
        }

        public string SledovaniTVPassword
        {
            get
            {
                return GetPersistingSettingValue<string>("SledovaniTVPassword");
            }
            set
            {
                SavePersistingSettingValue<string>("SledovaniTVPassword", value);
            }
        }

        public string SledovaniTVPIN
        {
            get
            {
                return GetPersistingSettingValue<string>("SledovaniTVPIN");
            }
            set
            {
                SavePersistingSettingValue<string>("SledovaniTVPIN", value);
            }
        }

        public string SledovaniTVDeviceID
        {
            get
            {
                return GetPersistingSettingValue<string>("SledovaniTVDeviceID");
            }
            set
            {
                SavePersistingSettingValue<string>("SledovaniTVDeviceID", value);
            }
        }

        public string SledovaniTVDevicePassword
        {
            get
            {
                return GetPersistingSettingValue<string>("SledovaniTVDevicePassword");
            }
            set
            {
                SavePersistingSettingValue<string>("SledovaniTVDevicePassword", value);
            }
        }

        public string SledovaniTVResolution
        {
            get
            {
                return GetPersistingSettingValue<string>("SledovaniTVResolution");
            }
            set
            {
                SavePersistingSettingValue<string>("SledovaniTVResolution", value);
            }
        }

        public string FilteredMultiplexes
        {
            get
            {
                return GetPersistingSettingValue<string>("FilteredMultiplexes");
            }
            set
            {
                SavePersistingSettingValue<string>("FilteredMultiplexes", value);
            }
        }

        public bool UpdatedTo2026
        {
            get
            {
                return GetPersistingSettingValue<bool>("UpdatedTo2026");
            }
            set
            {
                SavePersistingSettingValue<bool>("UpdatedTo2026", value);
            }
        }

        public bool UpdatedTo2026_rev2
        {
            get
            {
                return GetPersistingSettingValue<bool>("UpdatedTo2026_rev2");
            }
            set
            {
                SavePersistingSettingValue<bool>("UpdatedTo2026_rev2", value);
            }
        }

        public bool UpdatedTo2026_rev3
        {
            get
            {
                return GetPersistingSettingValue<bool>("UpdatedTo2026_rev3");
            }
            set
            {
                SavePersistingSettingValue<bool>("UpdatedTo2026_rev3", value);
            }
        }

        public bool UpdatedTo2026_rev4
        {
            get
            {
                return GetPersistingSettingValue<bool>("UpdatedTo2026_rev4");
            }
            set
            {
                SavePersistingSettingValue<bool>("UpdatedTo2026_rev4", value);
            }
        }
        public bool UpdatedTo2026_rev5
        {
            get
            {
                return GetPersistingSettingValue<bool>("UpdatedTo2026_rev5");
            }
            set
            {
                SavePersistingSettingValue<bool>("UpdatedTo2026_rev5", value);
            }
        }

        public bool RTLSDREnabled
        {
            get
            {
                return GetPersistingSettingValue<bool>("RTLSDREnabled");
            }
            set
            {
                SavePersistingSettingValue<bool>("RTLSDREnabled", value);
            }
        }

        public bool FMMono
        {
            get
            {
                return GetPersistingSettingValue<bool>("FMMono");
            }
            set
            {
                SavePersistingSettingValue<bool>("FMMono", value);
            }
        }

        public bool UseAndroidAudioTrack
        {
            get
            {
                return GetPersistingSettingValue<bool>("UseAndroidAudioTrack");
            }
            set
            {
                SavePersistingSettingValue<bool>("UseAndroidAudioTrack", value);
            }
        }

        public bool TestingMode
        {
            get
            {
                return GetPersistingSettingValue<bool>("TestingMode");
            }
            set
            {
                SavePersistingSettingValue<bool>("TestingMode", value);
            }
        }


        public GainEnum Gain
        {
            get
            {
                var index = GetPersistingSettingValue<int>("Gain");
                return (GainEnum)index;
            }
            set
            {
                SavePersistingSettingValue<int>("Gain", (int)value);
            }
        }

        public int GainValue
        {
            get
            {
                return GetPersistingSettingValue<int>("GainValue", 0);
            }
            set
            {
                SavePersistingSettingValue<int>("GainValue", value);
            }
        }

        public bool AllowRemoteSDR
        {
            get
            {
                return GetPersistingSettingValue<bool>("AllowRemoteSDR");
            }
            set
            {
                SavePersistingSettingValue<bool>("AllowRemoteSDR", value);
            }
        }

        public string RemoteSDRIP
        {
            get
            {
                return GetPersistingSettingValue<string>("RemoteSDRIP");
            }
            set
            {
                SavePersistingSettingValue<string>("RemoteSDRIP", value);
            }
        }

        public int RemoteSDRPort
        {
            get
            {
                return GetPersistingSettingValue<int>("RemoteSDRPort", 1234);
            }
            set
            {
                SavePersistingSettingValue<int>("RemoteSDRPort", value);
            }
        }

        public bool AllowRemoteVLC
        {
            get
            {
                return GetPersistingSettingValue<bool>("AllowRemoteVLC");
            }
            set
            {
                SavePersistingSettingValue<bool>("AllowRemoteVLC", value);
            }
        }

        public string RemoteVLCIP
        {
            get
            {
                return GetPersistingSettingValue<string>("RemoteVLCIP");
            }
            set
            {
                SavePersistingSettingValue<string>("RemoteVLCIP", value);
            }
        }

        public int RemoteVLCPort
        {
            get
            {
                return GetPersistingSettingValue<int>("RemoteVLCPort", 8080);
            }
            set
            {
                SavePersistingSettingValue<int>("RemoteVLCPort", value);
            }
        }

        public string RemoteVLCPassword
        {
            get
            {
                return GetPersistingSettingValue<string>("RemoteVLCPassword");
            }
            set
            {
                SavePersistingSettingValue<string>("RemoteVLCPassword", value);
            }
        }
    }
}
