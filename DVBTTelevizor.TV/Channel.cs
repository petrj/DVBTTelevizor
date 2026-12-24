using DVBTTelevizor;
using DVBTTelevizor.TV;
using MPEGTS;
using Newtonsoft.Json;
using RTLSDR.Common;
using SQLite;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Text;

namespace DVBTTelevizor
{
    [Table("Channels")]
    public class Channel : JSONObject, IListViewSelector
    {
        [PrimaryKey, Column("Number")]

        public string CacheFolder { get; set; } = "img";
        public string Number { get; set; } = "0";
        public string TuneFlag { get; set; } = String.Empty;
        public string? ChannelId { get; set; }
        public string? Url { get; set; }
        public string? IconUrl { get; set; }

        public bool Selected { get; set; } = false;
        public bool Focused { get; set; } = false;

        public long Frequency { get; set; }
        public long ProgramMapPID { get; set; }
        public long ProgramNumber { get; set; }
        public ServiceTypeEnum Type { get; set; } = ServiceTypeEnum.Other;
        public EventItem? CurrentEventItem { get; set; } = null;
        public EventItem? NextEventItem { get; set; } = null;

        public long Bandwdith { get; set; }

        [JsonProperty("DVBTType")] // backward compatibility!!!
        public ChannelTypeEnum ChannelType { get; set; }

        public string? Name { get; set; } = null;
        public string? ProviderName { get; set; } = null;
        public bool NonFree { get; set; } = false; // backward compatibility!!!

        public Dictionary<int, string> VideoTracks { get; set; } = new Dictionary<int, string>();
        public Dictionary<int, string> Subtitles { get; set; } = new Dictionary<int, string>();
        public Dictionary<int, string> AudioTracks { get; set; } = new Dictionary<int, string>();
        public string? VideoSize { get; set; }

        public string? SelectedSubtitle { get; set; } = null;
        public string? SelectedAudioTrack { get; set; } = null;
        public string? Position { get; set; } = null;
        public string? PositionDescription { get; set; } = null;

        public bool Favourite { get; set; } = false;

        private bool _recording = false;

        public bool IsVideoAvailable()
        {
            var videoAvailable = true;
            switch (ChannelType)
            {
                case ChannelTypeEnum.DAB:
                case ChannelTypeEnum.FM:
                    videoAvailable = false;
                    break;
                case ChannelTypeEnum.DVBT:
                case ChannelTypeEnum.DVBT2:
                    videoAvailable = ServiceType != DVBTDriverServiceType.Radio;
                    break;
                default:
                    videoAvailable = true;
                    break;
            }

            return videoAvailable;
        }
        public string UniqueIdentifier
        {
            get
            {
                return $"{ChannelType}-{ChannelId}-{Frequency}-{ProgramMapPID}-{ProviderName}";
            }
        }

        public static string GetDefaultUniqueIdentifier(string channelId)
        {
            return $"DVBT-{channelId}-0-0-";
        }

        public static Channel? GetPreviousChannel(Channel channel, ObservableCollection<Channel> channels)
        {
            Channel? prev = null;
            foreach (var ch in channels)
            {
                if (ch == channel)
                {
                    return prev;
                }

                prev = ch;
            }

            return null;
        }

        public static bool IsNumberUnique(string number, ObservableCollection<Channel>? channels)
        {
            if (channels == null)
                return false;

            int count = 0;
            foreach (var ch in channels)
            {
                if (ch.Number == number)
                {
                    count++;
                }
            }

            return count == 1;
        }

        public static Channel? GetNextChannel(Channel channel, ObservableCollection<Channel> channels)
        {
            var found = false;
            foreach (var ch in channels)
            {
                if (found)
                {
                    return ch;
                }

                if (ch == channel)
                {
                    found = true;
                }
            }

            return null;
        }

        public static Channel? GetChannelByUniqueId(string uniqueIdentifier, ObservableCollection<Channel> channels)
        {
            foreach (var channel in channels)
            {
                if (channel.UniqueIdentifier == uniqueIdentifier)
                {
                    return channel;
                }
            }

            return null;
        }

        public string FrequencyAndMapPID
        {
            get
            {
                return Frequency.ToString() + "[" + ProgramMapPID.ToString() + "]";
            }
        }

        public string BandwdithLabel
        {
            get
            {
                var mhzN = Bandwdith % 1000000;
                if  (mhzN == 0)
                {
                    return (Bandwdith / 1000000).ToString("N0") + " MHz";
                } else
                {
                    return (Bandwdith / 1000000).ToString("N3") + " MHz";
                }
            }
        }

        public bool Free
        {
            get
            {
                return !NonFree;
            }
        }

        public string LockIcon
        {
            get
            {
                return NonFree ? "lock.png" : "empty.png";
            }
        }

        public string FavIcon
        {
            get
            {
                return Favourite ? "fav.png" : "empty.png";
            }
        }

        public string FrequencyLabel
        {
            get
            {
                return (Frequency / 1000000).ToString("N3") + " MHz";
            }
        }

        public string? ProviderNameAndFrequencyShortLabel
        {
            get
            {
                if (Frequency == 0)
                {
                    return ProviderName;
                }

                if (string.IsNullOrWhiteSpace(ProviderName))
                {
                    return FrequencyShortLabel;
                }

                return $"{ProviderName} - {FrequencyShortLabel}";
            }
        }

        public string FrequencyShortLabel
        {
            get
            {
                return DVBTDriverConnector.GetHumanReadableFrequency(Frequency);
            }
        }

        public bool Recording
        {
            get
            {
                return _recording;
            }
            set
            {
                _recording = value;
                OnPropertyChanged(nameof(RecordingLabel));
            }
        }

        public string RecordingLabel
        {
            get
            {
                if (Recording)
                    return "\u25CF";

                return string.Empty;
            }
        }

        public string ChannelTypeLabel
        {
            get
            {
                var res = string.Empty;
                switch (ChannelType)
                {
                    case ChannelTypeEnum.DVBT:
                        res = "DVBT";
                        break;
                    case ChannelTypeEnum.DVBT2:
                        res = "DVBT2";
                        break;
                    case ChannelTypeEnum.DAB:
                        res = "DAB";
                        break;
                    case ChannelTypeEnum.FM:
                        res = "FM";
                        break;
                }

                switch (ServiceType)
                {
                    case DVBTDriverServiceType.Radio:
                    case DVBTDriverServiceType.TV:
                        return $"{res} {ServiceType}";
                    default:
                        return $"{res}";
                }
            }
        }

        public DVBTDriverServiceType ServiceType
        {
            get
            {
                switch (Type)
                {
                    case ServiceTypeEnum.DigitalRadioSoundService:
                    case ServiceTypeEnum.AdvancedCodecDigitalRadioSoundService:
                    case ServiceTypeEnum.FMRadioService:
                        return DVBTDriverServiceType.Radio;
                    case ServiceTypeEnum.DigitalTelevisionService:
                    case ServiceTypeEnum.NVODReferenceService:
                    case ServiceTypeEnum.NVODTimeShiftedService:
                    case ServiceTypeEnum.MPEG2HDDigitalTelevisionService:
                    case ServiceTypeEnum.H264AVCSDDigitalTelevisionService:
                    case ServiceTypeEnum.H264AVCSDNVODReferenceService:
                    case ServiceTypeEnum.H264AVCSDNVODTimeShiftedService:
                    case ServiceTypeEnum.H264AVCHDDigitalTelevisionService:
                    case ServiceTypeEnum.H264AVCHDNVODReferenceService:
                    case ServiceTypeEnum.H264AVCHDNVODRTimeShiftedService:
                    case ServiceTypeEnum.H264AVCFrameCompatiblePlanoStereoscopicHDNVODTimeShiftedService:
                    case ServiceTypeEnum.H264AVCFrameCompatiblePlanoStereoscopicHDNVODReferenceService:
                    case ServiceTypeEnum.H264AVCFrameCompatiblePlanoStereoscopicHDDigitalTelevisionService:
                    case ServiceTypeEnum.HEVCDigitalTelevisionService:
                        return DVBTDriverServiceType.TV;
                }

                return DVBTDriverServiceType.Other;
            }
        }

        public string ServiceTypeLabel
        {
            get
            {
                if (Type == ServiceTypeEnum.Other)
                {
                    switch (ServiceType)
                    {
                        case DVBTDriverServiceType.TV:
                            return "TV";
                        case DVBTDriverServiceType.Radio:
                            return "Radio";
                    }

                    return "Other/unknown";
                }

                switch (Type)
                {
                    case ServiceTypeEnum.DigitalRadioSoundService:
                        return "Radio";
                    case ServiceTypeEnum.AdvancedCodecDigitalRadioSoundService:
                        return "Advanced codec radio";
                    case ServiceTypeEnum.DigitalTelevisionService:
                        return "TV";
                    case ServiceTypeEnum.NVODReferenceService:
                    case ServiceTypeEnum.NVODTimeShiftedService:
                        return "NVOD";
                    case ServiceTypeEnum.MPEG2HDDigitalTelevisionService:
                        return "MPEG2 HD TV";
                    case ServiceTypeEnum.H264AVCSDDigitalTelevisionService:
                    case ServiceTypeEnum.H264AVCSDNVODReferenceService:
                    case ServiceTypeEnum.H264AVCSDNVODTimeShiftedService:
                        return "H.264/AVC SD TV";
                    case ServiceTypeEnum.H264AVCHDDigitalTelevisionService:
                    case ServiceTypeEnum.H264AVCHDNVODReferenceService:
                    case ServiceTypeEnum.H264AVCHDNVODRTimeShiftedService:
                        return "H.264/AVC HD TV";
                    case ServiceTypeEnum.H264AVCFrameCompatiblePlanoStereoscopicHDNVODTimeShiftedService:
                    case ServiceTypeEnum.H264AVCFrameCompatiblePlanoStereoscopicHDNVODReferenceService:
                    case ServiceTypeEnum.H264AVCFrameCompatiblePlanoStereoscopicHDDigitalTelevisionService:
                        return "H.264/AVC stereoscopic TV";
                    case ServiceTypeEnum.HEVCDigitalTelevisionService:
                        return "HEVC TV";
                }

                return "Other/unknown";
            }
        }

        public string CurrentEPGEventTitle
        {
            get
            {
                if (CurrentEventItem == null)
                    return string.Empty;

                return CurrentEventItem.EventName;
            }
        }

        public double CurrentEPGEventProgress
        {
            get
            {
                if (PermanentCurrentEvent())
                {
                    return 0;
                }

                var epg = CurrentEventItem;

                return epg == null
                    ? 0
                    : epg.Progress;
            }
        }

        // Remote VLC, DAB or FM drivers does not provide time of events
        // such events are defined as whole-day event form 00:00 to 23:59:59
        // for such event will not be displayed the time
        public bool PermanentCurrentEvent()
        {
            if (CurrentEventItem == null ||
                CurrentEventItem.FinishTime == DateTime.MinValue ||
                CurrentEventItem.StartTime == DateTime.MinValue ||
                CurrentEventItem.FinishTime == DateTime.MaxValue ||
                CurrentEventItem.FinishTime == DateTime.MaxValue)
                {
                    return false;
                }

            if (CurrentEventItem.StartTime > DateTime.Now ||
                CurrentEventItem.FinishTime < DateTime.Now)
            {
                return false;
            }

            return (CurrentEventItem.FinishTime - CurrentEventItem.StartTime).TotalHours >23;
        }

        public string CurrentEPGEventTime
        {
            get
            {
                if (CurrentEventItem == null ||
                    CurrentEventItem.StartTime > DateTime.Now ||
                    CurrentEventItem.FinishTime < DateTime.Now)
                    return string.Empty;

                if (PermanentCurrentEvent())
                {
                    return string.Empty;
                }
                return CurrentEventItem.StartTime.ToString("HH:mm") + " - " + CurrentEventItem.FinishTime.ToString("HH:mm");
            }
        }

        public string NameWithNumber
        {
            get
            {
                return $"{Number} - {Name}";
            }
        }

        public string NextEPGEventTitle
        {
            get
            {
                if (NextEventItem == null)
                    return string.Empty;

                return "\u2192 " + NextEventItem.EventName;
            }
        }

        public void ClearEPG()
        {
            CurrentEventItem = null;
            NextEventItem = null;
        }

        public void SetCurrentEvent(EPGCurrentEvent currentEvent)
        {
            if (currentEvent == null)
                return;

            if (currentEvent.CurrentEventItem != null)
                CurrentEventItem = currentEvent.CurrentEventItem;

            if (currentEvent.NextEventItem != null)
                NextEventItem = currentEvent.NextEventItem;
        }

        public void NotifyChanges()
        {
            OnPropertyChanged(nameof(BackgroundColor));
            OnPropertyChanged(nameof(ChannelTextLabelColor));
            OnPropertyChanged(nameof(CurrentEPGEventTitle));
            OnPropertyChanged(nameof(NextEPGEventTitle));
            OnPropertyChanged(nameof(CurrentEPGEventTime));
            OnPropertyChanged(nameof(CurrentEPGEventProgress));
            OnPropertyChanged(nameof(ProviderNameAndFrequencyShortLabel));
            OnPropertyChanged(nameof(FavIcon));
            OnPropertyChanged(nameof(TuneFlag));
        }

        public string Icon
        {
            get
            {
                // There is some bug in Android (Motorola) and no image is shown when url used, using cahce instead of url, so we will use cache for all channels, not only SledovaniTV

                if (!string.IsNullOrWhiteSpace(CacheFolder))
                {
                    var ext = ImgCache.GetFileExtensionFromUrl(IconUrl);

                    // by UniqueIdentifier
                    var normalizedFileName = ImgCache.ToNormalizedFileName(UniqueIdentifier) + ext;
                    var cachedFileName = Path.Combine(CacheFolder, normalizedFileName);
                    if (File.Exists(cachedFileName))
                    {
                        return cachedFileName;
                    }

                    // by name
                    normalizedFileName = ImgCache.ToNormalizedFileName(Name) + ext;
                    cachedFileName = Path.Combine(CacheFolder, normalizedFileName);
                    if (File.Exists(cachedFileName))
                    {
                        return cachedFileName;
                    }
                }

                var icon = "other.png";

                switch (ChannelType)
                {
                    case ChannelTypeEnum.DVBT:
                    case ChannelTypeEnum.DVBT2:
                    case ChannelTypeEnum.SledovaniTV:
                        switch (ServiceType)
                        {
                            case DVBTDriverServiceType.TV:
                                icon = "tv.png";
                                    break;
                            case DVBTDriverServiceType.Radio:
                                icon = "radio.png";
                                break;
                        }
                        break;
                    case ChannelTypeEnum.FM:
                        icon = "radio.png";
                        break;
                    case ChannelTypeEnum.DAB:
                        icon = "digitalradio.png";
                        break;
                }

                return icon;
            }
        }

        public string BackgroundColor
        {
            get
            {
                return Selected
                    ? Focused
                        ? "#007cd2"
                        : "#005794"   // unfocused
                    : "Transparent";  // unselected
            }
        }

        public string ChannelTextLabelColor
        {
            get
            {
                return Selected
                    ? "#FFFFFF" //"#000099"
                    : "#41b3ff";
            }
        }

        public Channel Clone()
        {
            var channel = new Channel();

            channel.Name = Name;
            channel.ChannelId = ChannelId;
            channel.Url = Url;
            channel.IconUrl = IconUrl;
            channel.ChannelType = ChannelType;
            channel.ProviderName = ProviderName;
            channel.Frequency = Frequency;
            channel.Bandwdith = Bandwdith;
            channel.ProgramMapPID = ProgramMapPID;
            channel.Type = Type;
            channel.Bandwdith = Bandwdith;
            channel.Number = Number;
            channel.NonFree = NonFree;
            channel.ProgramNumber = ProgramNumber;

            channel.AudioTracks = new Dictionary<int, string>();
            foreach (var track in AudioTracks)
            {
                channel.AudioTracks.Add(track.Key, track.Value);
            }
            channel.VideoTracks = new Dictionary<int, string>();
            foreach (var track in VideoTracks)
            {
                channel.VideoTracks.Add(track.Key, track.Value);
            }
            channel.Subtitles = new Dictionary<int, string>();
            foreach (var sub in Subtitles)
            {
                channel.Subtitles.Add(sub.Key, sub.Value);
            }
            channel.SelectedAudioTrack = SelectedAudioTrack;
            channel.SelectedSubtitle = SelectedSubtitle;

            channel.Position = Position;
            channel.PositionDescription = PositionDescription;
            channel.Favourite = Favourite;

            return channel;
        }

        public bool ChannelExists(ObservableCollection<Channel> channels)
        {
            foreach (var ch in channels)
            {
                if (ch.FrequencyAndMapPID == FrequencyAndMapPID)
                {
                    return true;
                }
            }

            return false;
        }

        public static int GetNextChannelNumber(ObservableCollection<Channel> channels)
        {
            var res = 0;

            foreach (var ch in channels)
            {
                int n;
                if (int.TryParse(ch.Number, out n))
                {
                    if (n > res)
                    {
                        res = n;
                    }
                }
            }

            return res + 1;
        }
    }
}
