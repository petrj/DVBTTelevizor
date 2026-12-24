using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;
using LoggerService;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Maui;
using MPEGTS;
using Newtonsoft.Json;
using RTLSDR.Common;
using RTLSDR.DAB;
using RTLSDR.FM;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Linq.Expressions;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Input;
using static Microsoft.Maui.ApplicationModel.Permissions;

namespace DVBTTelevizor.MAUI
{
    public class TuningProgressPageViewModel : BaseViewModel
    {
        private static SemaphoreSlim _semaphoreSlimSelectedChannel = new SemaphoreSlim(1, 1);
        private static readonly object _channelUpdateLock = new object();

        public TuningSettings Settings { get; set; }
        public ICommand CommandDriver { get; set; }
        public ICommand CommandStart { get; set; }


        private int _actualTuningDVBTType = 0; // 0 .. DVBT, 1 .. DVBT2
        private long _actualTunningFreqKHz = 474000;

        private double _signalProgress = 0;
        private bool _signalSynced = false;
        private bool _signalLocked = false;
        private bool _signalCarrier = false;
        private long _signalSNR = 0;

        private bool _menuVisible = false;

        private double _signalStrengthProgress = 0;
        public ObservableCollection<Channel> Channels { get; set; } = new ObservableCollection<Channel>();
        private readonly Dictionary<long, int> _tunedMultiplexes = new Dictionary<long, int>();
        private int _tunedNewChannels = 0;

        private TuneStateEnum _tuneState = TuneStateEnum.Inactive;
        private readonly ListViewSelector? _listViewSelector = null;

        public event EventHandler? ChannelFound = null;

        private IDriverConnector? _driver = null;
        private DBStorage _dbStorage;

        private void SetupDriver(IDriverConnector driver)
        {
            _driver = driver;

            _driver.StatusChanged += TuningProgressPageViewModel_SignalChanged;
            _driver.OnServiceFound += Demodulator_OnServiceFound;
        }

        public TuningProgressPageViewModel(ILoggingService loggingService, IDriverConnector driver, ITVConfiguration tvConfiguration, IPublicDirectoryProvider publicDirectoryProvider, DBStorage dbStorage)
          : base(loggingService, driver, tvConfiguration, publicDirectoryProvider)
        {
            SetupDriver(driver);
            Settings = new TuningSettings(loggingService);
            _dbStorage = dbStorage;

            _listViewSelector = new ListViewSelector(new ObservableCollection<IListViewSelector>(Channels.Cast<IListViewSelector>()));

            WeakReferenceMessenger.Default.Register<DriverUpdateStatMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        UpdateDriverStat(m.Value);
                        await NotifyChange();
                    }
                    catch (Exception ex)
                    {
                        _loggingService.Error(ex);
                    }
                });
            });

            WeakReferenceMessenger.Default.Register<DriverChangedMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        SetupDriver(m.Value);
                        await NotifyChange();
                    }
                    catch (Exception ex)
                    {
                        _loggingService.Error(ex);
                    }
                });
            });

            CommandDriver = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new ShowTuningProgressDriverPageMessage(_driver.DriverType));
            });

            CommandStart = new Command(() =>
            {
                WeakReferenceMessenger.Default.Send(new StartTuneMessage(String.Empty));
            });
        }

        public IDriverConnector? Driver
        {
            get
            {
                return _driver;
            }
        }

        private void Demodulator_OnServiceFound(object? sender, EventArgs e)
        {
            _loggingService.Info($"Demodulator_OnServiceFound");

            if ((e is FMServiceFoundEventArgs fm))
            {
                if (Driver == null)
                {
                    return;
                }
                var sd = new MPEGTS.ServiceDescriptor()
                {
                    Free = true,
                    ServiceName = $"FM {Driver.LastTunedFreq / 1_000_000.0:0.#} MHz",
                    ServisType = (byte)(ServiceTypeEnum.FMRadioService),
                    ProgramNumber = Convert.ToInt32(Driver.LastTunedFreq/1000),
                    ProviderName = $"FM radio"
                };

                AddChannel(ChannelTypeEnum.FM, sd, Driver.LastTunedFreq, _driver == null ? 0 : _driver.LastTunedFreq, 0);
            }

            if ((e is DABServiceFoundEventArgs de) && (de.Service != null))
            {
                var sd = new MPEGTS.ServiceDescriptor()
                {
                    Free = true,
                    ServiceName = de.Service.ServiceName,
                    ServisType = (byte)(ServiceTypeEnum.DigitalRadioSoundService),
                    ProgramNumber = Convert.ToInt32(de.Service.ServiceNumber),
                    ProviderName = $"DAB radio"
                };

                AddChannel(ChannelTypeEnum.DAB, sd, de.Service.ServiceNumber, _driver == null ? 0 : _driver.LastTunedFreq, 0);
            }
        }

        private void UpdateDriverStat(DriverStat? stat)
        {
            if (stat == null)
            {
                return;
            }

            if (_driver == null || _driver.DriverType == TV.AppDriverTypeEnum.DVBT)
            {
                return; //  handled by TuningProgressPageViewModel_SignalChanged
            }

            _signalProgress = _driver.Synced ? 1 : 0;
            _signalSynced = _driver.Synced;

            _signalCarrier = _driver.Synced;
            _signalLocked = _driver.Synced;
            _signalSNR = 0;
        }

        private void TuningProgressPageViewModel_SignalChanged(object? sender, EventArgs e)
        {
            _loggingService.Info($"TuningProgressPageViewModel: TuningProgressPageViewModel_SignalChanged");

            if (e is DVBTDriverStatusChangedEventArgs se)
            {
                _signalProgress = se.Status.rfStrengthPercentage/100.0;
                _signalCarrier = se.Status.hasCarrier > 0;
                _signalLocked = se.Status.hasLock > 0;
                _signalSynced = se.Status.hasSync > 0;
                _signalSNR = se.Status.snr;

                NotifyChange();
            }
        }

        public void SelectFirstChannel()
        {
            _loggingService.Info($"Selecting first channel");

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var selectedChannel = _listViewSelector?.SelectFirstItem() as Channel;
                    selectedChannel?.NotifyChanges();
                    await NotifyChange();
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            });
        }

        public void DeselectAll()
        {
            _loggingService.Info($"DeselectAll");

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    _listViewSelector?.DeselectAll();
                    await NotifyChange();
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            });
        }

        public void SelectNextChannel()
        {
            _loggingService.Info($"Selecting next channel");

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var selectedChannel = _listViewSelector?.SelectNextItem() as Channel;
                    selectedChannel?.NotifyChanges();
                    await NotifyChange();
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            });
        }

        public void SelectPreviousChannel()
        {
            _loggingService.Info($"Selecting previous channel");

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    var selectedChannel = _listViewSelector?.SelectPreviousItem() as Channel;
                    selectedChannel?.NotifyChanges();
                    await NotifyChange();
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            });
        }

        public static string GetNextFreeChannelNumber(ObservableCollection<Channel> channels)
        {
            int num;
            int max = int.MinValue;
            var maxfound = false;
            foreach (var channel in channels)
            {
                if (int.TryParse(channel.Number, out num))
                {
                    if (num > max)
                    {
                        maxfound = true;
                        max = num;
                    }
                }
            }

            if (!maxfound)
            {
                return "1";
            }

            max++;

            return max.ToString();
        }

        public async Task DeleteChannel(Channel? channel)
        {
            try
            {
                if (channel == null)
                {
                    return;
                }

                var configChannels = _dbStorage?.GetChannels();

                if (configChannels == null)
                {
                    return;
                }

                Channel? configChannelToRemove = null;
                foreach (var ch in configChannels)
                {
                    if (ch.ProgramMapPID == channel.ProgramMapPID && ch.Frequency == channel.Frequency)
                    {
                        configChannelToRemove = ch;
                        break;
                    }
                }

                if (configChannelToRemove == null)
                {
                    return; // channel not found in the configuration?
                }

                _listViewSelector?.SelectNextItem();
                var itemToSelect = _listViewSelector.GetSelectedItem() as Channel;

                configChannels.Remove(configChannelToRemove);
                _dbStorage?.UpdateChannels(configChannels);

                Channels.Remove(channel);
                _listViewSelector?.SetItems(new ObservableCollection<IListViewSelector>(Channels.Cast<IListViewSelector>()));
                SelectedChannel = itemToSelect;

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
            finally
            {
                try
                {
                    await NotifyChange();
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            }
        }

        private async Task OnChannelFoundAsync(Channel channel)
        {
            _loggingService.Info("TuningProgressPageViewModel_ChannelFound");

            var channelAlreadyTuned = false;
            var channelAlreadySaved = false;
            Channel? selectedChannel = null;

            try
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    lock (_channelUpdateLock)
                    {
                        var configChannels = _dbStorage?.GetChannels();

                        // looking for the same channel
                        if (configChannels != null)
                        {
                            foreach (var configChannel in configChannels)
                            {
                                if (
                                    (configChannel.ChannelType == channel.ChannelType) &&
                                    (configChannel.ProgramMapPID == channel.ProgramMapPID) &&
                                    (configChannel.Frequency == channel.Frequency)
                                    )
                                {
                                    channelAlreadySaved = true;
                                    channel.Number = configChannel.Number;
                                    break;
                                }
                            }
                        }

                        // looking for the same channel in already tuned channels
                        foreach (var tunedChannel in Channels)
                        {
                            if (
                                (tunedChannel.ProgramMapPID == channel.ProgramMapPID) &&
                                (tunedChannel.Frequency == channel.Frequency)
                                )
                            {
                                channelAlreadyTuned = true;
                                channel.Number = tunedChannel.Number;
                                break;
                            }
                        }

                        // looking for the selected channel in configChannel which will be
                        foreach (var tunedChannel in Channels)
                        {
                            if (tunedChannel.Selected)
                            {
                                selectedChannel = tunedChannel;
                                break;
                            }
                        }

                        if (selectedChannel != null)
                        {
                            foreach (var cfgChannel in configChannels)
                            {
                                if (
                                (cfgChannel.ProgramMapPID == selectedChannel.ProgramMapPID) &&
                                (cfgChannel.Frequency == selectedChannel.Frequency)
                                )
                                {
                                    selectedChannel = cfgChannel;
                                    break;
                                }
                            }
                        }

                        // update multiplexes

                        if (channel.ProviderName != null)
                        {
                            if (!_tunedMultiplexes.ContainsKey(channel.Frequency))
                            {
                                _tunedMultiplexes.Add(channel.Frequency, 0);
                            }
                            _tunedMultiplexes[channel.Frequency]++;
                        }

                        if (!channelAlreadyTuned)
                        {
                            Channels.Add(channel);
                        }

                        if (!channelAlreadySaved)
                        {
                            _tunedNewChannels++;

                            channel.Number = GetNextFreeChannelNumber(configChannels);
                            channel.TuneFlag = "new".Translated();
                            configChannels.Add(channel.Clone());
                            _dbStorage?.UpdateChannels(configChannels);

                            _loggingService.Debug($"New channel {channel.Name} added to configuration with number {channel.Number} ({JsonConvert.SerializeObject(configChannels)})");
                        }

                        if (!channelAlreadyTuned || !channelAlreadySaved)
                        {
                            _listViewSelector?.SetItems(new ObservableCollection<IListViewSelector>(Channels.Cast<IListViewSelector>()));
                            SelectedChannel = selectedChannel;
                        }
                    }
                });
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
            finally
            {
                try
                {
                    await NotifyChange();

                    if (!channelAlreadyTuned || !channelAlreadySaved)
                    {
                        WeakReferenceMessenger.Default.Send(new ChannelHasBeenAddedMessage(null));
                    }
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            }

        }

        public void ResetTune(bool clearChannels, bool fromBeginning)
        {
            _loggingService.Info("RestartTune");

            if (clearChannels)
            {
                _loggingService.Info("Clearing channels");

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    try
                    {
                        _tunedMultiplexes.Clear();
                        _tunedNewChannels = 0;
                        Channels.Clear();
                    }
                    catch (Exception ex)
                    {
                        _loggingService.Error(ex);
                    }
                });
            }

            if (fromBeginning)
            {
                _actualTuningDVBTType = 0;
                if (!DVBTTuning)
                {
                    _actualTuningDVBTType = 1;
                }

                _actualTunningFreqKHz = Settings.FrequencyFromKHz;
            }

            if (Settings.TuningMode == TuneModeEnum.Frequency)
            {
                // load from configuration
                switch (Config.AppDriverType)
                {
                    case TV.AppDriverTypeEnum.FM:
                         _actualTunningFreqKHz = Config.FMFrequencyKHz >= AudioTools.FMMinFreq/1000 && Config.FMFrequencyKHz <= AudioTools.FMMaxFreq/1000 ? Config.FMFrequencyKHz : AudioTools.FMMinFreq/1000;
                        break;
                    case TV.AppDriverTypeEnum.DAB:
                        _actualTunningFreqKHz = Config.DABFrequencyKHz >= AudioTools.DABMinFreq/1000 && Config.DABFrequencyKHz <= AudioTools.DABMaxFreq/1000 ? Config.DABFrequencyKHz : AudioTools.DABMinFreq/1000;
                        break;
                    case AppDriverTypeEnum.DVBT:
                        _actualTunningFreqKHz = Config.FrequencyKHz >= Settings.DefaultFrequencyMinKHz && Config.FrequencyKHz <= Settings.DeviceFrequencyMaxKHz ? Config.FrequencyKHz : Settings.DefaultFrequencyMinKHz;
                        break;
                }
            }

            _signalSNR = 0;
            _signalCarrier = false;
            _signalLocked = false;
            _signalSynced = false;
            _signalProgress = 0;

            NotifyChange();
        }

        public async Task StartTune()
        {
            await Task.Run(async () =>
            {
                if (Settings.TuningMode == TuneModeEnum.Frequency)
                {
                    await ManualTune();
                }
                else
                {
                    await AutomaticTune();
                }
            });
        }

        private async Task ManualTune()
        {
            try
            {
                _loggingService.Info("Manual tuning started");

                if (!_driver.Connected)
                {
                    _tuneState = TuneStateEnum.Failed;
                    return;
                }

                _tuneState = TuneStateEnum.InProgress;

                await NotifyChange();

                do
                {
                    _loggingService.Info($"Tuning freq. {_actualTunningFreqKHz}");

                    await TuneFreq(_actualTunningFreqKHz * 1000, TuneBandWidthKHz * 1000, Settings.DVBT2 ? 1 : 0);

                    await NotifyChange();

                    await Task.Delay(3000);

                } while (State == TuneStateEnum.InProgress);

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
                State = TuneStateEnum.Failed;
            }
            finally
            {
                _loggingService.Info("Tuning finished");

                if (_tuneState == TuneStateEnum.Failed)
                {
                    WeakReferenceMessenger.Default.Send(new TuneFailedMessage(String.Empty));
                }

                NotifyChange();
            }

        }

        private async Task AutomaticTune()
        {
            try
            {
                _loggingService.Info("Automatic tuning started");

                _tuneState = TuneStateEnum.InProgress;

                //_savedChannels = await _channelService.LoadChannels();

                await NotifyChange();

                for (var dvbtTypeIndex = 0; dvbtTypeIndex <= 1; dvbtTypeIndex++)
                {
                    // DVBT using Connected, DAB/FM State, TODO: refactor to use State for all drivers
                    if (!(_driver.Connected || _driver.State.HasFlag(DVBTDriverStateEnum.Connected)))
                    {
                        _tuneState = TuneStateEnum.Failed;
                        return;
                    }

                    if (FMTuning || DABTuning)
                    {
                        if (dvbtTypeIndex > 0)
                            continue;
                    }
                    else
                    {
                        if (!DVBTTuning && dvbtTypeIndex == 0)
                            continue;
                        if (!DVBT2Tuning && dvbtTypeIndex == 1)
                            continue;
                        if (_actualTuningDVBTType > dvbtTypeIndex)
                        {
                            continue;
                        }
                    }
                    _actualTuningDVBTType = dvbtTypeIndex;

                    do
                    {
                        _loggingService.Info($"Tuning freq. {_actualTunningFreqKHz}");

                        await TuneFreq(_actualTunningFreqKHz * 1000, TuneBandWidthKHz * 1000, dvbtTypeIndex);

                        if (State != TuneStateEnum.InProgress)
                        {
                            return;
                        }

                        if (FrequencyToKHz != FrequencyFromKHz)
                        {
                            if (DABTuning)
                            {
                                // finding next channel
                                var found = false;
                                foreach (var dabFreq in AudioTools.DabFrequenciesHz)
                                {
                                    if (dabFreq.Value / 1000 > _actualTunningFreqKHz)
                                    {
                                        _actualTunningFreqKHz = dabFreq.Value / 1000;
                                        found = true;
                                        break;
                                    }
                                }

                                if (!found)
                                {
                                    break;
                                }
                            }
                            else
                            {
                                _actualTunningFreqKHz += TuneBandWidthKHz;
                            }
                        }
                        else
                        {
                            break;
                        }

                        await NotifyChange();

                    } while (_actualTunningFreqKHz <= FrequencyToKHz);

                    if (_actualTunningFreqKHz > FrequencyToKHz)
                    {
                        _actualTunningFreqKHz = FrequencyToKHz;
                    }

                    if (dvbtTypeIndex == 0 && DVBT2Tuning)
                    {
                        // reset position to DVBT2
                        _actualTunningFreqKHz = FrequencyFromKHz;
                    }
                }

                // when tunning FM/DAB, demmodulator is searching for frequencies in the background and the tuning never ends....
                if (Settings.TuningMode != TuneModeEnum.Frequency)
                {
                    State = TuneStateEnum.Finished;
                }

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
                State = TuneStateEnum.Failed;
            }
            finally
            {
                _loggingService.Info("Tuning finished");

                if (_tuneState == TuneStateEnum.Failed)
                {
                    WeakReferenceMessenger.Default.Send(new TuneFailedMessage(String.Empty));
                }

                NotifyChange();
            }

        }

        public async Task TuneFreq(long freq, long bandWidth, int dvbtTypeIndex)
        {
            try
            {
                _loggingService.Info($"Tuning {freq}");

                //SignalStrengthProgress = 0;

                var tuneResult = await _driver.TuneEnhanced(freq, bandWidth, dvbtTypeIndex, false);

                _driver.Clear();

                switch (tuneResult.Result)
                {
                    case DVBTDriverSearchProgramResultEnum.Error:
                        _loggingService.Debug("Search error");
                        return;

                    case DVBTDriverSearchProgramResultEnum.NoSignal:
                        _loggingService.Debug("No signal");
                        return;
                }

                var searchMapPIDsResult = await _driver.SearchProgramMapPIDs(false);

                // DDVBT returns channels in searchMapPIDsResult, FM/DAB use service_found event

                switch (searchMapPIDsResult.Result)
                {
                    case DVBTDriverSearchProgramResultEnum.Error:
                        _loggingService.Debug("Search error");

                        return;

                    case DVBTDriverSearchProgramResultEnum.NoSignal:
                        _loggingService.Debug("No signal");

                        return;

                    case DVBTDriverSearchProgramResultEnum.NoProgramFound:
                        _loggingService.Debug("No program found");

                        return;
                }

                if (State != TuneStateEnum.InProgress)
                {
                    _loggingService.Debug($"Tuning aborted");
                    return;
                }

                var mapPIDToServiceDescriptor = new Dictionary<long, MPEGTS.ServiceDescriptor>();

                foreach (var serviceDescriptor in searchMapPIDsResult.ServiceDescriptors)
                {
                    if (State != TuneStateEnum.InProgress)
                    {
                        return;
                    }

                    // ProgramMapPID must be unique!
                    if (!(mapPIDToServiceDescriptor.ContainsKey(serviceDescriptor.Value)))
                    {
                        mapPIDToServiceDescriptor.Add(serviceDescriptor.Value, null);
                    }
                    else
                    {
                        _loggingService.Debug($"Not unique MapPID {serviceDescriptor.Value}!");
                        continue;
                    }

                    var channelType = ChannelTypeEnum.DVBT;
                    if (Settings.DVBT2 || Settings.DVBT)
                    {
                        channelType = dvbtTypeIndex == 0 ? ChannelTypeEnum.DVBT : ChannelTypeEnum.DVBT2;
                    } else if (Settings.FM)
                    {
                        channelType = ChannelTypeEnum.FM;
                    }
                    else if (Settings.DAB)
                    {
                        channelType = ChannelTypeEnum.DAB;
                    }

                    AddChannel(channelType, serviceDescriptor.Key, serviceDescriptor.Value, freq, bandWidth);
                }

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
                throw;
            }
            finally
            {
                await NotifyChange();
            }
        }

        private async void AddChannel(ChannelTypeEnum chType, MPEGTS.ServiceDescriptor serviceDescriptor, long MapPID, long frequency, long bandWidth)
        {
            try
            {
                _loggingService.Info($"AddChannel MapPID: {MapPID}");

                var ch = new Channel();
                ch.ProgramMapPID = MapPID;
                ch.Name = serviceDescriptor.ServiceName;
                ch.ProgramNumber = serviceDescriptor.ProgramNumber;
                ch.ProviderName = serviceDescriptor.ProviderName;
                ch.Frequency = frequency;
                ch.Bandwdith = bandWidth;
                ch.Number = String.Empty;
                ch.ChannelType = chType;
                ch.Type = (ServiceTypeEnum)serviceDescriptor.ServisType;
                ch.NonFree = !serviceDescriptor.Free;

                if (Settings.LocationEnabled)
                {
                    // try to get geo position asynchronously (non-blocking for callers)
                    try
                    {
                        // Ensure the whole permission request + location retrieval runs on the main thread
                        var geo = await MainThread.InvokeOnMainThreadAsync(async () => await GeoHelper.GetGeoPositionAsync());

                        ch.Position = geo.position;
                        ch.PositionDescription = geo.description;
                    }
                    catch (Exception ex)
                    {
                        _loggingService.Debug($"GetGeoPositionAsync failed: {ex.Message}");
                    }
                }

                _loggingService.Debug($"Found channel \"{serviceDescriptor.ServiceName}\"");

                await OnChannelFoundAsync(ch);

                if (ChannelFound != null)
                {
                    ChannelFound(this, new ChannelFoundEventArgs()
                    {
                        Channel = ch
                    });
                }
            } catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        public void StopTune()
        {
            _tuneState = TuneStateEnum.Stopped;

            NotifyChange();
        }

        public enum TuneStateEnum
        {
            Inactive = 0,
            InProgress = 1,
            Stopped = 2,
            Finished = 3,
            Failed = 4
        }

        public long TuneBandWidthKHz
        {
            get
            {
                return Settings.BandwidthKHz;
            }
        }

        public void UpdateActualFreq()
        {
            if (Settings.TuningMode == TuneModeEnum.Frequency)
            {
                _actualTunningFreqKHz = Settings.FrequencyKHz;
            }

            if (_actualTunningFreqKHz > Settings.FrequencyToKHz || _actualTunningFreqKHz < Settings.FrequencyFromKHz)
            {
                _actualTunningFreqKHz = Settings.FrequencyFromKHz;
            }

            if (!DVBTTuning && _actualTuningDVBTType == 0)
            {
                _actualTuningDVBTType = 1;
                _actualTunningFreqKHz = Settings.FrequencyFromKHz;
            }

            _ = NotifyChange();
        }

        public Channel? SelectedChannel
        {
            get
            {
                try
                {
                    if (_listViewSelector?.GetSelectedItem() is Channel channel)
                    {
                        return channel;
                    }
                    return null;
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                    return null;
                }
            }
            set
            {
                try
                {
                    var channel = value;
                    _listViewSelector?.SetSelectedItem(channel);

                    channel?.NotifyChanges();
                    _ = NotifyChange();
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            }
        }

        public async Task NotifyChange()
        {
            _loggingService.Debug("NotifyChange");

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                try
                {
                    OnPropertyChanged(nameof(FrequencyKHz));
                    OnPropertyChanged(nameof(FrequencyWholePartMHzCaption));
                    OnPropertyChanged(nameof(FrequencyDecimalPartMHzCaption));

                    OnPropertyChanged(nameof(DeliverySystem));
                    OnPropertyChanged(nameof(SubTitleCaption));

                    OnPropertyChanged(nameof(TuningProgress));
                    OnPropertyChanged(nameof(FrequencyProgress));
                    OnPropertyChanged(nameof(TuningInProgress));
                    OnPropertyChanged(nameof(TuningProgressVisible));
                    OnPropertyChanged(nameof(TuningProgressCaption));
                    OnPropertyChanged(nameof(State));
                    OnPropertyChanged(nameof(FMDABTuningVisible));

                    OnPropertyChanged(nameof(TuneBandWidthKHz));
                    OnPropertyChanged(nameof(DVBTTuning));
                    OnPropertyChanged(nameof(DVBT2Tuning));
                    OnPropertyChanged(nameof(FMTuning));

                    OnPropertyChanged(nameof(FrequencyFromKHz));
                    OnPropertyChanged(nameof(FrequencyToKHz));
                    OnPropertyChanged(nameof(FrequencyFromMHz));
                    OnPropertyChanged(nameof(FrequencyFromMHzTitle));
                    OnPropertyChanged(nameof(FrequencyToMHz));
                    OnPropertyChanged(nameof(FrequencyToMHzTitle));

                    OnPropertyChanged(nameof(SignalProgressCaption));
                    OnPropertyChanged(nameof(SignalProgress));

                    OnPropertyChanged(nameof(SignalCarrier));
                    OnPropertyChanged(nameof(SignalLocked));
                    OnPropertyChanged(nameof(SignalSynced));
                    OnPropertyChanged(nameof(SignalSNR));
                    OnPropertyChanged(nameof(Bitrate));
                    OnPropertyChanged(nameof(Queue));

                    OnPropertyChanged(nameof(Channels));
                    OnPropertyChanged(nameof(SelectedChannel));

                    OnPropertyChanged(nameof(StartButtonVisible));
                    OnPropertyChanged(nameof(StopButtonVisible));
                    OnPropertyChanged(nameof(BackButtonVisible));
                    OnPropertyChanged(nameof(FinishButtonVisible));
                    OnPropertyChanged(nameof(DriverButtonVisible));

                    OnPropertyChanged(nameof(TunedMultiplexesCount));
                    OnPropertyChanged(nameof(TunedChannelsCount));
                    OnPropertyChanged(nameof(TunedNewChannelsCount));
                    OnPropertyChanged(nameof(FoundNewChannels));

                    OnPropertyChanged(nameof(SignalStrengthProgress));
                    OnPropertyChanged(nameof(DVBTPropertiesVisible));
                    OnPropertyChanged(nameof(FreqSliderEnabled));
                    OnPropertyChanged(nameof(TuneButtonVisible)); // used for increase/decrease frequency buttons
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }

            });
        }

        public bool DVBTPropertiesVisible
        {
            get
            {
                if (_driver == null)
                    return false;

                return (_driver.DriverType == TV.AppDriverTypeEnum.DVBT);
            }
        }

        public async Task NotifyBitrateChange()
        {
            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                OnPropertyChanged(nameof(Bitrate));
            });
        }

        public TuneStateEnum State
        {
            get
            {
                return _tuneState;
            }
            set
            {
                _tuneState = value;
                NotifyChange();
            }
        }

        public int TunedMultiplexesCount
        {
            get
            {
                if (_tunedMultiplexes == null)
                {
                    return 0;
                }

                return _tunedMultiplexes.Count;
            }
        }

        public int TunedChannelsCount
        {
            get
            {
                if (Channels == null)
                {
                    return 0;
                }

                return Channels.Count;
            }
        }

        public int TunedNewChannelsCount
        {
            get
            {
                return _tunedNewChannels;
            }
        }

        public string FoundNewChannels
        {
            get
            {
                return $"{Channels.Count}/{_tunedNewChannels}";
            }
        }

        public int DeliverySystem
        {
            get
            {
                return _actualTuningDVBTType;
            }
            set
            {
                _actualTuningDVBTType = value;
                NotifyChange();
            }
        }

        public string SubTitleCaption
        {
            get
            {
                if (Settings.FM)
                {
                    return "      FM";
                }
                if (Settings.DAB)
                {
                    return "     DAB";
                }

                var res = "";
                res += DeliverySystem == 0 ? "     DVBT" : "     DVBT2";

                return res;
            }
        }

        public bool TuningInProgress
        {
            get
            {
                return State == TuneStateEnum.InProgress;
            }
        }

        public bool TuneButtonVisible
        {
            get
            {
                return
                (
                   (Settings.TuningMode == TuneModeEnum.Frequency &&
                   State == TuneStateEnum.InProgress)
                   ||
                   (Settings.TuningMode != TuneModeEnum.Frequency &&
                    ((State == TuneStateEnum.Stopped) || (State == TuneStateEnum.Finished)))
                );
            }
        }

        public bool FMDABTuningVisible
        {
            get
            {
                return Settings.FM || Settings.DAB;
            }
        }

        public bool TuningProgressVisible
        {
            get
            {
                return TuningInProgress;
            }
        }

        public string FrequencyWholePartMHzCaption
        {
            get
            {
                var roundedFreq = Settings.RoundFrequencyKHzParts(FrequencyKHz, out string wholePart, out string decimalPart);
                return wholePart;
            }
        }

        public string FrequencyDecimalPartMHzCaption
        {
            get
            {
                var roundedFreq = Settings.RoundFrequencyKHzParts(FrequencyKHz, out string wholePart, out string decimalPart);
                return decimalPart;
            }
        }

        public bool FreqSliderEnabled
        {
            get
            {
                return TuneButtonVisible;
            }
        }

        public long FrequencyKHz
        {
            get
            {
                return _actualTunningFreqKHz;
            }
            set
            {
                _actualTunningFreqKHz = value;

                NotifyChange();
            }
        }

        public bool DVBTTuning
        {
            get
            {
                return Settings.DVBT;
            }
        }

        public bool FMTuning
        {
            get
            {
                return Settings.FM;
            }
        }

        public bool DABTuning
        {
            get
            {
                return Settings.DAB;
            }
        }

        public bool SignalCarrier
        {
            get
            {
                return _signalCarrier;
            }
            set
            {
                _signalCarrier = value;

                NotifyChange();
            }
        }

        public bool SignalLocked
        {
            get
            {
                return _signalLocked;
            }
            set
            {
                _signalLocked = value;

                NotifyChange();
            }
        }

        public bool SignalSynced
        {
            get
            {
                return _signalSynced;
            }
            set
            {
                _signalSynced = value;

                NotifyChange();
            }
        }

        public long SignalSNR
        {
            get
            {
                return _signalSNR;
            }
            set
            {
                _signalSNR = value;

                NotifyChange();
            }
        }

        public string Bitrate
        {
            get
            {
                if (_driver == null)
                    return "0";

                return DVBTDriverConnector.GetHumanReadableBitRate(_driver.Bitrate);
            }
        }

        public string Queue
        {
            get
            {
                if (_driver == null)
                    return "-";

                return _driver.QueueSize.ToString();
            }
        }


        public bool DVBT2Tuning
        {
            get
            {
                return Settings.DVBT2;
            }
        }

        public long FrequencyFromKHz
        {
            get
            {
                return Settings.FrequencyFromKHz;
            }
        }

        public long FrequencyToKHz
        {
            get
            {
                return Settings.FrequencyToKHz;
            }
        }

        public long FrequencyFromMHz
        {
            get
            {
                return Settings.FrequencyFromKHz / 1000;
            }
        }

        public string FrequencyFromMHzTitle
        {
            get
            {
                var dabFreq = TuningFrequenciesViewModel.ParseDabFreq((int)(FrequencyFromKHz * 1000));
                if (dabFreq != null)
                {
                    return $"< {dabFreq}";
                }

                return "< " + FrequencyFromMHz.ToString();
            }
        }

        public string FrequencyToMHzTitle
        {
            get
            {
                var dabFreq = TuningFrequenciesViewModel.ParseDabFreq((int)(FrequencyToKHz * 1000));
                if (dabFreq != null)
                {
                    return $"{dabFreq} >";
                }

                return FrequencyToMHz.ToString() + " >";
            }
        }

        public long FrequencyToMHz
        {
            get
            {
                return Settings.FrequencyToKHz / 1000;
            }
        }

        public double FrequencyProgress
        {
            get
            {
                if (_actualTunningFreqKHz < FrequencyFromKHz)
                    return 0.0;

                if (_actualTunningFreqKHz > FrequencyToKHz)
                    return 100.0;

                if (FrequencyFromKHz == FrequencyToKHz)
                {
                    if (State == TuneStateEnum.Finished)
                    {
                        return 100.0;
                    }

                    return 0.0;
                }

                var onePerc = (FrequencyToKHz - FrequencyFromKHz) / 100.0;
                if (onePerc == 0)
                    return 0.0;

                var perc = (_actualTunningFreqKHz - FrequencyFromKHz) / onePerc;

                if (perc < 0)
                    return 0.0;

                if (perc > 100)
                    return 100.0;

                return perc / 100.0;
            }
        }

        public double TuningProgress
        {
            get
            {
                if (DVBTTuning && DVBT2Tuning && !FMTuning)
                {
                    var perc = FrequencyProgress / 2.0;
                    if (_actualTuningDVBTType == 1)
                    {
                        perc += 0.5;
                    }
                    return perc;
                }
                else
                {
                    return FrequencyProgress;
                }
            }
        }

        public string TuningProgressCaption
        {
            get
            {
                var tpr = Convert.ToInt32(TuningProgress * 100.0);
                return (tpr > 100 ? 100 : tpr).ToString() + " %";
            }
        }

        public double SignalProgress
        {
            get
            {
                return _signalProgress;
            }
            set
            {
                _signalProgress = value;

                NotifyChange();
            }
        }

        public string SignalProgressCaption
        {
            get
            {
                return (_signalProgress*100.0).ToString("N0") + " %";
            }
        }

        public bool StartButtonVisible
        {
            get
            {
                return State != TuneStateEnum.InProgress;
            }
        }

        public bool StopButtonVisible
        {
            get
            {
                return State == TuneStateEnum.InProgress;
            }
        }

        public bool BackButtonVisible
        {
            get
            {
                return State != TuneStateEnum.InProgress;
            }
        }


        public bool FinishButtonVisible
        {
            get
            {
                return
                    (State == TuneStateEnum.Finished)
                    ||
                    (State == TuneStateEnum.Failed)
                    ||
                    (State == TuneStateEnum.Stopped);
            }
        }

        public bool DriverButtonVisible
        {
            get
            {
                return (_driver != null);
            }
        }

        public double SignalStrengthProgress
        {
            get
            {
                return _signalStrengthProgress;
            }
            set
            {
                _signalStrengthProgress = value;

                NotifyChange();
            }
        }

        public async Task SelectChannelsListView(ListView list)
        {
            try
            {
                _loggingService.Info($"Selecting ChannelsListView");

                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    if (Channels.Count == 0)
                    {
                        SelectedChannel = null;
                        return;
                    }

                    // selecting first channel
                    foreach (var ch in Channels)
                    {
                        SelectedChannel = ch;
                        return;
                    }

                    list.Focus();
                });
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }


        public bool MenuVisible
        {
            get
            {
                return _menuVisible;
            }
            set
            {
                _menuVisible = value;

                OnPropertyChanged(nameof(MenuVisible));
            }
        }

        public void DecreaseFreq()
        {
            var nextFreq = Settings.RoundFrequencyKHz(FrequencyKHz - TuneBandWidthKHz);

            FrequencyKHz = nextFreq < FrequencyFromKHz ? FrequencyFromKHz : nextFreq;

            NotifyChange();
        }

        public void IncreaseFreq()
        {
            var nextFreq = Settings.RoundFrequencyKHz(FrequencyKHz + TuneBandWidthKHz);

            FrequencyKHz = nextFreq > FrequencyToKHz ? FrequencyToKHz : nextFreq;

            NotifyChange();
        }

    }
}
