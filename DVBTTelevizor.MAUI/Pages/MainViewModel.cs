using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;
using LibVLCSharp.Shared;
using LoggerService;
using MPEGTS;
using Newtonsoft.Json;
using Plugin.InAppBilling;
using RTLSDR.Common;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Data;
using System.Reflection.Metadata.Ecma335;
using System.Threading;
using System.Windows.Input;

namespace DVBTTelevizor.MAUI
{
    public class MainViewModel : BaseViewModel
    {
        private const int WaitForTimeoutSeconds = 8;

        private static SemaphoreSlim _semaphoreSlim = new SemaphoreSlim(1, 1);

        public ObservableCollection<Channel> Channels { get; set; } = new ObservableCollection<Channel>();

        public Size PlayingChannelAspect { get; set; } = new Size(-1, -1);

        public DBStorage DB { get; set; }

        public bool IsRecording { get; set; } = false;

        private IDriverConnector? _driver = null;

        private SledovaniTV.SledovaniTV? _iptv;

        private PlayingStateEnum _playingState = PlayingStateEnum.Stopped;
        private readonly ListViewSelector? _listViewSelector = null;
        private bool? _EPGDetailVisibleLastValue = null;

        private bool _EPGDetailEnabled = true;
        private bool _EPGDetailFocused = false;

        private Channel _playingChannel;
        private Channel _recordingChannel;
        private bool _scanningEPG = false;

        private bool _refreshing = false;
        private bool? _anyChannelExist = null;
        private bool _refreshed = false;

        private bool _doNotAutomaticallyShowEPGDetail = false;

        private bool? _videoStackLayoutvisible = null;

        public bool SledovaniTVRefreshed { get; set; } = false;

        private ImgCache _imgCache;

        private readonly BackgroundWorker _recordingBackgroundWorker = new BackgroundWorker();

        public ICommand CommandPlay { get; set; }
        public ICommand CommandTune { get; set; }
        public ICommand CommandSettings { get; set; }
        public ICommand CommandAbout { get; set; }
        public ICommand CommandCloseMenu { get; set; }
        public ICommand CommandDriverState { get; set; }
        public ICommand CommandShowMenu { get; set; }
        public ICommand CommandInstallDriver { get; set; }
        public ICommand CommandQuit { get; set; }
        public ICommand RefreshCommand { get; set; }
        public Command CommandScanEPG { get; set; }

        private bool? _dvbtDriverInstalled = null;
        private bool? _rtlsdrDriverInstalled = null;
        public bool MainLayoutVisible { get; set; } = true;

        protected bool _scanning = false;
        public bool Scanning
        {
            get
            {
                return _scanning;
            }
        }


        public MainViewModel(ILoggingService loggingService, IDriverConnector driver, ITVConfiguration tvConfiguration, IPublicDirectoryProvider publicDirectoryProvider)
            :base(loggingService,driver, tvConfiguration, publicDirectoryProvider)
        {
            _driver = driver;
            _imgCache = new ImgCache(loggingService, publicDirectoryProvider);

            DB = new DBStorage(publicDirectoryProvider, loggingService);
            DB.Initialize();

            MigrateDB();

            _listViewSelector = new ListViewSelector(new ObservableCollection<IListViewSelector>(Channels.Cast<IListViewSelector>()));
            _listViewSelector.OnItemChanged += delegate
            {
                if (_configuration != null && SelectedChannel != null)
                {
                    _configuration.LastSelectedChannelUniqueIdentifier = SelectedChannel.UniqueIdentifier;
                }
            };

            SubscribeMessages();

            InitCommands();

            Task.Run(async () =>
            {
                await CheckPendingPurchasesAsync();
            });

            _recordingBackgroundWorker.DoWork += _recordingBackgroundWorker_DoWork;

            BackgroundCommandWorker.RunInBackground(CommandScanEPG, 10, 6);
        }

        private void MigrateDB()
        {
            _loggingService.Info($"MigrateDB");

            try
            {

                var dbChannels = DB.GetChannels();
                var configChannels = _configuration.GetChannels();

                if (configChannels.Count > 0 && dbChannels.Count == 0)
                {
                    _loggingService.Info("Migrating channels from configuration to DB");

                    DB.UpdateChannels(configChannels);

                    _configuration.ClearChannels();

                    WeakReferenceMessenger.Default.Send(new ChannelsChangedMessage(String.Empty));
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "MigrateDB failed");
            }
        }

        private void InitCommands()
        {
            CommandTune = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new ShowTuneMessage(String.Empty));
            });

            CommandQuit = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new QuitAppMessage(String.Empty));
            });

            CommandAbout = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new ShowAboutMessage(String.Empty));
            });

            CommandShowMenu = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new ShowMenuMessage(String.Empty));
            });

            CommandInstallDriver = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new InstallDriverMessage(String.Empty));
            });

            CommandDriverState = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new ShowDriverStateMessage(String.Empty));
            });

            CommandShowMenu = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new ShowMenuMessage(String.Empty));
            });

            CommandScanEPG = new Command(() =>
            {
                Task.Run(async () =>
                {
                    await RefreshOnlineEPGEvents();
                    await RefreshEPG();
                });
            });

            RefreshCommand = new Command(() =>
            {
                Task.Run(async () =>
                {
                    await RefreshChannels();
                });
            });
        }

        public bool? DvbtDriverInstalled
        {
            get => _dvbtDriverInstalled;
            set
            {
                _dvbtDriverInstalled = value;
                NotifyChange();
            }
        }
        public bool? RtlsdrDriverInstalled
        {
            get => _rtlsdrDriverInstalled;
            set
            {
                _rtlsdrDriverInstalled = value;
                NotifyChange();
            }
        }

        private void SubscribeMessages()
        {
            WeakReferenceMessenger.Default.Register<CheckDriversResultMessage>(this, (r, m) =>
            {
                DvbtDriverInstalled = m.Value.DVBT;
                RtlsdrDriverInstalled = m.Value.RTLSDR;
            });

            WeakReferenceMessenger.Default.Register<DriverChangedMessage>(this, (r, m) =>
            {
                _driver = m.Value;

                NotifyChange();
            });

            WeakReferenceMessenger.Default.Register<DriverHasBeenConnectedMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await ConnectDriver(m.Value);
                });
            });

            WeakReferenceMessenger.Default.Register<DVBTDriverConnectionFailedMessage>(this, (r, m) =>
            {
                ConnectDriverFailed(m.Value);
            });

            WeakReferenceMessenger.Default.Register<DVBTDriverNotInstalledMessage>(this, (r, m) =>
            {
                DriverNotInstalled();
            });

            WeakReferenceMessenger.Default.Register<RTLSDRDriverNotInstalledMessage>(this, (r, m) =>
            {
                DriverNotInstalled();
            });

            WeakReferenceMessenger.Default.Register<DisConnectMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await DisconnectDriver();
                });
            });

            WeakReferenceMessenger.Default.Register<ChannelsChangedMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await RefreshChannels();
                });
            });

            WeakReferenceMessenger.Default.Register<ClearCacheMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await ClearCache();
                });
            });

            WeakReferenceMessenger.Default.Register<UnPairSledovaniTVMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await SledovaniTVUnPair();
                });
            });

            WeakReferenceMessenger.Default.Register<PairSledovaniTVMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await SledovaniTVPair();
                });
            });

            WeakReferenceMessenger.Default.Register<SledovaniTVConnectMessage>(this, (r, m) =>
            {
                SledovaniTVRefreshed = false;
                Task.Run(async () =>
                {
                    await SledovaniTVRefresh();
                });
            });
        }

        private async Task SledovaniTVPair()
        {
            _loggingService.Info("SledovaniTVPair");

            try
            {
                if (_iptv == null)
                {
                    return;
                }

                _iptv.SetCredentials(_configuration.SledovaniTVUserName, _configuration.SledovaniTVPassword, _configuration.SledovaniTVPIN);

                _iptv.LastErrorDescription = String.Empty;

                await _iptv.Pair();

                _configuration.SledovaniTVDeviceID = _iptv.Connection.deviceId;
                _configuration.SledovaniTVDevicePassword = _iptv.Connection.password;

                if (_iptv.Status == SledovaniTV.StatusEnum.Paired)
                {
                    await _iptv.Login();

                    if (_iptv.Status != SledovaniTV.StatusEnum.Logged)
                    {
                        if (!string.IsNullOrWhiteSpace(_iptv.LastErrorDescription))
                        {
                            var msg = "Login failed".Translated();
                            WeakReferenceMessenger.Default.Send(new ToastMessage($"msg: {_iptv.LastErrorDescription}"));
                        }
                    }
                } else
                {
                    if (!string.IsNullOrWhiteSpace(_iptv.LastErrorDescription))
                    {
                        var msg = "Pairing failed".Translated();
                        WeakReferenceMessenger.Default.Send(new ToastMessage($"{msg}. {_iptv.LastErrorDescription}"));
                    }
                }

                SledovaniTVRefreshed = false;
                await SledovaniTVRefresh();


                WeakReferenceMessenger.Default.Send(new SledovaniTVStateChangedMessage(_iptv));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private async Task SledovaniTVUnPair()
        {
            _loggingService.Info("SledovaniTVUnPair");

            try
            {
                if (_iptv == null)
                {
                    return;
                }
                _iptv.SetCredentials(_configuration.SledovaniTVUserName, _configuration.SledovaniTVPassword, _configuration.SledovaniTVPIN);
                _iptv.SetDeviceCredential(String.Empty, String.Empty);
                _configuration.SledovaniTVDeviceID = String.Empty;
                _configuration.SledovaniTVDevicePassword = String.Empty;

                await _iptv.Login(); // will set Emtpy credentials status

                WeakReferenceMessenger.Default.Send(new SledovaniTVStateChangedMessage(_iptv));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        public async Task ClearCache()
        {
            _loggingService.Debug($"ClearCache");

            try
            {
                DB.ClearAllChannelPIDs();
                DB.ClearAllChannelEITs();

                _loggingService.Debug($"Cache cleared");

                WeakReferenceMessenger.Default.Send(new ToastMessage($"EPG and channel cache cleared".Translated()));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
            finally
            {
                await RefreshOnlineEPGEvents();
                await RefreshEPG();
            }
        }

        public async Task<EPGCurrentEvent> GetChannelEPG(Channel channel)
        {
            if (channel == null)
                return null;

            try
            {
                if (DB != null)
                {
                    var currEv = DB.GetCurrentAndNextEvents(DateTime.Now, channel.UniqueIdentifier);
                    if (currEv != null && currEv.ContainsKey(channel.UniqueIdentifier))
                    {
                        channel.SetCurrentEvent(currEv[channel.UniqueIdentifier]);
                        channel.NotifyChanges();
                        return currEv[channel.UniqueIdentifier];
                    }
                }

                return null;
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "GetChannelEPG error");

                return null;
            }
        }

        public async Task ScanEPG(Channel? channel, bool showIfFound, bool silent, int msRunTimeOut = 5000, int msScanTimeOut = 5000)
        {
            _loggingService.Debug($"ScanEPG {channel?.Name}");

            if (channel == null)
            {
                channel = SelectedChannel;
                if (channel == null)
                    return;
            }

            _loggingService.Debug($"Scanning EPG for channel {channel}");

            if (channel.ChannelType == ChannelTypeEnum.SledovaniTV)
            {
                return;
            }

            if ((_playingChannel != null) && (_playingChannel != channel))
            {
                if (!silent)
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage($"Cannot scan EPG (playing in progress)".Translated()));
                }
                return;
            }

            if ((_recordingChannel != null) && (_recordingChannel != channel))
            {
                if (!silent)
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage($"Cannot scan EPG (recording in progress)".Translated()));
                }
                return;
            }

            if ((_driver != null) && (!_driver.Connected) && (!silent))
            {
                WeakReferenceMessenger.Default.Send(new ToastMessage($"Cannot scan EPG (device not connected)".Translated()));
                return;
            }

            try
            {
                await Task.Run(async () =>
                {
                    await ScanEPGInternal(channel, showIfFound, silent, msRunTimeOut, msScanTimeOut);
                });
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, $"EPG scan failed");

                if (!silent)
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage($"EPG scan failed".Translated()));
                }
            }
        }

        private async Task<EITScanResult> ScanDVBT(int msTimeout = 2000)
        {
            if (_driver == null)
            {
                return new EITScanResult() { OK = false };
            }

            _loggingService.Debug($"[EIT] Scanning freq {_driver.LastTunedFreq}");

            if (Scanning)
            {
                _loggingService.Debug($"[EIT] Scanning already running");

                return new EITScanResult()
                {
                    OK = false
                };
            }

            try
            {
                _scanning = true;

                var scanRes = await _driver.ScanEPG(msTimeout);

                _loggingService.Debug($"[EIT] scanned result: {scanRes.OK}");

                if (!scanRes.OK)
                {
                    _loggingService.Debug($"[EIT] scanning failed");
                    return scanRes;
                }

                var modifiedMapPIDs = new Dictionary<string, object>();

                if (scanRes.CurrentEvents != null)
                {
                    // adding current events with negative ID
                    foreach (var ev in scanRes.CurrentEvents)
                    {
                        // find online channel by key
                        var channel = Channels?.FirstOrDefault(c => (c.Frequency == _driver.LastTunedFreq) && (c.ProgramMapPID == ev.Key));

                        if (channel == null)
                        {
                            _loggingService.Debug($"[EIT] Channel not found for freq {_driver.LastTunedFreq} and programMapPID {ev.Key}");
                            continue;
                        }

                        DB?.InsertEvent(channel.UniqueIdentifier, ev.Value);
                    }
                }

                if (scanRes.ScheduledEvents != null)
                {
                    // adding scheduled events
                    foreach (var sev in scanRes.ScheduledEvents)
                    {
                        // find online channel by key
                        var channel = Channels?.FirstOrDefault(c => (c.Frequency == _driver.LastTunedFreq) && (c.ProgramMapPID == sev.Key));

                        if (channel == null)
                        {
                            _loggingService.Debug($"[EIT] Channel not found for freq {_driver.LastTunedFreq} and programMapPID {sev.Key}");
                            continue;
                        }

                        foreach (var ev in sev.Value)
                        {
                            DB?.InsertEvent(channel.UniqueIdentifier, ev);
                        }
                    }
                }

                return new EITScanResult()
                {
                    OK = true
                };
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);

                return new EITScanResult()
                {
                    OK = false
                };
            }
            finally
            {
                _scanning = false;
            }
        }

        private async Task ScanEPGInternal(Channel channel, bool showIfFound, bool silent, int msRunTimeOut = 5000, int msScanTimeOut = 5000)
        {
            _loggingService.Info("ScanEPGInternal");

            if ((_driver == null) || _scanningEPG)
            {
                return;
            }

            try
            {
                _scanningEPG = true;

                if (!silent)
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage($"Scanning EPG ....".Translated()));
                }

                await Task.Delay(msRunTimeOut);

                var justPlaying = ((_playingChannel == channel || _recordingChannel == channel));

                if (!justPlaying)
                {
                    var tuned = await _driver.TuneEnhanced(channel.Frequency, channel.Bandwdith, (int)channel.ChannelType, false);

                    if (tuned.Result != DVBTDriverSearchProgramResultEnum.OK)
                    {
                        if (!silent)
                        {
                            WeakReferenceMessenger.Default.Send(new ToastMessage($"Scanning EPG failed".Translated()));
                        }
                        return;
                    }
                }

                var res = await ScanDVBT(msScanTimeOut);

                if (!justPlaying)
                {
                    await _driver.Stop();
                }

                var msg = String.Empty;

                if (!res.OK)
                {
                    msg += "EPG scan failed".Translated();
                }
                else
                {
                    msg += $"EPG scan completed".Translated();

                    await RefreshEPG();

                    if (showIfFound)
                    {
                        var ev = await GetChannelEPG(channel);
                        if (ev != null)
                        {
                            await ShowActualPlayingMessage(new PlayStreamInfo
                            {
                                Channel = channel,
                                CurrentEvent = ev,
                                ShortInfoWithoutChannelName = true
                            });
                        }
                    }
                }

                if (!string.IsNullOrEmpty(msg))
                {
                    if (!silent)
                    {
                        WeakReferenceMessenger.Default.Send(new ToastMessage(msg));
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
            finally
            {
                _scanningEPG = false;
            }
        }

        private async Task RefreshOnlineEPGEvents()
        {
            if (_configuration.SledovaniTVEnabled && IPTV != null)
            {
                //var epg = await IPTV.GetActualEPG();

                var iptvEvents = await IPTV.GetEPG();   // default = 180 min

                if (iptvEvents != null && iptvEvents.Count > 0)
                {
                    await DB?.AddOnlineEvents(iptvEvents, Channels);
                }
            }
        }

        private async Task RefreshEPG()
        {
            _loggingService.Debug($"RefreshEPG");

            try
            {
                IsRefreshing = true;

                await _semaphoreSlim.WaitAsync();

                var ev = DB.GetCurrentAndNextEvents();

                foreach (var channel in Channels)
                {
                    if (ev.ContainsKey(channel.UniqueIdentifier))
                    {
                        channel.ClearEPG();
                        channel.SetCurrentEvent(ev[channel.UniqueIdentifier]);
                        channel.NotifyChanges();
                    }
                }

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Refreshing EPG failed");
            }
            finally
            {
                _semaphoreSlim.Release();

                NotifyChannelChange();
                NotifyEPGDetailVisibilityChange();

                IsRefreshing = false;
            }
        }

        public async Task SledovaniTVRefresh()
        {
            _loggingService.Info("SledovaniTVRefresh");

            try
            {
                if (!SledovaniTVRefreshed && _configuration.SledovaniTVEnabled)
                {
                    _iptv = new SledovaniTV.SledovaniTV(_loggingService);

                    _iptv.SetCredentials(_configuration.SledovaniTVUserName, _configuration.SledovaniTVPassword, _configuration.SledovaniTVPIN);
                    _iptv.SetDeviceCredential(_configuration.SledovaniTVDeviceID, _configuration.SledovaniTVDevicePassword);

                    await _iptv.Login();

                    if (_iptv.Status == SledovaniTV.StatusEnum.Logged)
                    {
                        await SledovaniTVReloadChannels();
                    }

                    SledovaniTVRefreshed = true;

                    WeakReferenceMessenger.Default.Send(new SledovaniTVStateChangedMessage(_iptv));
                }

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        public async Task SledovaniTVReloadChannels()
        {
            _loggingService.Info("SledovaniTVReloadChannels");

            try
            {
                if (IPTV == null)
                {
                    return;
                }

                var iptvChannels = await IPTV.GetChannels(_configuration.SledovaniTVResolution);
                var channels = DB?.GetChannels();

                var countImported = 0;
                var countUpdated = 0;

                foreach (var iptvChannel in iptvChannels)
                {
                    var found = false;

                    // searching for online channel with the same id
                    foreach (var channel in channels)
                    {
                        if ((channel.ChannelType == ChannelTypeEnum.SledovaniTV) && (channel.ChannelId == iptvChannel.ChannelId))
                        {
                            // update
                            found = true;

                            channel.Url = iptvChannel.Url;
                            channel.IconUrl = iptvChannel.IconUrl;
                            channel.Name = iptvChannel.Name;
                            channel.ProviderName = "SledovaniTV";

                            countUpdated++;

                            break;
                        }
                    }

                    if (!found)
                    {
                        // create
                        var num = TuningProgressPageViewModel.GetNextFreeChannelNumber(channels);
                        var ch = new Channel()
                        {
                            Number = num,
                            ChannelId = iptvChannel.ChannelId,
                            Url = iptvChannel.Url,
                            IconUrl = iptvChannel.IconUrl,
                            Name = iptvChannel.Name,
                            ProviderName = "SledovaniTV",
                            Type = iptvChannel.Type,
                            ChannelType = ChannelTypeEnum.SledovaniTV
                        };

                        channels.Add(ch);
                        countImported++;
                    }
                }

                DB?.UpdateChannels(channels);

                WeakReferenceMessenger.Default.Send(new ChannelsChangedMessage(String.Empty));
                WeakReferenceMessenger.Default.Send(new ToastMessage("SledovaniTV: " + "{0} channels updated, {1} added".Translated(countUpdated.ToString(), countImported.ToString())));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        public async Task<bool> AddDABSlideToCache(Channel ch, DABSlide Slide)
        {
            if (_imgCache == null)
            {
                return false;
            }

            return await _imgCache.DownloadDABSlide(ch, Slide);
        }

        public async Task RefreshChannels()
        {
            _loggingService.Debug($"Refreshing channels");

            string? uniqueIdentifier = null;
            Channel? firstChannel = null;
            Channel? lastChannel = null;
            Channel? channelToSelect = null;

            try
            {
                IsRefreshing = true;

                if (SelectedChannel != null)
                {
                    uniqueIdentifier = SelectedChannel.UniqueIdentifier;
                    SelectedChannel = null;
                }

                await _semaphoreSlim.WaitAsync();

                var channels = DB?.GetChannels();

                await SledovaniTVRefresh();

                await _imgCache.DownloadChannelsIcons(channels);

                _anyChannelExist = channels.Count > 0;

                //_loggingService.Debug($"Clearing channels");

                var channelsToAdd = new ObservableCollection<Channel>();

                List<string> filteredChannels = new List<string>();
                if (!string.IsNullOrWhiteSpace(_configuration.FilteredMultiplexes))
                {
                    foreach (var f in _configuration.FilteredMultiplexes.Split(";"))
                    {
                        filteredChannels.Add(f);
                    }
                }

                foreach (var channel in channels)
                {
                    // apply filter:
                    if (_configuration.ShowOnlyFavouriteChannels && !channel.Favourite)
                        continue;

                    if (!_configuration.ShowTVChannels && channel.ServiceType == DVBTDriverServiceType.TV)
                        continue;

                    if (!_configuration.ShowRadioChannels && channel.ServiceType == DVBTDriverServiceType.Radio)
                        continue;

                    if (!_configuration.ShowOtherChannels && channel.ServiceType == DVBTDriverServiceType.Other)
                        continue;

                    if (!_configuration.ShowNonFreeChannels && channel.NonFree)
                        continue;

                    if (channel.ProviderName != null)
                    {
                        if (filteredChannels.Contains(channel.ProviderName.Replace(";", ":")))
                            continue;
                    }

                    var ch = channel.Clone();
                    ch.Selected = false;
                    ch.CacheFolder = _imgCache.CacheFolder;

                    if (firstChannel == null)
                    {
                        firstChannel = ch;
                    }

                    if (uniqueIdentifier == ch.UniqueIdentifier)
                    {
                        channelToSelect = ch;
                    }

                    if (_configuration.LastSelectedChannelUniqueIdentifier == ch.UniqueIdentifier)
                    {
                        lastChannel = ch;
                    }

                    _loggingService.Debug($"Adding channel {ch.Name}");

                    channelsToAdd.Add(ch);
                }

                if (channelToSelect == null)
                {
                    if (lastChannel != null)
                    {
                        channelToSelect = lastChannel;
                    } else if (firstChannel != null)
                    {
                        channelToSelect = firstChannel;
                    }
                }

                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    //Channels.Clear();
                    Channels = channelsToAdd;
                    _listViewSelector?.SetItems(new ObservableCollection<IListViewSelector>(Channels.Cast<IListViewSelector>()));

                    SelectedChannel = channelToSelect;

                    NotifyEPGDetailVisibilityChange();

                    IsRefreshing = false;
                    Refreshed = true;

                    NotifyChannelChange();
                    NotifyChange();
                });

                _loggingService.Debug($"Channels refreshed");
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Refreshing channels failed");
            }
            finally
            {
                _semaphoreSlim.Release();

                WeakReferenceMessenger.Default.Send(new SelectedChannelChangedMessage(channelToSelect));

            }
        }

        public async Task SelectFirstChannel()
        {
            _loggingService.Info($"Selecting first channel");

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                _listViewSelector?.SelectFirstItem();
                NotifyChannelChange();
            });
        }

        public async Task SelectLastChannel()
        {
            _loggingService.Info($"Selecting last channel");

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                _listViewSelector?.SelectLastItem();
                NotifyChannelChange();
            });
        }

        public async Task<Channel?> SelectChannelByNumber(string num)
        {
            _loggingService.Info($"SelectChannelByNumber {num}");

            return await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                var ch  = _listViewSelector?.SelectItemByNumber(num) as Channel;
                NotifyChannelChange();
                return ch;
            });
        }

        public void SelectNextChannel(bool jump = false)
        {
            _loggingService.Info($"Selecting next channel");

            for (var i = 0; i < (jump ? 10 : 1); i++)
            {
                _listViewSelector?.SelectNextItem();
            }
            NotifyChannelChange();

            _loggingService.Info($"... selected");
        }

        public void SelectPreiousChannel(bool jump = false)
        {
            _loggingService.Info($"Selecting previous channel");

            for (var i = 0; i < (jump ? 10 : 1); i++)
            {
                _listViewSelector?.SelectPreviousItem();
            }
            NotifyChannelChange();
        }

        public Channel? GetChannelByUniqueidentifier(string uniqueidentifier)
        {
            _loggingService.Info($"Selecting channel by unique identifier {uniqueidentifier}");

            if (String.IsNullOrWhiteSpace(uniqueidentifier))
            {
                return null;
            }

            if (Channels.Count == 0)
            {
                return null;
            }

            foreach (var ch in Channels)
            {

                if (ch.UniqueIdentifier == uniqueidentifier)
                {
                    return ch;
                }
            }

            return null;
        }

        public async Task Import(string filename)
        {
            try
            {
                _loggingService.Info($"Importing channels from file");

                if (!File.Exists(filename))
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage("File {0} not found".Translated(filename)));
                    return;
                }

                var count = 0;

                foreach (var ch in
                    JsonConvert.DeserializeObject<ObservableCollection<Channel>>(File.ReadAllText(filename)))
                {
                    if (!ch.ChannelExists(Channels))
                    {
                        ch.Number = TuningProgressPageViewModel.GetNextFreeChannelNumber(Channels);
                        Channels.Add(ch);
                        count++;
                    }
                }

                DB?.UpdateChannels(Channels);

                await RefreshChannels();

                WeakReferenceMessenger.Default.Send(new ToastMessage("Imported channels count: {0}".Translated(count.ToString())));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Import failed");
                WeakReferenceMessenger.Default.Send(new ToastMessage("Import failed".Translated()));
            }
        }

        public bool EPGDetailFocused
        {
            get
            {
                return _EPGDetailFocused;
            }
            set
            {
                _EPGDetailFocused = value;

                NotifyEPGDetailVisibilityChange();
            }
        }

        public bool EPGDetailEnabled
        {
            get
            {
                return _EPGDetailEnabled;
            }
            set
            {
                _EPGDetailEnabled = value;

                NotifyEPGDetailVisibilityChange();
            }
        }

        public string EPGDetailGridLabelTextColor
        {
            get
            {
                if (EPGDetailFocused)
                {
                    return "White";
                } else
                {
                    return "#41b3ff";
                }
            }
        }

        public string EPGDetailGridLabelBackgroundColor
        {
            get
            {
                if (EPGDetailFocused)
                {
                    return "#007cd2";
                }
                else
                {
                    return "Transparent";
                }
            }
        }

        private void NotifyEPGDetailVisibilityChange()
        {
            OnPropertyChanged(nameof(EPGDetailVisible));
            OnPropertyChanged(nameof(EPGDetailFocused));
            OnPropertyChanged(nameof(EPGDetailGridLabelTextColor));
            OnPropertyChanged(nameof(EPGDetailGridLabelBackgroundColor));

            if (!_EPGDetailVisibleLastValue.HasValue || _EPGDetailVisibleLastValue.Value != EPGDetailVisible)
            {
                _EPGDetailVisibleLastValue = EPGDetailVisible;
                WeakReferenceMessenger.Default.Send(new RefreshGUIMessage(String.Empty));
            }
        }

        public bool EPGDetailVisible
        {
            get
            {
                return
                    EPGDetailEnabled &&
                    SelectedChannel != null &&
                    SelectedChannel.CurrentEventItem != null;

            }
        }

        public bool TuneChannelsButtonVisible
        {
            get
            {
                if (NotRefreshed || (!AnyChannelExist.HasValue) || (AnyChannelExist.Value))
                {
                    return false;
                }

                return (DvbtDriverInstalled.HasValue && DvbtDriverInstalled.Value)
                        ||
                        (RtlsdrDriverInstalled.HasValue && RtlsdrDriverInstalled.Value);
            }
        }

        public bool FilterButtonButtonVisible
        {
            get
            {
                if (NotRefreshed ||
                   (!AnyChannelExist.HasValue) ||
                   (!AnyChannelExist.Value) ||
                   Channels.Count>0)
                {
                    return false;
                }

                return (DvbtDriverInstalled.HasValue && DvbtDriverInstalled.Value)
                        ||
                        (RtlsdrDriverInstalled.HasValue && RtlsdrDriverInstalled.Value);
            }
        }

        public bool DriveImageVisible
        {
            get
            {
                if (Channels.Count > 0)
                {
                    return false;
                }

                return (DvbtDriverInstalled.HasValue &&
                        RtlsdrDriverInstalled.HasValue &&
                        !DvbtDriverInstalled.Value &&
                        !RtlsdrDriverInstalled.Value);
            }
        }

        public bool InstallDVBTDriverButtonVisible
        {
            get
            {
                if (NotRefreshed || (Channels.Count > 0))
                {
                    return false;
                }

                return (DvbtDriverInstalled.HasValue && !DvbtDriverInstalled.Value);
            }
        }

        public bool InstallFMDABDriverButtonVisible
        {
            get
            {
                if (NotRefreshed || (Channels.Count > 0))
                {
                    return false;
                }

                return _rtlsdrDriverInstalled.HasValue && !_rtlsdrDriverInstalled.Value;
            }
        }


        public void UpdateDriverState()
        {
            NotifyChange();

            WeakReferenceMessenger.Default.Send(new DriverChangedMessage(_driver));
        }

        public async Task ShowActualPlayingMessage(PlayStreamInfo playStreamInfo = null)
        {
            if (playStreamInfo == null ||
                playStreamInfo.Channel == null)
            {
                if (SelectedChannel == null)
                    return;

                playStreamInfo = new PlayStreamInfo
                {
                    Channel = SelectedChannel
                };

                //playStreamInfo.CurrentEvent = await GetChannelEPG(SelectedChannel);
            }

            var msg = playStreamInfo.ShortInfoWithoutChannelName ? "" : " \u25B6 " + playStreamInfo.Channel.Name;

            EventItem ev = null;
            if (playStreamInfo.CurrentEvent != null && playStreamInfo.CurrentEvent.CurrentEventItem != null)
            {
                ev = playStreamInfo.CurrentEvent.CurrentEventItem;
            }
            if (ev == null && (SelectedChannel != null))
            {
                ev = SelectedChannel.CurrentEventItem;
            }

            if (ev != null)
            {
                if (msg != "")
                {
                    msg += " - ";
                }
                msg += $"{ev.EventName}";
            }

            // showing signal percents only for the first time
            if (playStreamInfo.SignalStrengthPercentage > 0)
            {
                msg += Environment.NewLine + "(signal {0}%)".Translated(playStreamInfo.SignalStrengthPercentage.ToString());
                playStreamInfo.SignalStrengthPercentage = 0;
            }

            WeakReferenceMessenger.Default.Send(new ToastMessage(msg));
        }

        public void SetVideoStackLayoutvisible(bool? value)
        {
            _videoStackLayoutvisible = value;

            OnPropertyChanged(nameof(VideoStackLayoutVisible));
            OnPropertyChanged(nameof(NoVideoStackLayoutVisible));
        }

        public bool VideoStackLayoutVisible
        {
            get
            {
                return !_videoStackLayoutvisible.HasValue ? false : _videoStackLayoutvisible.Value;
            }
        }

        public bool NoVideoStackLayoutVisible
        {
            get
            {
                return !_videoStackLayoutvisible.HasValue ? false : !_videoStackLayoutvisible.Value;
            }
        }

        public void NotifyChannelChange()
        {
            //_loggingService.Info($"NotifyChannelChange (Current channel: {SelectedChannel.UniqueIdentifier}, thread id:{Thread.CurrentThread.ManagedThreadId})");

            if (SelectedChannel?.CurrentEventItem != null &&
                _playingState != PlayingStateEnum.Playing &&
                !_doNotAutomaticallyShowEPGDetail)
            {
                EPGDetailEnabled = true;
            }

            OnPropertyChanged(nameof(SelectedChannel));
            OnPropertyChanged(nameof(NoVideoTitle));
            OnPropertyChanged(nameof(SelectedChannelEPGTitle));
            OnPropertyChanged(nameof(SelectedChannelEPGDescription));
            OnPropertyChanged(nameof(SelectedChannelEPGTimeStart));
            OnPropertyChanged(nameof(SelectedChannelEPGTimeFinish));
            OnPropertyChanged(nameof(SelectedChannelEPGProgress));
            OnPropertyChanged(nameof(EPGProgressBackgroundColor));
            OnPropertyChanged(nameof(RecordingLabel));
            OnPropertyChanged(nameof(ChannelsListViewVisible));
            OnPropertyChanged(nameof(TuneChannelsButtonVisible));
            OnPropertyChanged(nameof(FilterButtonButtonVisible));
            OnPropertyChanged(nameof(ChannelIcon));
            OnPropertyChanged(nameof(PlayingChannel));
            OnPropertyChanged(nameof(Channels));
        }

        public async Task DisconnectDriver()
        {
            _loggingService.Info("DisconnectDriver");

            try
            {
                if (_driver == null)
                {
                    return;
                }

                await _driver.Stop();

                // Start the disconnect on a background task so it doesn't block the UI thread
                var disconnectTask = Task.Run(async () =>
                {
                    await _driver.Disconnect();
                });

                // Give the driver a moment to set the DisConnecting state
                await Task.Delay(100);

                // Notify UI of Disconnecting state
                UpdateDriverState();

                // Wait for the disconnect to complete
                await disconnectTask;

                // Notify UI of Disconnected state
                UpdateDriverState();

                // wait up to 10 seconds for the driver to complete disconnection
                for (var sec = 1; sec <= WaitForTimeoutSeconds; sec++)
                {
                    if (!_driver.State.HasFlag(DVBTDriverStateEnum.Connected))
                    {
                        break;
                    }

                    await Task.Delay(1000);
                }

                // Final state update
                UpdateDriverState();
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }


        /// <summary>
        /// Called only from one single place -> on message DriverHasBeenConnectedMessage received
        /// </summary>
        /// <param name="config"></param>
        private async Task ConnectDriver(DVBTDriverConfiguration config)
        {
            _loggingService.Info("Connecting device: " + config.DeviceName);

            if (_driver == null)
            {
                return;
            }

            try
            {
                _driver.Configuration = config;
                _driver.PublicDirectory = _publicDirectory;

                var connectTask = Task.Run(async () =>
                {
                    _driver.Connect();
                });

                await connectTask;

                await Task.Delay(100);

                UpdateDriverState();

                // wait for the driver to complete connection
                for (var sec = 1; sec <= WaitForTimeoutSeconds; sec++)
                {
                    if (_driver.State.HasFlag(DVBTDriverStateEnum.Connected))
                    {
                        WeakReferenceMessenger.Default.Send(new ToastMessage("Device found: {0}".Translated(config.DeviceName)));
                        break;
                    }

                    await Task.Delay(1000);
                }

                if (!_driver.State.HasFlag(DVBTDriverStateEnum.Connected))
                {
                    _loggingService.Info($"Connection failed: {_driver.State}");
                    WeakReferenceMessenger.Default.Send(new ToastMessage("Connection failed: {0}".Translated(config.DeviceName)));
                }

                // Final state update
                UpdateDriverState();

            }
            catch(Exception ex)
            {
                _loggingService.Error(ex, "Connecting device failed");
            }
        }

        private void ConnectDriverFailed(string message)
        {
            _loggingService.Info($"Connection failed: {message}");

            WeakReferenceMessenger.Default.Send(new ToastMessage("Connection failed: {0}".Translated(message)));

            UpdateDriverState();
        }

        private void DriverNotInstalled()
        {
            _loggingService.Info($"Driver is not installed");

            WeakReferenceMessenger.Default.Send(new ToastMessage("Driver is not installed".Translated()));


            UpdateDriverState();
        }

        public PlayingStateEnum PlayingState
        {
            get
            {
                return _playingState;
            }
            set
            {
                _playingState = value;
            }
        }

        public string DriverIconImage
        {
            get
            {
                if (_driver == null)
                {
                    return "donglegray.png";
                }

                if (
                    (_driver.State.HasFlag(DVBTDriverStateEnum.Connecting)) ||
                    (_driver.State.HasFlag(DVBTDriverStateEnum.DisConnecting))
                    )
                {
                    return "donglepurple.png";
                }

                if (!IsDriverInstalled(_driver.DriverType))
                {
                    return "donglegray.png";
                }

                if (_driver.State.HasFlag(DVBTDriverStateEnum.Unknown))
                {
                    return "donglered.png";
                }

                if (_driver.State.HasFlag(DVBTDriverStateEnum.Connected))
                {
                    return "donglegreen.png";
                }



                if (_driver.State.HasFlag(DVBTDriverStateEnum.Disconnected))
                {
                    return "dongleorange.png";
                }

                return "dongleorange.png";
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


        public string TuneIconImage
        {
            get
            {
                return "tune.png";
            }
        }


        public string SettingsIconImage
        {
            get
            {
                return "settings.png";
            }
        }

        public string MenuIconImage
        {
            get
            {
                return "menu.png";
            }
        }

        public Channel? SelectedChannel
        {
            get
            {
                _semaphoreSlim.WaitAsync();
                try
                {
                    if (_listViewSelector?.GetSelectedItem() is Channel channel)
                    {
                        return channel;
                    }
                    return null;
                }
                finally
                {
                    _semaphoreSlim.Release();
                };
            }
            set
            {
                _semaphoreSlim.WaitAsync();
                try
                {
                    _listViewSelector?.SetSelectedItem(value);

                    NotifyChannelChange();
                }
                finally
                {
                    _semaphoreSlim.Release();
                };
            }
        }

        public Channel PlayingChannel
        {
            get { return _playingChannel; }
            set
            {
                _playingChannel = value;
            }
        }

        public string NoVideoTitle
        {
            get
            {
                if (PlayingChannel == null)
                {
                    if (SelectedChannel == null)
                        return null;

                    return SelectedChannel.Name;
                }
                else
                {
                    return PlayingChannel.Name;
                }
            }
        }

        public string SelectedChannelEPGTitle
        {
            get
            {
                if (SelectedChannel == null || SelectedChannel.CurrentEventItem == null)
                    return String.Empty;

                return SelectedChannel.CurrentEventItem.EventName;
            }
        }

        public string SelectedChannelEPGDescription
        {
            get
            {
                if (SelectedChannel == null || SelectedChannel.CurrentEventItem == null)
                    return String.Empty;

                return SelectedChannel.CurrentEventItem.Text;
            }
        }


        public string SelectedChannelEPGTimeStart
        {
            get
            {
                if (SelectedChannel == null || SelectedChannel.CurrentEventItem == null)
                    return String.Empty;

                if (SelectedChannel.PermanentCurrentEvent())
                {
                    return String.Empty;
                }

                return SelectedChannel.CurrentEventItem.EPGTimeStartDescription;
            }
        }

        public string SelectedChannelEPGTimeFinish
        {
            get
            {
                if (SelectedChannel == null || SelectedChannel.CurrentEventItem == null)
                    return String.Empty;

                if (SelectedChannel.PermanentCurrentEvent())
                {
                    return String.Empty;
                }

                return SelectedChannel.CurrentEventItem.EPGTimeFinishDescription;
            }
        }

        public double SelectedChannelEPGProgress
        {
            get
            {
                if (SelectedChannel == null || SelectedChannel.CurrentEventItem == null)
                    return 0;

                if (SelectedChannel.PermanentCurrentEvent())
                {
                    return 0;
                }

                return SelectedChannel.CurrentEventItem.Progress;
            }
        }

        public Color EPGProgressBackgroundColor
        {
            get
            {
                if (SelectedChannel == null || SelectedChannel.CurrentEventItem == null)
                    return Color.FromRgba(0, 0, 0, 255);

                return Color.FromRgba(255, 255, 255, 255);
            }
        }

        public string RecordingLabel
        {
            get
            {
                if (_recordingChannel == null || _playingState == PlayingStateEnum.Stopped)
                    return string.Empty;

                return "\u25CF";
            }
        }

        public string ChannelIcon
        {
            get
            {
                if (_playingChannel == null)
                {
                   if (SelectedChannel != null)
                   {
                       return SelectedChannel.Icon;
                   } else
                   {
                       return "other.png";
                    }
                }

                return _playingChannel.Icon;
            }
        }

        public Channel RecordingChannel
        {
            get
            {
                return _recordingChannel;
            }
            set
            {
                _recordingChannel = value;

                foreach (var ch in Channels)
                {
                    ch.Recording = false;
                }

                if (_recordingChannel != null)
                {
                    _recordingChannel.Recording = true;
                }

                OnPropertyChanged(nameof(RecordingLabel));
            }
        }

        public bool ChannelsListViewVisible
        {
            get
            {
                return Channels.Count > 0;
            }
        }

        public bool IsRefreshing
        {
            get
            {
                return _refreshing;
            }
            set
            {
                _refreshing = value;
                NotifyChange();
            }
        }

        private void NotifyChange()
        {
            Task.Run(async () =>
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    OnPropertyChanged(nameof(IsRefreshing));
                    OnPropertyChanged(nameof(Refreshed));
                    OnPropertyChanged(nameof(FilterButtonButtonVisible));
                    OnPropertyChanged(nameof(NotRefreshed));
                    OnPropertyChanged(nameof(TuneChannelsButtonVisible));
                    OnPropertyChanged(nameof(InstallDVBTDriverButtonVisible));
                    OnPropertyChanged(nameof(InstallFMDABDriverButtonVisible));
                    OnPropertyChanged(nameof(Channels));
                    OnPropertyChanged(nameof(DriverIconImage));
                    OnPropertyChanged(nameof(DriveImageVisible));
                });
            });
        }

        public bool Refreshed
        {
            get
            {
                 return _refreshed;
            }
            set
            {
                _refreshed = value;
                NotifyChange();
            }
        }

        public bool NotRefreshed
        {
            get
            {
                return !_refreshed;
            }
        }

        public async Task CheckPendingPurchasesAsync()
        {
            _loggingService.Info("CheckPendingPurchasesAsync");

            if (!CrossInAppBilling.IsSupported)
            {
                _loggingService.Error("Billing system is not supported on this device");
                return;
            }

            var billing = CrossInAppBilling.Current;

            try
            {
                var connected = await billing.ConnectAsync();
                if (!connected)
                {
                    _loggingService.Error("Connection to billing failed");
                    return;
                }

                var purchases = await billing.GetPurchasesAsync(ItemType.InAppPurchase);
                if (purchases == null)
                {
                    _loggingService.Info("No purchases");
                    return;
                }

                foreach (var p in purchases)
                {
                    if (p.State == PurchaseState.Purchased)
                    {
                        _loggingService.Info("Consuming");
                        await billing.ConsumePurchaseAsync(p.ProductId, p.PurchaseToken);
                    }
                    else if (p.State == PurchaseState.PaymentPending)
                    {
                        _loggingService.Info("Donation still pending");
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
            finally
            {
                await billing.DisconnectAsync();
            }
        }

        public bool StandingOnStart
        {
            get
            {
                try
                {
                    _semaphoreSlim.WaitAsync();

                    if (SelectedChannel == null)
                        return true;

                    foreach (var ch in Channels)
                    {
                        if (ch == SelectedChannel)
                            return true;

                        return false;
                    }

                    return true;
                }
                finally
                {
                    _semaphoreSlim.Release();
                }
                ;
            }
        }

        public bool StandingOnEnd
        {
            get
            {
                try
                {
                    _semaphoreSlim.WaitAsync();

                    var item = SelectedChannel;

                    if (item == null)
                        return true;

                    Channel lastChannel = null;
                    foreach (var ch in Channels)
                    {
                        lastChannel = ch;
                    }

                    if (lastChannel == item)
                        return true;

                    return false;

                }
                finally
                {
                    _semaphoreSlim.Release();
                }

            }
        }

        public bool DoNotAutomaticallyShowEPGDetail
        {
            get => _doNotAutomaticallyShowEPGDetail;
            set => _doNotAutomaticallyShowEPGDetail = value;
        }
        public bool? AnyChannelExist
        {
            get
            {
                return _anyChannelExist;
            }
        }

        public SledovaniTV.SledovaniTV? IPTV
        {
            get => _iptv;
        }

        public void SledovaniTVStartRecording()
        {
            _recordingBackgroundWorker.RunWorkerAsync();
        }

        private void _recordingBackgroundWorker_DoWork(object sender, DoWorkEventArgs e)
        {
            _loggingService.Info($"_recordingBackgroundWorker_DoWork started");

            if (_recordingChannel == null)
                return;

            var outputFileName = Path.Combine(Config.OutputDirectory, $"{_recordingChannel.Name} {DateTime.Now.ToString("yyyy-MM-dd--HH-mm-ss")}.ts");

            if (!Directory.Exists(Config.OutputDirectory))
            {
                System.IO.Directory.CreateDirectory(Config.OutputDirectory);
            }

            using (var libvlc = new LibVLC())
            using (var mediaPlayer = new MediaPlayer(libvlc))
            {
                var media = new Media(libvlc, _recordingChannel.Url, FromType.FromLocation);

                media.AddOption(":sout=#file{dst=" + outputFileName + "}");
                media.AddOption(":sout-keep");

                // Start recording
                mediaPlayer.Play(media);

                do
                {
                    System.Threading.Thread.Sleep(500);

                    //var freespaceGB = Convert.ToInt64(Config.UsableSpace / 1000000000);

                    //if (freespaceGB < 1)
                    //{
                    //    throw new Exception("Nedosatatek volného místa");
                    //}

                } while (_recordingChannel != null);

                mediaPlayer.Stop();
            }
        }
    }
}

