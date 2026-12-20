using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;
using LoggerService;
using RTLSDR;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace DVBTTelevizor.MAUI
{
    public class DriverPageViewModel : BaseViewModel
    {
        private string _range = string.Empty;
        private DriverStat? _driverStat = null;

        private AppDriverTypeEnum _pageDriver = AppDriverTypeEnum.DVBT;
        private bool? _dvbtDriverInstalled = null;
        private bool? _rtlsdrDriverInstalled = null;
        private IDriverConnector? _driver = null;

        // android driver is woring on foreground and driver state cannot be updated by DriverChangedMessage
        private bool _isConnecting = false;
        private bool _isDisConnecting = false;

        public DriverPageViewModel(ILoggingService loggingService, IDriverConnector? driver, ITVConfiguration tvConfiguration, IPublicDirectoryProvider publicDirectoryProvider)
          : base(loggingService, driver, tvConfiguration, publicDirectoryProvider)
        {
            _driver = driver;

            WeakReferenceMessenger.Default.Register<DriverUpdateStatMessage>(this, (r, m) =>
            {
                _driverStat = m.Value;
                NotifyDriverStatChange();
            });

            WeakReferenceMessenger.Default.Register<DriverChangedMessage>(this, (r, m) =>
            {
                _driver = m.Value;
                Task.Run(async () =>
                 {
                    await CheckDriver();;
                 });
            });

            WeakReferenceMessenger.Default.Register<CheckDriversResultMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await CheckDriver();
                });

                DvbtDriverInstalled = m.Value.DVBT;
                RtlsdrDriverInstalled = m.Value.RTLSDR;
            });
        }

        public bool IsConnecting
        {
            get
                { return _isConnecting; }
            set
            {
                _isConnecting = value;
                NotifyDriverChange();
            }
        }

        public bool IsDisConnecting
        {
            get
            { return _isDisConnecting; }
            set
            {
                _isDisConnecting = value;
                NotifyDriverChange();
            }
        }

        public bool? DvbtDriverInstalled
        {
            get => _dvbtDriverInstalled;
            set
            {
                _dvbtDriverInstalled = value;
                NotifyDriverChange();
            }
        }
        public bool? RtlsdrDriverInstalled
        {
            get => _rtlsdrDriverInstalled;
            set
            {
                _rtlsdrDriverInstalled = value;
                NotifyDriverChange();
            }
        }

        public async Task CheckDriver()
        {
            try
            {
                _range = string.Empty;

                if (_driver == null)
                    return;

                // when conecting DVBTdriver, State can be in UNKNOWN state, so ignoring this state for discard IsConnecting/IdDisonnecting
                if (!_driver.State.HasFlag(DVBTDriverStateEnum.Unknown))
                {
                    IsConnecting = _driver.State.HasFlag(DVBTDriverStateEnum.Connecting);
                    IsDisConnecting = _driver.State.HasFlag(DVBTDriverStateEnum.DisConnecting);
                }

                if (_driver.State.HasFlag(DVBTDriverStateEnum.Connecting))
                {
                    _loggingService.Info(DeviceFriendlyName + ": Driver is connecting, waiting for connection to complete before checking capabilities.");
                }

                if (_driver.State.HasFlag(DVBTDriverStateEnum.Connected))
                {
                    var cap = await _driver.GetCapabalities();

                    // setting min/max frequencies from device
                    if (cap.SuccessFlag)
                    {
                        _range = $"{Convert.ToDouble(cap.minFrequency / 1E+6).ToString("N1")} - {Convert.ToDouble(cap.maxFrequency / 1E+6).ToString("N1")} MHz";
                    }
                }
            }
            finally
            {
                NotifyDriverChange();
            }
        }

        public IDriverConnector Driver
        {
            get
            {
                return _driver;
            }
        }


        public AppDriverTypeEnum PageDriver
        {
            get
            {
                return _pageDriver;
            }
            set
            {
                _pageDriver = value;

                NotifyDriverChange();
            }
        }

        public string PageDriverTitle
        {
            get
            {
                switch (_pageDriver)
                {
                    case AppDriverTypeEnum.DVBT:
                        return "DVB-T".Translated();
                    case AppDriverTypeEnum.DAB:
                        return "DAB".Translated();
                    case AppDriverTypeEnum.FM:
                        return "FM".Translated();
                    default:
                        return "Driver".Translated();
                }
            }
        }

        public void NotifyDriverChange()
        {
            _loggingService.Info($"DriverPageViewModel: NotifyDriverChange");

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                OnPropertyChanged(nameof(PageDriver));
                OnPropertyChanged(nameof(PageDriverTitle));
                OnPropertyChanged(nameof(ConnectButtonVisible));
                OnPropertyChanged(nameof(GainButtonVisible));
                OnPropertyChanged(nameof(DriverPreferencesVisible));

                OnPropertyChanged(nameof(InstallDriverButtonVisible));
                OnPropertyChanged(nameof(DriverIconImage));
                OnPropertyChanged(nameof(LastTuneFrequency));
                OnPropertyChanged(nameof(ConnectedDeviceVisible));
                OnPropertyChanged(nameof(ConnectedDevice));
                OnPropertyChanged(nameof(StatusTitle));

                OnPropertyChanged(nameof(DisconnectButtonVisible));
                OnPropertyChanged(nameof(ConnectedDeviceRange));
                OnPropertyChanged(nameof(ConnectedDeviceQueue));
                OnPropertyChanged(nameof(ConnectedDeviceSynced));
            });
        }

        public void NotifyDriverStatChange()
        {
            //_loggingService.Info($"DriverPageViewModel: NotifyDriverStatChange");

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                OnPropertyChanged(nameof(Bitrate));
                OnPropertyChanged(nameof(GainTitle));
                OnPropertyChanged(nameof(ConnectedDeviceQueue));
                OnPropertyChanged(nameof(ConnectedDeviceSynced));
            });
        }


        public string LastTuneFrequency
        {
            get
            {
                if (_driverStat == null)
                {
                    return String.Empty;
                }

                return _driverStat.Frequency;
            }
        }

        public string DriverIconImage
        {
            get
            {
                if (IsConnecting)
                {
                    return "donglepurple.png";
                }

                if (_driver == null)
                {
                    return "donglegray.png";
                }

                if (_driver.DriverType == _pageDriver)
                {
                    // same driver

                    if (_driver.State.HasFlag(DVBTDriverStateEnum.Unknown))
                    {
                        return "donglered.png";
                    }

                    if (
                        (_driver.State.HasFlag(DVBTDriverStateEnum.Connecting)) ||
                        (_driver.State.HasFlag(DVBTDriverStateEnum.DisConnecting))
                        )
                    {
                        return "donglepurple.png";
                    }

                    if (_driver.State.HasFlag(DVBTDriverStateEnum.Connected))
                    {
                        return "donglegreen.png";
                    }

                    if (!IsDriverInstalled(_pageDriver))
                    {
                        return "donglegray.png";
                    }

                    if (_driver.State.HasFlag(DVBTDriverStateEnum.Disconnected))
                    {
                        return "dongleorange.png";
                    }
                }

                if (!IsDriverInstalled(_driver.DriverType))
                {
                    return "donglegray.png";
                }

                return "dongleorange.png";
            }
        }


        public string StatusTitle
        {
            get
            {
                if (_driver == null || _pageDriver == null)
                {
                    return "No driver".Translated(); // page is not yet initialized
                }

                if (!IsDriverInstalled(_pageDriver))
                {
                    return "Driver not installed".Translated();
                }

                if (IsConnecting)
                {
                    return "Connecting".Translated();
                }

                if (_driver.DriverType == _pageDriver)
                {
                    // same driver
                    if (_driver.State.HasFlag(DVBTDriverStateEnum.Connecting))
                    {
                        return "Connecting".Translated();
                    }
                    else if (_driver.State.HasFlag(DVBTDriverStateEnum.DisConnecting))
                    {
                        return "Disconnecting".Translated();
                    }
                    else if (_driver.State.HasFlag(DVBTDriverStateEnum.Connected))
                    {
                        return "Connected".Translated();
                    }
                    else
                    {
                        return "Disconnected".Translated();
                    }
                }
                else
                {
                    // different driver
                    return "Not connected".Translated();
                }
            }
        }

        public bool DriverPreferencesVisible
        {
            get
            {
                if (_pageDriver == null)
                {
                    return false; // page is not yet initialized
                }

                return IsDriverInstalled(_pageDriver);
            }
        }

        public string ConnectedDevice
        {
            get
            {
                if (_driver == null)
                {
                    return String.Empty;
                }

                if (!IsDriverInstalled(_pageDriver))
                {
                    return String.Empty;
                }

                if (_driver.Configuration == null)
                {
                    return String.Empty;
                }


                return _driver.Configuration.DeviceName;
            }
        }

        public bool ConnectedDeviceVisible
        {
            get
            {
                return (_driver != null) && _driver.Connected;
            }
        }

        public string ConnectedDeviceRange
        {
            get
            {
                return _range;
            }
        }


        public bool ConnectedDeviceSynced
        {

            get
            {
                return (_driver != null) && (_driver.Connected)
                    ? _driver.Synced
                    : false;
            }
        }



        public string ConnectedDeviceQueue
        {

            get
            {
                return (_driver != null) && (_driver.Connected)
                    ? _driver.QueueSize.ToString()
                    : String.Empty;
            }
        }

        public bool DisconnectButtonVisible
        {
            get
            {
                if (IsConnecting)
                {
                    return false;
                }

                if (_driver == null || _pageDriver == null)
                {
                    return false; // page is not yet initialized
                }

                if (!IsDriverInstalled(_pageDriver))
                {
                    return false; // driver not installed
                }

                if (_driver.DriverType == _pageDriver)
                {
                    // same driver, show button if connected
                    return _driver.State.HasFlag(DVBTDriverStateEnum.Connected);
                }
                else
                {
                    // different driver
                    return false;
                }
            }
        }

        private bool IsDriverInstalled(AppDriverTypeEnum appDriverType)
        {
            if (_driver == null)
            {
                return false;
            }

            if (appDriverType == AppDriverTypeEnum.DVBT)
            {
                return DvbtDriverInstalled.HasValue && DvbtDriverInstalled.Value;
            }

            if ((appDriverType == AppDriverTypeEnum.FM) || (appDriverType == AppDriverTypeEnum.DAB))
            {
                return RtlsdrDriverInstalled.HasValue && RtlsdrDriverInstalled.Value;
            }

            return false;
        }

        public bool GainButtonVisible
        {
            get
            {
                if (_driver == null || _pageDriver == null)
                {
                    return false; // page is not yet initialized
                }

                if (!IsDriverInstalled(_pageDriver))
                {
                    return false; // driver not installed
                }

                if (!  (_driver.DriverType == AppDriverTypeEnum.DAB ||
                        _driver.DriverType == AppDriverTypeEnum.FM)
                    )
                {
                    return false; // gain is supported for RTLSDR driver
                }

                if (_driver.DriverType == _pageDriver)
                {
                    // same driver, show if connected
                    if (_driver.Connected)
                    {
                        _loggingService.Info($"GainButtonVisible: driver is connected, show gain button");
                    }
                    return _driver.Connected;
                }

                return false; // different driver, do not show gain button
            }
        }

        public bool ConnectButtonVisible
        {
            get
            {
                if (IsConnecting)
                {
                    return false;
                }

                if (_driver == null || _pageDriver == null)
                {
                    return false; // page is not yet initialized
                }

                if (!IsDriverInstalled(_pageDriver))
                {
                    return false; // driver not installed
                }

                if (_driver.DriverType == _pageDriver)
                {
                    // same driver, show connect button if not connected

                    return _driver.State is DVBTDriverStateEnum.Disconnected
                        or DVBTDriverStateEnum.Unknown;
                }
                else
                {
                    // different driver
                    return true;// show connect button to allow user to switch driver
                }
            }
        }

        public bool InstallDriverButtonVisible
        {
            get
            {
                if (_pageDriver == null)
                {
                    return false; // page is not yet initialized
                }

                return !IsDriverInstalled(_pageDriver);
            }
        }

        public string Bitrate
        {
            get
            {
                if (_driverStat == null)
                {
                    return String.Empty;
                }

                return _driverStat.BitRate;
            }
        }

        public string GainTitle
        {
            get
            {
                switch (_configuration?.Gain)
                {
                    case GainEnum.Auto:
                        if (_configuration == null)
                        {
                            return "SW Auto".Translated();
                        }
                        else
                        {
                            return $"{"SW Auto".Translated()} ({(_configuration.GainValue / 10).ToString("N1")} {"dB".Translated()})";
                        }
                    case GainEnum.Manual:
                        if (_configuration == null)
                        {
                            return "Manual".Translated();
                        }
                        else
                        {
                            return $"{"Manual".Translated()} ({(_configuration.GainValue / 10).ToString("N1")} {"dB".Translated()})";
                        }

                    case GainEnum.HW:
                        return "HW".Translated();
                    default:
                        return "-";
                }
            }
        }
    }
}

