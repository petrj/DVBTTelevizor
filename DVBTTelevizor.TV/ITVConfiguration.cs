using DVBTTelevizor.MAUI;
using DVBTTelevizor.TV;
using Newtonsoft.Json;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Text;
using System.Threading.Tasks;

namespace DVBTTelevizor
{
    public interface ITVConfiguration
    {
        public string ConfigDirectory { get; set; }

        public ObservableCollection<Channel> GetChannels();

        public void ClearChannels();

        public string LastSelectedChannelUniqueIdentifier { get; set; }

        public string AutoPlayedChannelUniqueID { get; set; }

        public AppDriverTypeEnum AppDriverType { get; set; }
        public AppFontSizeEnum AppFontSize { get; set; }
        public string Language { get; set; }

        public string FilteredMultiplexes { get; set; }

        public bool Fullscreen { get; set; }
        public bool PlayOnBackground { get; set; }

        public bool ShowTVChannels { get; set; }
        public bool ShowNonFreeChannels { get; set; }
        public bool ShowRadioChannels { get; set; }
        public bool ShowOtherChannels { get; set; }

        public bool ShowOnlyFavouriteChannels { get; set; }

        public bool AllowRemoteAccessService { get; set; }
        public string RemoteAccessServiceIP { get; set; }
        public int RemoteAccessServicePort { get; set; }
        public string RemoteAccessServiceSecurityKey { get; set; }

        public bool EnableLogging { get; set; }
        public string LoggingUDPIP { get; set; }

        public bool TuneDVBTEnabled { get; set; }
        public bool TuneDVBT2Enabled { get; set; }
        public bool TuneDVBTPreferred { get; set; }

        public long FrequencyFromKHz { get; set; }
        public long FrequencyToKHz { get; set; }
        public long FrequencyKHz { get; set; }

        public long FMFrequencyFromKHz { get; set; }
        public long FMFrequencyKHz { get; set; }
        public long FMFrequencyToKHz { get; set; }

        public long DABFrequencyFromKHz { get; set; }
        public long DABFrequencyKHz { get; set; }
        public long DABFrequencyToKHz { get; set; }


        public long DVBTBandwidthKHz { get; set; }
        public long FMDVBTBandwidthKHz { get; set; }

        public int SDRDriverStreamPort { get; set; }
        public int SDRDriverPort { get; set; }
        public int SDRSampleRate { get; set; }

        public bool WriteToExternalDevice { get; set; }
        string ExternalDevicePath { get; set; }
        string ExternalDevicePathUri { get; set; }

        public string OutputDirectory { get; }

        bool   SledovaniTVEnabled { get; set; }
        string SledovaniTVUserName { get; set; }
        string SledovaniTVPassword { get; set; }
        bool   SledovaniTVShowAdultChannels { get; set; }
        string SledovaniTVPIN { get; set; }
        string SledovaniTVDeviceID { get; set; }
        string SledovaniTVDevicePassword { get; set; }

        string SledovaniTVResolution { get; set; }

        bool RTLSDREnabled { get; set; }

        bool TestingMode { get; set; }
        GainEnum Gain { get; set; }
        int GainValue { get; set; }

        bool AllowRemoteSDR { get; set; }
        string RemoteSDRIP { get; set; }
        int RemoteSDRPort { get; set; }

        bool UpdatedTo2026 { get; set; }
        bool UpdatedTo2026_rev2 { get; set; }
        bool UpdatedTo2026_rev3 { get; set; }
        bool UpdatedTo2026_rev4 { get; set; }
        bool UpdatedTo2026_rev5 { get; set; }


        bool AllowRemoteVLC { get; set; }
        string RemoteVLCIP { get; set; }
        int RemoteVLCPort { get; set; }
        string RemoteVLCPassword { get; set; }

        bool FMMono { get; set; }
        bool UseAndroidAudioTrack { get; set; }
    }
}
