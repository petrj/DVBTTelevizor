using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;
using LibVLCSharp.Shared;
using LoggerService;
using Microsoft.Maui;
using Microsoft.Maui.Animations;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Controls.Internals;
using Microsoft.Maui.Layouts;
using NLog.LayoutRenderers.Wrappers;
using RTLSDR;
using RTLSDR.Audio;
using RTLSDR.Common;
using RTLSDR.DAB;
using RTLSDR.FM;
using SledovaniTV;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Reflection.Metadata;
using System.Runtime.Intrinsics.X86;
using System.Threading.Tasks;
using System.Windows.Input;
using static System.Runtime.InteropServices.JavaScript.JSType;


namespace DVBTTelevizor.MAUI
{
    public partial class MainPage : ContentPage, IOnKeyDown
    {
        private static readonly string[] EmptyMediaOptions = Array.Empty<string>();
        private static readonly string[] LanguageAssets =
        {
            "Arabic_AI.lng", "Azerbaijani_AI.lng", "Bengali_AI.lng", "Czech.lng",
            "French_AI.lng", "German_AI.lng", "Polish_AI.lng", "Italian_AI.lng",
            "Hindi_AI.lng", "Indonesian_AI.lng", "MandarinChinese_AI.lng", "Portuguese_AI.lng",
            "Spanish_AI.lng", "Ukrainian_AI.lng", "Urdu_AI.lng", "Japanese_AI.lng",
            "Vietnamese_AI.lng", "Greek_AI.lng", "Thai_AI.lng", "Russian_AI.lng"
        };

        private MainViewModel _viewModel;
        private ILoggingService _loggingService { get; set; }
        private IDemodulator? _demodulator { get; set; } = null;
        private IDriverConnector _driver { get; set; }
        private ITVConfiguration _configuration;
        private IRTLSDRDriverPlatformImplementation _sdrDriverPlatformImplementation;
        private DABService? _playingDABService = null;
        public string PublicDirectory { get; set; }
        private string _currentTeletextNum = null;
        private bool _fixVideoNeeded = false;
        private bool _lastTimeHome = false;

        private BufferedVLCMediaInput? _vlcRawAudioInput = null;
        private readonly IRawPcmPlayer _rawPcmPlayer;
        private volatile bool _nativePcmActive = false;
        private readonly object _rawAudioLock = new object();
        private volatile bool _rawAudioEnabled = false;

        private bool UseNativePcmPlayer => _configuration.UseAndroidAudioTrack && _rawPcmPlayer.IsSupported;

        private RemoteAccessService.RemoteAccessService _remoteAccessService;
        private List<string> _remoteDevicesConnected = new List<string>();

        private IPublicDirectoryProvider _publicDirectoryProvider = null;

        private bool _firstAppearing = true;
        private DateTime _lastActionPlayTime = DateTime.MinValue;
        private DateTime _lastStatUpdate = DateTime.MinValue;
        private bool _lastDataAnimation = false;
        private Size _lastAllocatedSize = new Size(-1, -1);

        private DateTime _lastBackPressedTime = DateTime.MinValue;
        private DateTime _lastNumPressedTime = DateTime.MinValue;
        private DateTime _lastLongTappedTime = DateTime.MinValue;
        private string _numberPressed = System.String.Empty;

        private Channel[] _lastPlayedChannels = new Channel[2];

        private KeyboardFocusableItemList _focusItems;
        private List<MenuItem> _menuItems = new List<MenuItem>();
        private List<MenuItem> _subtitleMenuItems = new List<MenuItem>();
        private List<MenuItem> _audioMenuItems = new List<MenuItem>();
        private List<MenuItem> _aspectMenuItems = new List<MenuItem>();
        private List<MenuItem> _teletextMenuItems = new List<MenuItem>();

        private List<MenuItem> _activeMenuItems = null;

        private bool _refreshGUIEnabled = true;
        private bool _menuShowEnabled = true;

        private bool _checkStreamEnabled = true;
        public Microsoft.Maui.Controls.Command CommandCheckStream { get; set; }
        public Microsoft.Maui.Controls.Command CommandUpdateDriverState { get; set; }

        private LibVLC? _LibVLC;
        private LibVLCSharp.Shared.MediaPlayer? _mediaPlayer;
        private Media _media;

        private AppMenu _appMenu = null;

        private bool IsPortrait { get; set; } = false;

        // Menu: 0.0,0,1.0,0.1

        private Rect FullScreenVideoPosition { get; } = new Rect(0.5, 0.5, 1.0, 1.0);

        // EPGDetailGrid
        private Rect EPGDetailGridLandscapePosition { get; } = new Rect(1.0, 1.0, 0.3, 0.9);
        private Rect EPGDetailGridLandscapePositionForPreview { get; } = new Rect(1.0, 0.24, 0.3, 0.6);
        private Rect EPGDetailGridLandscapePositionForPlay { get; } = new Rect(1.0, 1.0, 0.3, 1.0);

        private Rect EPGDetailGridPortraitPosition { get; } = new Rect(0.0, 1.0, 1.0, 0.3);
        private Rect EPGDetailGridPortraitPositionForPreview { get; } = new Rect(0.0, 0.75, 1.0, 0.2);
        private Rect EPGDetailGridPortraitPositionForPlay { get; } = new Rect(0.0, 1.0, 1.0, 0.3);


        // VideoStackLayout
        private Rect LandscapePreviewVideoStackLayoutPosition { get; } = new Rect(1.0, 1.0, 0.3, 0.3);
        private Rect VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPreview { get; } = new Rect(1, 1, 0.3, 0.3);
        private Rect VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPlay { get; } = new Rect(0.0, 0.0, 0.7, 1.0);
        private Rect VideoStackLayoutLandscapePositionWhenEPGDetailNotVisibleForPreview { get; } = new Rect(1.0, 1.0, 0.3, 0.9);
        private Rect VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPreview { get; } = new Rect(0.0, 1.0, 1.0, 0.2);
        private Rect VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPlay { get; } = new Rect(0.0, 0.0, 1.0, 0.7);
        private Rect VideoStackLayoutPortraitPositionForPreview { get; } = new Rect(0.0, 1.0, 1.0, 0.3);

        // VideoStackLayout must be visible when initializing VLC window!
        private Rect NoVideoStackLayoutPosition { get; set; } = new Rect(-10, -10, -5, -5);

        // ChannelsListView
        private Rect ChannelsListViewLandscapePositionWhenEPGDetailVisibleForPreview { get; } = new Rect(0.0, 1.0, 0.7, 0.9);
        private Rect ChannelsListViewPositionWhenEPGDetailNOTVisible { get; } = new Rect(0.5, 1, 1, 0.9);
        private Rect ChannelsListViewPortraitPositionWhenEPGDetailVisible { get; } = new Rect(0.5, 0.24, 1.0, 0.6);
        private Rect ChannelsListViewPortraitPositionWhenEPGDetailNOTVisible { get; } = new Rect(0.5, 1, 1.0, 0.9);
        private Rect ChannelsListPortraitPositionForPreview { get; } = new Rect(0.5,0.25,1.0,0.46);
        private Rect ChannelsListViewPortraitPositionWhenEPGDetailVisibleForPreview { get; } = new Rect(0.5, 0.2, 1.0, 0.5);

        private Rect? LastVideoStackLayoutPosition { get; set; }

        public static Dictionary<Type, Page> Pages { get; set; }  = new Dictionary<Type, Page>();

        private bool _autostarted = false;
        private bool _epgPageDisappearingHandled = false;

        public MainPage(ILoggingProvider loggingProvider, IPublicDirectoryProvider publicDirectoryProvider, ITVConfiguration tvConfiguration, IRTLSDRDriverPlatformImplementation sdrDriverPlatformImplementation, IRawPcmPlayer rawPcmPlayer)
        {
            _publicDirectoryProvider = publicDirectoryProvider;
            _sdrDriverPlatformImplementation = sdrDriverPlatformImplementation;
            _rawPcmPlayer = rawPcmPlayer;
            PublicDirectory = publicDirectoryProvider.GetPublicDirectoryPath();

            _configuration = tvConfiguration;

            var forceLoggingWhenDebug = false;

#if DEBUG
            forceLoggingWhenDebug = true;
#endif

            if (forceLoggingWhenDebug || _configuration.EnableLogging)
            {
                _loggingService = loggingProvider.GetLoggingService();
            } else
            {
                _loggingService = new DummyLoggingService();
            }

            _configuration.ConfigDirectory = PublicDirectory;
            LoadLanguageForApplication();
            _ = ExtractLanguageAssetsAsync();

            InitializeComponent();

            _appMenu = new AppMenu(MainMenu);
            _appMenu.FontSize = _configuration.AppFontSize;
            _appMenu.MenuVisibleChanged += _appMenu_MenuVisibleChanged;

            _loggingService.Info("MainPage starting");

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                _loggingService.Error(e.ExceptionObject as Exception);
            };
            TaskScheduler.UnobservedTaskException += (s, e) =>
            {
                _loggingService.Error(e.Exception);
            };

            //InitDriver();

            BindingContext = _viewModel = new MainViewModel(_loggingService, _driver, tvConfiguration, publicDirectoryProvider);

            NavigationPage.SetHasNavigationBar(this, false);

            BuildFocusableItems();

            _remoteAccessService = new RemoteAccessService.RemoteAccessService(_loggingService);

            RestartRemoteAccessService();

            SubscribeMessages();

            // Update video window position whenever VideoStackLayout is laid out at a new size.
            VideoStackLayout.SizeChanged += (_, _) => UpdateVideoWindowPosition();

            CommandCheckStream = new Microsoft.Maui.Controls.Command(() =>
            {
                Task.Run(async () =>
                {
                    await CheckStream();
                });
            });

            CommandUpdateDriverState = new Microsoft.Maui.Controls.Command(() =>
            {
                Task.Run(async () =>
                {
                    await UpdateDriverState();
                });
            });

            if (_configuration.WriteToExternalDevice && !string.IsNullOrWhiteSpace(_configuration.ExternalDevicePathUri))
            {
                Task.Run(async () =>
                {
                    await Task.Delay(10000); // wait to ensure the MainActivity has subsribed the message
                    WeakReferenceMessenger.Default.Send(new ExternalDeviceWriteAccessRestore(_configuration.ExternalDevicePathUri));
                });
            }

            BackgroundCommandWorker.RunInBackground(CommandCheckStream, 2, 10);
            BackgroundCommandWorker.RunInBackground(CommandUpdateDriverState, 3, 5);
        }

        private void _appMenu_MenuVisibleChanged(object? sender, MenuVisibleChangedEventArgs e)
        {
            //_viewModel.MenuVisible = e.IsVisible;
        }

        public void SetFixVideNeeded()
        {
            _fixVideoNeeded = true;
        }

        private void _tuneWelcomePage_Disappearing(object? sender, EventArgs e)
        {
            Task.Run(async () =>
            {
                await _viewModel.RefreshChannels();
            });
        }

        private void LoadLanguageForApplication()
        {
            try
            {
                var languageDirectory = Path.Join(PublicDirectory, "lng");
                Directory.CreateDirectory(languageDirectory);

                Lng.LoadLanguages(languageDirectory, LanguageAssets.Select(asset => Path.GetFileNameWithoutExtension(asset) ?? string.Empty));

                if (!string.IsNullOrEmpty(_configuration.Language))
                {
                    var languageFileName = Path.Join(languageDirectory, $"{_configuration.Language}.lng");
                    if (File.Exists(languageFileName))
                    {
                        Lng.LoadLanguage(languageFileName);
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Loading application languages");
            }
        }

        private async Task ExtractLanguageAssetsAsync()
        {
            try
            {
                if (!_configuration.UpdatedTo2026 || !_configuration.UpdatedTo2026_rev2 || !_configuration.UpdatedTo2026_rev3 || !_configuration.UpdatedTo2026_rev4 || !_configuration.UpdatedTo2026_rev5)
                {
                    await Task.WhenAll(LanguageAssets.Select(ExtractAssetFile));

                    _configuration.UpdatedTo2026 = true;
                    _configuration.UpdatedTo2026_rev2 = true;
                    _configuration.UpdatedTo2026_rev3 = true;
                    _configuration.UpdatedTo2026_rev4 = true;
                    _configuration.UpdatedTo2026_rev5 = true;
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Extracting application language assets");
            }
        }

        private async Task ExtractAssetFile(string sourceFileName)
        {
            string lngFolder = Path.Combine(PublicDirectory, "lng");
            Directory.CreateDirectory(lngFolder);

            string destPath = Path.Combine(lngFolder, sourceFileName);
            using var stream = await FileSystem.OpenAppPackageFileAsync(sourceFileName);
            using var destStream = File.Create(destPath);
            await stream.CopyToAsync(destStream);
        }

        public void LogBackgroundException(Exception exception, string operation)
        {
            _loggingService.Error(exception, operation);
        }

        public ITVConfiguration Configuration
        {
            get
            {
                return _configuration;
            }
        }

        private async Task AutoStart()
        {
            _autostarted = true;

            if (_configuration.EnableLogging && (!System.String.IsNullOrEmpty(_configuration.LoggingUDPIP)))
            {
                _loggingService.Info($"Setting UDP logging IP: {_configuration.LoggingUDPIP}");
                var addr = $"udp4://{_configuration.LoggingUDPIP}:9999";

                if (_loggingService is NLogLoggingService nlogService)
                {
                    nlogService.GetConfiguration().FindTargetByName<NLog.Targets.NetworkTarget>("udp").Address = addr;
                }

                WeakReferenceMessenger.Default.Send(new SetUDPLoggingIPMessage(addr));
            }

            // auto connect driver at start
            await SendConnectDriverRequest(_configuration.AppDriverType);
        }

        private void SubscribeMessages()
        {
            WeakReferenceMessenger.Default.Register<MainActivityStartedMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await AutoStart();
                });
            });

            WeakReferenceMessenger.Default.Register<ChannelsDeletedMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await ActionStop(true);
                });
            });

            WeakReferenceMessenger.Default.Register<SelectedChannelChangedMessage>(this, (r, m) =>
            {
                Task.Run(async () => await FocusSelectedChannel());
            });

            WeakReferenceMessenger.Default.Register<ToastMessage>(this, (r, m) =>
            {
                WeakReferenceMessenger.Default.Send(new SizedToastMessage(
                    new SizedToast
                    {
                        Message = m.Value,
                        AppFontSize = _configuration.AppFontSize
                    }));
            });

            WeakReferenceMessenger.Default.Register<KeyDownMessage>(this, (r, m) =>
            {
                OnKeyDown(m.Value, m.Long);
            });

            WeakReferenceMessenger.Default.Register<SendConnectDriverRequestMessage>(this, (r, m) =>
            {
                Task.Run(async () => await SendConnectDriverRequest(m.Value));
            });

            WeakReferenceMessenger.Default.Register<FinishTuningMessage>(this, (r, m) =>
            {
                _loggingService.Info($"FinishTuning");

                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await Navigation.PopToRootAsync();
                });

                Task.Run(async () => await _viewModel.RefreshChannels());
            });

            WeakReferenceMessenger.Default.Register<PlayMessage>(this, (r, m) =>
            {
                Task.Run(async () =>
                {
                    await ActionPlay(_viewModel.SelectedChannel);
                });
            });

            WeakReferenceMessenger.Default.Register<ShowTuneMessage>(this, (r, m) =>
            {
                TuneButton_Clicked(this, null);
            });

            WeakReferenceMessenger.Default.Register<ShowSettingsMessage>(this, (r, m) =>
            {
                SettingsButton_Clicked(this, null);
            });

            WeakReferenceMessenger.Default.Register<ShowAboutMessage>(this, (r, m) =>
            {
                DVBTTelevizorButton_Clicked(this, null);
            });

            WeakReferenceMessenger.Default.Register<ShowDriverStateMessage>(this, (r, m) =>
            {
                DriverStateButton_Clicked(this, null);
            });
            WeakReferenceMessenger.Default.Register<ShowMenuMessage>(this, (r, m) =>
            {
                MenuButton_Clicked(this, null);
            });

            WeakReferenceMessenger.Default.Register<USBChangedMessage>(this, (r, m) =>
            {
                Task.Run(async () => await CheckDriverAfterUSBHasChanged());
            });

            WeakReferenceMessenger.Default.Register<RefreshGUIMessage>(this, (r, m) =>
            {
                RefreshGUI();
            });

            WeakReferenceMessenger.Default.Register<InstallDriverMessage>(this, (r, m) =>
            {
                WeakReferenceMessenger.Default.Send(new OpenURLMessage("https://play.google.com/store/apps/details?id=info.martinmarinov.dvbdriver"));
            });

            WeakReferenceMessenger.Default.Register<ChangedWindowPositionMessage>(this, (r, m) =>
            {
                UpdateVideoWindowPosition();
            });

            WeakReferenceMessenger.Default.Register<SetAudioTrackMessage>(this, (r, m) =>
            {
                SetAudio(m.Value);
            });

            WeakReferenceMessenger.Default.Register<SetSubtitlesMessage>(this, (r, m) =>
            {
                SetSubtitles(m.Value);
            });

            WeakReferenceMessenger.Default.Register<DriverChangedMessage>(this, (r, m) =>
            {
                UpdateMenu();
            });

            WeakReferenceMessenger.Default.Register<RawAudioPlaybackMessage>(this, (r, m) =>
            {
                if (m.Value)
                {
                    if (!_rawAudioEnabled)
                    {
                        ResetRawAudioInput(keepEnabled: true);
                    }
                    if (PlayingState == PlayingStateEnum.Stopped)
                    {
                        _driver?.StartStream();
                    }
                }
                else if (PlayingState == PlayingStateEnum.Stopped)
                {
                    ResetRawAudioInput(keepEnabled: false);
                }
            });

            WeakReferenceMessenger.Default.Register<StopStreamMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await ActionStop(true);
                    WeakReferenceMessenger.Default.Send(new StopPlayInBackgroundNotificationMessage(null));
                });
            });

            WeakReferenceMessenger.Default.Register<VideoGestureMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    _loggingService?.Debug($"VideoGestureMessage received: {m.Value}");
                    switch (m.Value)
                    {
                        case VideoGestureType.LeftSwipe:
                            await ActionStop(true);
                            break;
                        case VideoGestureType.RightSwipe:
                            await ActionStop(false);
                            break;
                        case VideoGestureType.Click:
                            MenuButton_Clicked(this, new EventArgs());
                            break;
                        case VideoGestureType.DoubleClick:
                            VideoStackLayout_DoubleTapped(this, new TappedEventArgs(null));
                            break;
                    }
                });
            });
        }

        /// <summary>
        /// Updating driver status in GUI,
        /// this method is called every 5s
        /// </summary>
        /// <returns></returns>
        private async Task UpdateDriverState()
        {
            //_loggingService.Debug($"Updating bitrate");

            try
            {
                var stat = new DriverStat()
                {
                    BitRate = DVBTDriverConnector.GetHumanReadableBitRate(_driver == null ? 0 : _driver.Bitrate),
                    Frequency = DVBTDriverConnector.GetHumanReadableFrequency(_driver == null ? null : _driver.LastTunedFreq)
                };

                if (_demodulator != null)
                {
                    stat.StatValues = _demodulator.GetStat();
                }

                _loggingService.Debug($"BitRate: {stat.BitRate}");

                WeakReferenceMessenger.Default.Send(new DriverUpdateStatMessage(stat));

            } catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private async Task CheckStream()
        {
            if ((_driver == null) || (!_checkStreamEnabled) || (PlayingState == PlayingStateEnum.Stopped))
                return;

            _loggingService.Debug($"CheckStream");

            try
            {
                if (videoView.MediaPlayer == null)
                    return;

                // checking stopped stream (skip when native AudioTrack is handling RAWPCMAudio,
                // when raw audio input has not received its first frame yet, or while LibVLC is opening/buffering)
                var isRawAudioStream = (_driver.DVBTDriverStreamType == DriverStreamTypeEnum.RAWPCMAudio ||
                                        _driver.DVBTDriverStreamType == DriverStreamTypeEnum.RAWAACAudio) &&
                                       _viewModel.PlayingChannel?.ChannelType != ChannelTypeEnum.SledovaniTV;
                var usingNativePcm = UseNativePcmPlayer &&
                                     _driver.DVBTDriverStreamType == DriverStreamTypeEnum.RAWPCMAudio &&
                                     _viewModel.PlayingChannel?.ChannelType != ChannelTypeEnum.SledovaniTV;
                var waitingForRawAudio = isRawAudioStream && _vlcRawAudioInput == null;
                var mediaState = videoView.MediaPlayer.State;
                var isOpeningOrBuffering = mediaState == VLCState.Opening || mediaState == VLCState.Buffering;

                if (!usingNativePcm && !waitingForRawAudio && !isOpeningOrBuffering && !videoView.MediaPlayer.IsPlaying)
                {
                    _loggingService.Debug($"CheckStream - stopped media detected (state: {mediaState})");
                    videoView.MediaPlayer.Stop();
                    videoView.MediaPlayer.Play();
                }

                // checking no video
                var videoTracksCount = videoView.MediaPlayer.VideoTrackCount;

                //status += $"   V: {videoTracksCount} ({videoView.MediaPlayer.VideoTrack})" + Environment.NewLine;
                //status += $"   A: {videoView.MediaPlayer.AudioTrackCount} ({videoView.MediaPlayer.AudioTrack})" + Environment.NewLine;
                //status += $"   S: {videoView.MediaPlayer.SpuCount} ({videoView.MediaPlayer.Spu})" + Environment.NewLine;

                //_loggingService.Debug(status);

                if (videoTracksCount <= 0)
                {
                    if (_viewModel.VideoStackLayoutVisible)
                    {
                        _loggingService.Debug($"CheckStream - no video detected");

                        await MainThread.InvokeOnMainThreadAsync(async () =>
                        {
                            _viewModel.SetVideoStackLayoutvisible(false);
                            VideoStackLayout.IsVisible = false;
                            NoVideoStackLayout.IsVisible = true;
                        });
                    }
                }
                else
                {
                    if (_viewModel.NoVideoStackLayoutVisible)
                    {
                        await MainThread.InvokeOnMainThreadAsync(async () =>
                        {
                            _loggingService.Debug($"CheckStream - video detected");

                            _viewModel.SetVideoStackLayoutvisible(true);
                            VideoStackLayout.IsVisible = true;
                            NoVideoStackLayout.IsVisible = false;
                        });
                    }

                    if (_viewModel.PlayingChannel != null)
                    {
                        foreach (var track in _mediaPlayer.Media.Tracks)
                        {
                            if (track.TrackType == TrackType.Video)
                            {
                                _viewModel.PlayingChannel.VideoSize = $"{track.Data.Video.Width}x{track.Data.Video.Height}";
                            }
                        }
                    }

                    //PreviewVideoBordersFix();
                }


                // check do data from driver

                if (_lastActionPlayTime != DateTime.MinValue)
                {
                    var dataAvailable = true;

                    if (_viewModel.PlayingChannel != null &&
                        _viewModel.PlayingChannel.ChannelType != ChannelTypeEnum.SledovaniTV)
                    {
                        dataAvailable = _driver.DriverStreamDataAvailable;
                    }

                    if (!dataAvailable)
                    {
                        var timeFromPlayMSecs = (DateTime.Now - _lastActionPlayTime).TotalMilliseconds;
                        if (timeFromPlayMSecs > 10000)
                        {
                            _loggingService.Info($"CheckStream - no data for {timeFromPlayMSecs} ms");
                            /*
                            MessagingCenter.Send("", BaseViewModel.MSG_StopStream);
                            MessagingCenter.Send($"Error - no data from device", BaseViewModel.MSG_ToastMessage);
                            */
                    }
                    else if (timeFromPlayMSecs > 5000)
                    {
                        _loggingService.Info($"CheckStream - no data for {timeFromPlayMSecs} ms");
                    }
                    } else
                    {
                        _lastDataAnimation = !_lastDataAnimation;
                        await NoVideoImage.ScaleTo(_lastDataAnimation ? 1.2 : 0.8, 3000);
                    }
                }

                var actualSubtitleTrack = videoView.MediaPlayer.Spu;
                var actualAudioTrack = videoView.MediaPlayer.AudioTrack;

                //_loggingService.Debug($"CheckStream - actual subtitle track: {actualSubtitleTrack}");
                //_loggingService.Debug($"CheckStream - actual audio track: {actualAudioTrack}");

                if (_viewModel.PlayingChannel != null)
                {
                    int firstAudioTrackId = -1;
                    foreach (var desc in videoView.MediaPlayer.VideoTrackDescription)
                    {
                        if (!_viewModel.PlayingChannel.VideoTracks.ContainsKey(desc.Id))
                        {
                            _loggingService.Debug($"     - video found: {desc.Name} [{desc.Id}]");
                            _viewModel.PlayingChannel.VideoTracks.Add(desc.Id, desc.Name);
                        }
                    }
                    foreach (var desc in videoView.MediaPlayer.SpuDescription)
                    {
                        if (!_viewModel.PlayingChannel.Subtitles.ContainsKey(desc.Id))
                        {
                            _loggingService.Debug($"     - subtitles found: {desc.Name} [{desc.Id}]");
                            _viewModel.PlayingChannel.Subtitles.Add(desc.Id, desc.Name);
                        }
                    }
                    foreach (var desc in videoView.MediaPlayer.AudioTrackDescription)
                    {
                        firstAudioTrackId = desc.Id;
                        if (!_viewModel.PlayingChannel.AudioTracks.ContainsKey(desc.Id))
                        {
                            _loggingService.Debug($"     - audio track found: {desc.Name} [{desc.Id}]");
                            _viewModel.PlayingChannel.AudioTracks.Add(desc.Id, desc.Name);
                        }
                    }

                    // check audio track

                    if (actualAudioTrack == -1 &&
                        firstAudioTrackId != -1 &&
                        _viewModel.PlayingChannel.SelectedAudioTrack != "-1") // when user set NO audio
                    {
                        _loggingService.Debug($"CheckStream - invalid current audio track");

                        int trackId;
                        if (!int.TryParse(_viewModel.PlayingChannel.SelectedAudioTrack, out trackId))
                        {
                            trackId = firstAudioTrackId;
                        }

                        videoView.MediaPlayer.SetAudioTrack(trackId);
                    }
                }

                //var videoBounds = AbsoluteLayout.GetLayoutBounds(VideoStackLayout);
                //_loggingService.Info($"Video bounds: {videoBounds}");

                if (_viewModel.PlayingChannelAspect.Width == -1)
                {
                    // setting aspect ratio

                    var videoTrack = GetVideoTrack();
                    if (videoTrack.HasValue)
                    {
                        _viewModel.PlayingChannelAspect = new Size(videoTrack.Value.Data.Video.Width, videoTrack.Value.Data.Video.Height);
                        _loggingService.Debug($"CheckStream - Video size: {_viewModel.PlayingChannelAspect.Width}:{_viewModel.PlayingChannelAspect.Height}");
                    }
                }

                /*
                if ((!_viewModel.TeletextEnabled) && (actualSubtitleTrack != _viewModel.Subtitles))
                {
                    _loggingService.Debug($"CheckStream - invalid subtitles {actualSubtitleTrack}, setting {_viewModel.Subtitles}");
                    videoView.MediaPlayer.SetSpu(_viewModel.Subtitles);
                }
                */

                // check video position

                var pos = videoView.Bounds;
                _loggingService.Debug($"VideoStackLayout.Bounds: {VideoStackLayout.Bounds}");

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "CheckStream general error");
            }
        }

        private LibVLCSharp.Shared.MediaTrack? GetVideoTrack()
        {
            if (_media != null &&
                _media.Tracks != null &&
                _media.Tracks.Length > 0 &&
                _mediaPlayer != null &&
                _mediaPlayer.VideoTrackCount > 0 &&
                _mediaPlayer.VideoTrack != -1)
            {
                foreach (var track in _media.Tracks)
                {
                    if (track.Data.Video.Width == 0 ||
                        track.Data.Video.Height == 0)
                        continue;

                    return track;
                }

                return null;
            }
            else
            {
                return null;
            }
        }

        private LibVLCSharp.Shared.MediaTrack? GetTeletextTrack()
        {
            if (_media != null &&
                _media.Tracks != null &&
                _media.Tracks.Length > 0)
            {
                foreach (var track in _media.Tracks)
                {
                    if (track.TrackType == TrackType.Text)
                    {
                        return track;
                    }
                }
            }

            return null;
        }

        private void _channelPage_Disappearing(object? sender, EventArgs e)
        {
            _viewModel.RefreshChannels();
        }

        private async Task CheckDriverAfterUSBHasChanged()
        {
            try
            {
                if (_driver == null ||
                    !_driver.Connected ||
                    _driver.State.HasFlag(DVBTDriverStateEnum.Unknown) ||
                    _driver.State.HasFlag(DVBTDriverStateEnum.Disconnected))
                {
                    await SendConnectDriverRequest(_configuration.AppDriverType);
                } else
                {
                    // check driver state

                    var status = await _driver.CheckStatus();
                    if (!status)
                    {
                        await DisconnectDriver();
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Error while checking driver state");
            }
        }

        private void InitDriver()
        {
            switch (_configuration.AppDriverType)
            {
                case AppDriverTypeEnum.DVBT:

                    if (_configuration.TestingMode)
                    {
                        _driver = new TestTuneConnector(_loggingService);
                    }
                    else
                    {
                        if (_configuration.AllowRemoteVLC)
                        {
                            _driver = new RemoteVLCDriverConnector(_loggingService, _configuration.RemoteVLCIP, _configuration.RemoteVLCPort, _configuration.RemoteVLCPassword);
                        }
                        else
                        {
                            _driver = new DVBTDriverConnector(_loggingService);
                        }
                    }
                    break;
                case AppDriverTypeEnum.FM:

                    var fmDemodulator = new FMDemodulator(_loggingService);
                    fmDemodulator.Mono = _configuration.FMMono;
                    _demodulator = fmDemodulator;

                    var startupFreq = _configuration.FMFrequencyKHz*1000>=AudioTools.FMMinFreq && _configuration.FMFrequencyKHz * 1000 <= AudioTools.FMMaxFreq ? Convert.ToInt32(_configuration.FMFrequencyKHz * 1000) : AudioTools.FMMinFreq;

                    if (_configuration.TestingMode)
                    {
                        _driver = new RTLSDRTestDriverConnector(_loggingService, _demodulator, AppDriverTypeEnum.FM);
                    }
                    else if (_configuration.AllowRemoteSDR)
                    {
                        var sdrDriver = new RTLSDR.RTLSDRPCDriver(_loggingService);
                        sdrDriver.Settings.IP = _configuration.RemoteSDRIP;
                        sdrDriver.Settings.Port = _configuration.RemoteSDRPort;

                        _driver = new RTLSDRFMDriverConnector(_loggingService,
                                    sdrDriver,
                                    _demodulator, startupFreq);
                    }
                    else
                    {
                        var sdrDriver = _sdrDriverPlatformImplementation.GetRTLSDRDriver();
                        _driver = new RTLSDRFMDriverConnector(_loggingService,
                                    sdrDriver,
                                    _demodulator, startupFreq);
                    }

                    _demodulator.Start();
                    break;
                case AppDriverTypeEnum.DAB:
                    _demodulator = new DABProcessor(_loggingService);

                    var startupFr = _configuration.DABFrequencyKHz * 1000 >= AudioTools.DABMinFreq && _configuration.DABFrequencyKHz * 1000 <= AudioTools.DABMaxFreq ? Convert.ToInt32(_configuration.DABFrequencyKHz * 1000) : AudioTools.DABMinFreq;

                    if (_configuration.TestingMode)
                    {
                        _driver = new RTLSDRTestDriverConnector(_loggingService, _demodulator, AppDriverTypeEnum.DAB);
                    }
                    else if (_configuration.AllowRemoteSDR)
                    {
                        var sdrDriver = new RTLSDR.RTLSDRPCDriver(_loggingService);
                        sdrDriver.Settings.IP = _configuration.RemoteSDRIP;
                        sdrDriver.Settings.Port = _configuration.RemoteSDRPort;

                        _driver = new RTLSDRDABDriverConnector(_loggingService,
                        sdrDriver,
                        _demodulator, startupFr);
                    } else
                    {
                        _driver = new RTLSDRDABDriverConnector(_loggingService,
                            _sdrDriverPlatformImplementation.GetRTLSDRDriver(),
                            _demodulator, startupFr);
                    }

                    _demodulator.Start();
                    _driver.SetGain(_configuration.Gain,_configuration.GainValue);
                    //_driver.Tune(199360000, 0, 0);
                    break;
                default:
                    _driver = new TestTuneConnector(_loggingService);
                    break;
            }

            ResetRawAudioInput(keepEnabled: false);
            _driver.OnRawAudioDemodulated += OnRawAudioDemodulated;

            if (_demodulator != null)
            {
                _demodulator.OnDynamicLabelChanged += OnDynamicLabelChanged;
                _demodulator.OnSlideShowChanged += OnSlideShowChanged;
            }

            WeakReferenceMessenger.Default.Send(new DriverChangedMessage(_driver));
        }


        private void ResetRawAudioInput(bool keepEnabled = false)
        {
            BufferedVLCMediaInput? oldInput;
            bool stopNativePcm;
            lock (_rawAudioLock)
            {
                _rawAudioEnabled = keepEnabled;
                oldInput = _vlcRawAudioInput;
                _vlcRawAudioInput = null;
                stopNativePcm = _nativePcmActive;
                _nativePcmActive = false;
            }

            if (oldInput != null)
            {
                oldInput.Close();
                oldInput.ClearBuffer();
                oldInput.Dispose();
            }

            if (stopNativePcm)
            {
                _rawPcmPlayer.Stop();
            }
        }

        private static int GetActualFMSampleRate(int reportedSampleRate)
        {
            // RTLSDR.FM 1.5.3 FMDemodulator.LowPassWithMove decimates 1,000,000 Hz IQ by
            // Convert.ToInt32(1000000.0 / 96000.0 + 1.0) = 11 -> actual rate is 90,909 Hz.
            if (reportedSampleRate == 96000)
            {
                return (int)Math.Round((double)AudioTools.FMSampleRate / 11.0);
            }

            return reportedSampleRate;
        }

        private void ProcessAACAudioData(AACDataDemodulatedEventArgs ed)
        {
            try
            {
                if (!_rawAudioEnabled)
                    return;

                // Combine ADTS header and AAC payload into a single buffer before sending to the player/UDP.
                var adtsHeaderLength = ed.ADTSHeader?.Length ?? 0;
                var dataLength = ed.Data?.Length ?? 0;
                var adtsFrame = new byte[adtsHeaderLength + dataLength];
                if (ed.ADTSHeader != null)
                {
                    Buffer.BlockCopy(ed.ADTSHeader, 0, adtsFrame, 0, adtsHeaderLength);
                }
                if (ed.Data != null)
                {
                    Buffer.BlockCopy(ed.Data, 0, adtsFrame, adtsHeaderLength, dataLength);
                }

                BufferedVLCMediaInput input;
                Media? mediaToPlay = null;

                lock (_rawAudioLock)
                {
                    if (!_rawAudioEnabled)
                        return;

                    if (_vlcRawAudioInput == null)
                    {
                        _vlcRawAudioInput = new BufferedVLCMediaInput
                        {
                            MaxDataRequestSize = 8192u,
                            FrameAlignment = 1
                        };

                        var mediaOptions = new[]
                        {
                            ":demux=aac",
                            ":live-caching=200",
                            ":network-caching=0",
                            ":file-caching=200",
                            ":sout-mux-caching=0"
                        };

                        mediaToPlay = new Media(_LibVLC, _vlcRawAudioInput, mediaOptions);
                        _media = mediaToPlay;
                    }

                    input = _vlcRawAudioInput;
                }

                input.PushData(adtsFrame);

                if (mediaToPlay != null)
                {
                    _mediaPlayer?.Play(mediaToPlay);
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }


        private void ProcessPCMAudioData(DataDemodulatedEventArgs ed)
        {
            try
            {
                if (!_rawAudioEnabled || ed.AudioDescription == null)
                    return;

                if (UseNativePcmPlayer)
                {
                    lock (_rawAudioLock)
                    {
                        if (!_rawAudioEnabled)
                            return;

                        var channels = ed.AudioDescription.Channels > 0 ? ed.AudioDescription.Channels : (short)2;
                        var sampleRate = _driver?.DriverType == AppDriverTypeEnum.FM
                            ? GetActualFMSampleRate(ed.AudioDescription.SampleRate)
                            : ed.AudioDescription.SampleRate;

                        _rawPcmPlayer.EnsureStarted(sampleRate, channels);
                        _nativePcmActive = true;
                    }

                    _rawPcmPlayer.PushData(ed.Data);
                    return;
                }

                BufferedVLCMediaInput input;
                Media? mediaToPlay = null;

                lock (_rawAudioLock)
                {
                    if (!_rawAudioEnabled)
                        return;

                    if (_vlcRawAudioInput == null)
                    {
                        var channels = ed.AudioDescription.Channels > 0 ? ed.AudioDescription.Channels : (short)2;
                        var sampleRate = _driver?.DriverType == AppDriverTypeEnum.FM
                            ? GetActualFMSampleRate(ed.AudioDescription.SampleRate)
                            : ed.AudioDescription.SampleRate;

                        _vlcRawAudioInput = new BufferedVLCMediaInput
                        {
                            MaxDataRequestSize = 32768u,
                            FrameAlignment = channels * 2,
                            MaxQueuedChunks = 256
                        };

                        var mediaOptions = new[]
                        {
                            ":demux=rawaud",
                            $":rawaud-channels={channels}",
                            $":rawaud-samplerate={sampleRate}",
                            ":live-caching=600",
                            ":file-caching=600",
                            ":rawaud-fourcc=s16l"
                        };

                        mediaToPlay = new Media(_LibVLC, _vlcRawAudioInput, mediaOptions);
                        _media = mediaToPlay;
                    }

                    input = _vlcRawAudioInput;
                }

                input.PushData(ed.Data);

                if (mediaToPlay != null)
                {
                    _mediaPlayer?.Play(mediaToPlay);
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void OnSlideShowChanged(object? sender, EventArgs e)
        {
            if (_viewModel.PlayingChannel == null ||
                _viewModel.PlayingChannel.ChannelType == ChannelTypeEnum.SledovaniTV)
            {
                return;
            }

            if (e is SlideShowChangedEventArgs sse)
            {
                // download to cache!
                Task.Run(async () =>
                {
                    if (await _viewModel.AddDABSlideToCache(_viewModel.PlayingChannel, sse.Slide))
                    {
                        MainThread.BeginInvokeOnMainThread(async () =>
                        {
                            _viewModel.DB?.UpdateChannels(_viewModel.Channels);
                            _viewModel.PlayingChannel.NotifyChanges();
                            _viewModel.NotifyChannelChange();
                        });
                    }
                });
            }
        }

        private void OnDynamicLabelChanged(object sender, EventArgs e)
        {

            if (e is DynamicLabelChangedEventArgs dea)
            {
                var playingChannel = _viewModel.PlayingChannel;
                if (playingChannel == null ||
                    playingChannel.ChannelType == ChannelTypeEnum.SledovaniTV)
                {
                    return;
                }

                playingChannel.SetCurrentEvent(new EPGCurrentEvent()
                {
                     CurrentEventItem = new MPEGTS.EventItem()
                     {
                          EventId = 0,
                           EventName = dea.Label,
                            ServiceId = Convert.ToInt32(playingChannel.ProgramMapPID),
                             StartTime = DateTime.Now.Date,
                             FinishTime = DateTime.Now.Date.AddDays(1).AddSeconds(-1)
                     }
                });

                MainThread.BeginInvokeOnMainThread(() =>
                {
                    playingChannel.NotifyChanges();
                    _viewModel.NotifyChannelChange();
                });
            }

        }

        private void OnRawAudioDemodulated(object sender, EventArgs e)
        {
            if (_LibVLC == null)
                return;

            if (e is AACDataDemodulatedEventArgs ed)
            {
                if (ed.Data == null || ed.Data.Length == 0)
                {
                    return;
                }

                ProcessAACAudioData(ed);
            }
            else
            {
                if (e is DataDemodulatedEventArgs dd)
                {

                    if (dd.Data == null || dd.Data.Length == 0)
                    {
                        return;
                    }

                    ProcessPCMAudioData(dd);
                }
            }
        }

        private void OnRemoteMessageReceived(RemoteAccessService.RemoteAccessMessage message)
        {
            if (message == null)
                return;

            var senderFriendlyName = message.GetSenderFriendlyName();
            if (!_remoteDevicesConnected.Contains(senderFriendlyName))
            {
                _remoteDevicesConnected.Add(senderFriendlyName);
                var msg = "Remote device connected".Translated();
                if (!string.IsNullOrEmpty(senderFriendlyName))
                {
                    msg += $" ({senderFriendlyName})";
                }

                WeakReferenceMessenger.Default.Send(new ToastMessage(msg));
            }

            if (message.command == "keyDown")
            {
                WeakReferenceMessenger.Default.Send(new RemoteKeyPlatformActionMessage(message.commandArg1));
            }
            if (message.command == "sendText")
            {
                OnTextSent(message.commandArg1);
            }
        }

        private void RestartRemoteAccessService()
        {
            _loggingService.Info("RestartRemoteAccessService");

            try
            {

                if (_configuration.AllowRemoteAccessService)
                {
                    if (_remoteAccessService.IsBusy)
                    {
                        if (_remoteAccessService.ParamsChanged(_configuration.RemoteAccessServiceIP, _configuration.RemoteAccessServicePort, _configuration.RemoteAccessServiceSecurityKey))
                        {
                            _remoteAccessService.StopListening();
                            _remoteAccessService.SetConnection(_configuration.RemoteAccessServiceIP, _configuration.RemoteAccessServicePort, _configuration.RemoteAccessServiceSecurityKey);
                            _remoteAccessService.StartListening(OnRemoteMessageReceived, BaseViewModel.DeviceFriendlyName);
                        }
                    }
                    else
                    {
                        _remoteAccessService.SetConnection(_configuration.RemoteAccessServiceIP, _configuration.RemoteAccessServicePort, _configuration.RemoteAccessServiceSecurityKey);
                        _remoteAccessService.StartListening(OnRemoteMessageReceived, BaseViewModel.DeviceFriendlyName);
                    }
                }
                else
                {
                    _remoteAccessService.StopListening();
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void BuildFocusableItems()
        {
            _focusItems = new KeyboardFocusableItemList();

            _focusItems
                .AddItem(KeyboardFocusableItem.CreateFrom("DVBTTelevizorButton", new List<View>() { DVBTTelevizorButton }))
                .AddItem(KeyboardFocusableItem.CreateFrom("ChannelsListView", new List<View>() { ChannelsListView }))
                .AddItem(KeyboardFocusableItem.CreateFrom("QuickTuneButton", new List<View>() { QuickTuneButton }))
                .AddItem(KeyboardFocusableItem.CreateFrom("FilterButton", new List<View>() { FilterButton }))
                .AddItem(KeyboardFocusableItem.CreateFrom("DVBTDriverButton", new List<View>() { DVBTDriverButton }))
                .AddItem(KeyboardFocusableItem.CreateFrom("FMDABDriverButton", new List<View>() { FMDABDriverButton }))
                .AddItem(KeyboardFocusableItem.CreateFrom("EPGDetailGrid", new List<View>() { EPGDetailGrid }))
                .AddItem(KeyboardFocusableItem.CreateFrom("DriverStateButton", new List<View>() { DriverStateButton }))
                .AddItem(KeyboardFocusableItem.CreateFrom("TuneButton", new List<View>() { TuneButton }))
                .AddItem(KeyboardFocusableItem.CreateFrom("MenuButton", new List<View>() { MenuButton }))
                ;


            _focusItems.OnItemFocusedEvent += _focusItems_OnItemFocusedEvent;
        }

        public async Task FocusSelectedChannel()
        {
            _viewModel.NotifyChannelChange();

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                if (_viewModel.SelectedChannel == null)
                {
                    return;
                }

                try
                {
                    _viewModel.SelectedChannel.Focused = true;
                    _viewModel.SelectedChannel.NotifyChanges();

                    ChannelsListView.ScrollTo(_viewModel.SelectedChannel, ScrollToPosition.MakeVisible, false);

                    await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(0, 0, false);
                } catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            });
        }

        private void _focusItems_OnItemFocusedEvent(KeyboardFocusableItemEventArgs _args)
        {
            if (_focusItems.FocusedItemName == "ChannelsListView")
            {
                Task.Run(async () => await FocusSelectedChannel());
            }

            _viewModel.EPGDetailFocused = (_focusItems.FocusedItemName == "EPGDetailGrid");
        }

        protected override void OnSizeAllocated(double width, double height)
        {
            _loggingService.Debug($"OnSizeAllocated: {width}/{height}");

            base.OnSizeAllocated(width, height);

            if (_lastAllocatedSize.Width == width &&
                _lastAllocatedSize.Height == height)
            {
                // no size changed
                return;
            }

            if (width > height)
            {
                IsPortrait = false;
            }
            else
            {
                IsPortrait = true;
            }

            _lastAllocatedSize.Width = width;
            _lastAllocatedSize.Height = height;

            //_viewModel.NotifyToolBarChange();

            WeakReferenceMessenger.Default.Send(new ChangedSizeMessage(new Size(width, height)));

            RefreshGUI();
        }

        private void UpdateMenu()
        {
            var driverName = BaseViewModel.GetDVBTDriverShortName(_configuration.AppDriverType);

            if (IsPortrait)
            {
                DVBTTelevizorButton.BottomTitleText = "DVBT Televizor".Translated();
                DriverStateButton.BottomTitleText = "Driver".Translated();
                TuneButton.BottomTitleText = "Tune".Translated();
                MenuButton.BottomTitleText = "Menu".Translated();

                DVBTTelevizorButton.TopTitleText =
                DriverStateButton.TopTitleText =
                TuneButton.TopTitleText =
                MenuButton.TopTitleText = "";

            }
            else
            {
                DVBTTelevizorButton.TopTitleText = "DVBT Televizor".Translated();
                DriverStateButton.TopTitleText = "Driver".Translated();
                TuneButton.TopTitleText = "Tune".Translated();
                MenuButton.TopTitleText = "Menu".Translated();

                DVBTTelevizorButton.BottomTitleText =
                DriverStateButton.BottomTitleText =
                TuneButton.BottomTitleText =
                MenuButton.BottomTitleText = "";
            }
        }

        public void RefreshGUI()
        {
            if (!_refreshGUIEnabled)
                return;

            _loggingService.Debug("RefreshGUI");

            var videoAvailable = _viewModel?.PlayingChannel?.IsVideoAvailable() ?? true;

            if (!videoAvailable)
            {
                _loggingService.Debug("no video present");
            }

            MainThread.BeginInvokeOnMainThread(async () =>
            {
                try
                {
                    //await _semaphoreSlimForRefreshGUI.WaitAsync();

                    UpdateMenu();

                    AbsoluteLayout.SetLayoutFlags(VideoStackLayout, AbsoluteLayoutFlags.All);
                    AbsoluteLayout.SetLayoutFlags(NoVideoStackLayout, AbsoluteLayoutFlags.All);

                    //_loggingService.Debug($"PlayingState: {PlayingState}");

                    switch (PlayingState)
                    {
                        case PlayingStateEnum.Playing:

                            //MessagingCenter.Send(System.String.Empty, BaseViewModel.MSG_EnableFullScreen);
                            WeakReferenceMessenger.Default.Send(new ShowFullscreenMessage(true));

                            // VideoStackLayout must be visible before changing Layout
                            //VideoStackLayout.IsVisible = true;
                            //NoVideoStackLayout.IsVisible = false;

                            if (videoAvailable)
                            {
                                _viewModel.SetVideoStackLayoutvisible(true);
                                VideoStackLayout.IsVisible = true;
                                NoVideoStackLayout.IsVisible = false;
                            } else
                            {
                                _viewModel.SetVideoStackLayoutvisible(false);
                                VideoStackLayout.IsVisible = false;
                                NoVideoStackLayout.IsVisible = true;
                            }

                            ChannelsListView.IsVisible = false;
                            MainToolBar.IsVisible = false;

                            if (IsPortrait)
                            {
                                if (_viewModel.EPGDetailVisible)
                                {
                                    AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, EPGDetailGridPortraitPositionForPlay);
                                    //MainLayout.RaiseChild(EPGDetailGrid);

                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPlay);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPlay);

                                    LastVideoStackLayoutPosition = VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPlay;
                                }
                                else
                                {
                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, FullScreenVideoPosition);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, FullScreenVideoPosition);

                                    LastVideoStackLayoutPosition = FullScreenVideoPosition;
                                }
                            }
                            else
                            {
                                // landscape

                                if (_viewModel.EPGDetailVisible)
                                {
                                    AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, EPGDetailGridLandscapePositionForPlay);
                                    //MainLayout.RaiseChild(EPGDetailGrid);

                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPlay);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPlay);

                                    LastVideoStackLayoutPosition = VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPlay;
                                }
                                else
                                {
                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, FullScreenVideoPosition);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, FullScreenVideoPosition);

                                    LastVideoStackLayoutPosition = FullScreenVideoPosition;
                                }
                            }

                            //MainLayout.RaiseChild(VideoStackLayout);
                            //CheckStreamCommand.Execute(null);
                            //NoVideoStackLayout.IsVisible = false;

                            break;
                        case PlayingStateEnum.PlayingInPreview:

                            //NavigationPage.SetHasNavigationBar(this, false);
                            //VideoStackLayout.IsVisible = true;
                            //NoVideoStackLayout.IsVisible = false;

                            if (videoAvailable)
                            {
                                _viewModel.SetVideoStackLayoutvisible(true);
                                VideoStackLayout.IsVisible = true;
                                NoVideoStackLayout.IsVisible = false;
                            } else
                            {
                                _viewModel.SetVideoStackLayoutvisible(false);
                                VideoStackLayout.IsVisible = false;
                                NoVideoStackLayout.IsVisible = true;
                            }

                            ChannelsListView.IsVisible = true;
                            _viewModel.MainLayoutVisible = true;
                            MainToolBar.IsVisible = true;

                            if (!_configuration.Fullscreen)
                            {
                                WeakReferenceMessenger.Default.Send(new ShowFullscreenMessage(false));
                            }

                            if (IsPortrait)
                            {
                                if (_viewModel.EPGDetailVisible)
                                {
                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPreview);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPreview);
                                    AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, EPGDetailGridPortraitPositionForPreview);
                                    AbsoluteLayout.SetLayoutBounds(ChannelsListView, ChannelsListViewPortraitPositionWhenEPGDetailVisibleForPreview);

                                    LastVideoStackLayoutPosition = VideoStackLayoutPortraitPositionWhenEPGDetailVisibleForPreview;
                                }
                                else
                                {
                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, VideoStackLayoutPortraitPositionForPreview);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, VideoStackLayoutPortraitPositionForPreview);
                                    AbsoluteLayout.SetLayoutBounds(ChannelsListView, ChannelsListPortraitPositionForPreview);

                                    LastVideoStackLayoutPosition = VideoStackLayoutPortraitPositionForPreview;
                                }
                            }
                            else
                            {
                                AbsoluteLayout.SetLayoutBounds(ChannelsListView, ChannelsListViewLandscapePositionWhenEPGDetailVisibleForPreview);

                                if (_viewModel.EPGDetailVisible)
                                {
                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPreview);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPreview);
                                    AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, EPGDetailGridLandscapePositionForPreview);

                                    LastVideoStackLayoutPosition = VideoStackLayoutLandscapePositionWhenEPGDetailVisibleForPreview;
                                }
                                else
                                {
                                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, VideoStackLayoutLandscapePositionWhenEPGDetailNotVisibleForPreview);
                                    AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, VideoStackLayoutLandscapePositionWhenEPGDetailNotVisibleForPreview);

                                    LastVideoStackLayoutPosition = VideoStackLayoutLandscapePositionWhenEPGDetailNotVisibleForPreview;
                                }
                            }

                            //NoVideoStackLayout.IsVisible = false;
                            //CheckStreamCommand.Execute(null);

                            break;
                        case PlayingStateEnum.Stopped:

                            NavigationPage.SetHasNavigationBar(this, false);

                            //ChannelsListView.IsVisible = _viewModel.ChannelsListViewVisible;
                            ChannelsListView.IsVisible = true;
                            MainToolBar.IsVisible = true;

                            _viewModel.SetVideoStackLayoutvisible(null);
                            VideoStackLayout.IsVisible = false;
                            NoVideoStackLayout.IsVisible = false;

                            if (!_configuration.Fullscreen)
                            {
                                WeakReferenceMessenger.Default.Send(new ShowFullscreenMessage(false));
                            }

                            VideoStackLayout.IsVisible = false;
                            NoVideoStackLayout.IsVisible = false;

                            if (IsPortrait)
                            {
                                if (_viewModel.EPGDetailVisible)
                                {
                                    AbsoluteLayout.SetLayoutBounds(ChannelsListView, ChannelsListViewPortraitPositionWhenEPGDetailVisible);
                                    AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, EPGDetailGridPortraitPosition);
                                }
                                else
                                {
                                    AbsoluteLayout.SetLayoutBounds(ChannelsListView, ChannelsListViewPortraitPositionWhenEPGDetailNOTVisible);
                                }
                            }
                            else // landscape
                            {
                                if (_viewModel.EPGDetailVisible)
                                {
                                    AbsoluteLayout.SetLayoutBounds(ChannelsListView, ChannelsListViewLandscapePositionWhenEPGDetailVisibleForPreview);
                                    AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, EPGDetailGridLandscapePosition);
                                }
                                else
                                {
                                    AbsoluteLayout.SetLayoutBounds(ChannelsListView, ChannelsListViewPositionWhenEPGDetailNOTVisible);
                                }
                            }

                            AbsoluteLayout.SetLayoutBounds(VideoStackLayout, NoVideoStackLayoutPosition);
                            AbsoluteLayout.SetLayoutBounds(NoVideoStackLayout, NoVideoStackLayoutPosition);

                            LastVideoStackLayoutPosition = NoVideoStackLayoutPosition;

                            break;
                    }

                    if (_fixVideoNeeded && PlayingState != PlayingStateEnum.Stopped)
                    {
                        _fixVideoNeeded = false;
                        var isAudioOnlyRaw = _driver != null &&
                                             (_driver.DVBTDriverStreamType == DriverStreamTypeEnum.RAWPCMAudio ||
                                              _driver.DVBTDriverStreamType == DriverStreamTypeEnum.RAWAACAudio) &&
                                             _viewModel.PlayingChannel?.ChannelType != ChannelTypeEnum.SledovaniTV;
                        if (!isAudioOnlyRaw)
                        {
                            await FixVideo(true);
                        }
                    }

                    _loggingService.Info("RefreshGUI completed");

                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
                finally
                {
                    //_semaphoreSlimForRefreshGUI.Release();

                    UpdateVideoWindowPosition();
                }
            });
        }

        private void UpdateVideoWindowPosition()
        {
#if WINDOWS
            var bounds = VideoStackLayout.Bounds;
            WeakReferenceMessenger.Default.Send(new ChangedVideoPositionMessage(
                new Rect(bounds.X, bounds.Y, Math.Max(1, bounds.Width), Math.Max(1, bounds.Height))));
#endif
        }

        public PlayingStateEnum PlayingState
        {
            get
            {
                return _viewModel.PlayingState;
            }
            set
            {
                var oldValue = _viewModel.PlayingState;
                _viewModel.PlayingState = value;

                if (oldValue != value)
                {
                    RefreshGUI();
                    if (value == PlayingStateEnum.Stopped)
                    {
                        WeakReferenceMessenger.Default.Send(new StopPlayInBackgroundNotificationMessage(null));
                    }
                }
            }
        }

        private async Task AutoPlay()
        {
            await Task.Delay(5000);

            _loggingService.Debug("AutoPlay");

            if ((System.String.IsNullOrWhiteSpace(_configuration.AutoPlayedChannelUniqueID)) ||
                (_configuration.AutoPlayedChannelUniqueID == Channel.GetDefaultUniqueIdentifier("")))
            {
                return;
            }

            var lastId = Channel.GetDefaultUniqueIdentifier("last");
            if (_configuration.AutoPlayedChannelUniqueID == Channel.GetDefaultUniqueIdentifier("last"))
            {
                // last channel
                await ActionPlay();
            } else
            {
                var ch = _viewModel.GetChannelByUniqueidentifier(_configuration.AutoPlayedChannelUniqueID);
                if (ch == null)
                {
                    return;
                }
                _viewModel.SelectedChannel = ch;
                await ActionPlay(ch);
            }
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
            _loggingService.Debug("OnAppearing");

            try
            {
                if (PlayingState != PlayingStateEnum.Stopped)
                {
                    await FixVideo(true);
                }
                else
                {
                    SetFixVideNeeded();
                }

                if (_firstAppearing)
                {
                    _firstAppearing = false;

                    if (_configuration.Fullscreen)
                    {
                        WeakReferenceMessenger.Default.Send(new ShowFullscreenMessage(true));
                    }

                    InitializeVLC();
                    await _viewModel.RefreshChannels();

                    if (_viewModel.Channels.Count > 0)
                    {
                        _focusItems.FocusItem("ChannelsListView");
                    }
                    else
                    {
                        _focusItems.FocusItem("QuickTuneButton");
                    }

                    if (!_autostarted)
                    {
                        await AutoStart();
                    }

                    await AutoPlay();
                }
                else
                {
                    if (_demodulator is FMDemodulator fmDemod)
                    {
                        fmDemod.Mono = _configuration.FMMono;
                    }

                    if (PlayingState == PlayingStateEnum.Stopped && _rawAudioEnabled)
                    {
                        ResetRawAudioInput(keepEnabled: false);
                    }

                    await _viewModel.RefreshChannels();
                }

                _focusItems.DeFocusAll();
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "MainPage.OnAppearing");
            }
        }

        private async Task DisconnectDriver()
        {
            ResetRawAudioInput(keepEnabled: false);
            if (videoView?.MediaPlayer != null && videoView.MediaPlayer.IsPlaying)
            {
                CallWithTimeout(delegate
                {
                    videoView.MediaPlayer.Stop();
                });
            }
            if (_driver != null)
            {
                _driver.OnRawAudioDemodulated -= OnRawAudioDemodulated;
                if (_demodulator != null)
                {
                    _demodulator.OnDynamicLabelChanged -= OnDynamicLabelChanged;
                    _demodulator.OnSlideShowChanged -= OnSlideShowChanged;
                    _demodulator.Stop();
                }
                await _viewModel.DisconnectDriver();
                _driver = null;
            }
        }

        private async Task SendConnectDriverRequest(AppDriverTypeEnum appDriverType)
        {
            _loggingService.Info($"Sending connect message to appDriverType {appDriverType}");

            try
            {
                if (PlayingState != PlayingStateEnum.Stopped)
                {
                    await ActionStop(true);
                }

                if (_driver != null)
                {
                    if (_driver.Connected)
                    {
                        await DisconnectDriver();
                        await Task.Delay(2000); // wait for driver to disconnect
                    }
                }

                if (_configuration.AppDriverType != appDriverType)
                {
                    _configuration.AppDriverType = appDriverType;
                }

                InitDriver();

                switch (appDriverType)
                {
                    case AppDriverTypeEnum.DVBT:

                        if (_configuration.TestingMode)
                        {
                            WeakReferenceMessenger.Default.Send(new DVBTDriverTestConnectMessage(string.Empty));
                        }
                        else
                        {
                            if (_configuration.AllowRemoteVLC)
                            {
                                WeakReferenceMessenger.Default.Send(new DriverHasBeenConnectedMessage(new DVBTDriverConfiguration()
                                {
                                    DeviceName = "Remote VLC driver",
                                    ControlPort = 1234,
                                    TransferPort = 1235,
                                    PublicDirectory = new PublicDirectoryProvider().GetPublicDirectoryPath()
                                }));
                            }
                            else
                            {
                                WeakReferenceMessenger.Default.Send(new DVBTDriverConnectAndroidMessage("Connect"));
                            }
                        }
                        break;

                    case AppDriverTypeEnum.FM:

                        var cfg = new RTLSDR.DriverSettings()
                        {
                            Port = _configuration.SDRDriverPort,
                            Streamport = _configuration.SDRDriverStreamPort,
                            SDRSampleRate = AudioTools.FMSampleRate
                        };

                        if (_configuration.TestingMode)
                        {
                            WeakReferenceMessenger.Default.Send(new DriverHasBeenConnectedMessage(new DVBTDriverConfiguration()
                            {
                                DeviceName = "rtl_sdr FM test",
                                ControlPort = 1234,
                                TransferPort = 1235,
                                PublicDirectory = new PublicDirectoryProvider().GetPublicDirectoryPath()
                            }));
                        }
                        else if (_configuration.AllowRemoteSDR)
                        {
                            WeakReferenceMessenger.Default.Send(new DriverHasBeenConnectedMessage(new DVBTDriverConfiguration()
                            {
                                DeviceName = $"rtl_tcp FM on {_configuration.RemoteSDRIP}",
                                ControlPort = _configuration.RemoteSDRPort,
                                TransferPort = 1235,
                                PublicDirectory = new PublicDirectoryProvider().GetPublicDirectoryPath()
                            }));
                        }
                        else
                        {
                            WeakReferenceMessenger.Default.Send(new RTLSDRDriverConnectMessage(cfg));
                        }

                        break;


                    case AppDriverTypeEnum.DAB:

                        var DABcfg = new RTLSDR.DriverSettings()
                        {
                            Port = _configuration.SDRDriverPort,
                            Streamport = _configuration.SDRDriverStreamPort,
                            SDRSampleRate = AudioTools.DABSampleRate
                        };

                        if (_configuration.TestingMode)
                        {
                            WeakReferenceMessenger.Default.Send(new DriverHasBeenConnectedMessage(new DVBTDriverConfiguration()
                            {
                                DeviceName = "rtl_sdr DAB test",
                                ControlPort = 1234,
                                TransferPort = 1235,
                                PublicDirectory = new PublicDirectoryProvider().GetPublicDirectoryPath()
                            }));
                        }
                        else if (_configuration.AllowRemoteSDR)
                        {
                            WeakReferenceMessenger.Default.Send(new DriverHasBeenConnectedMessage(new DVBTDriverConfiguration()
                            {
                                DeviceName = $"rtl_tcp DAB on {_configuration.RemoteSDRIP}",
                                ControlPort = _configuration.RemoteSDRPort,
                                TransferPort = 1235,
                                PublicDirectory = new PublicDirectoryProvider().GetPublicDirectoryPath()
                            }));
                        }
                        else
                        {

                            WeakReferenceMessenger.Default.Send(new RTLSDRDriverConnectMessage(DABcfg));
                        }
                        break;
                }
            } catch (Exception ex)
            {
                _loggingService.Error(ex, "Error while sending connect driver request");
            }
            finally
            {
                _viewModel.UpdateDriverState();
            }
        }

        protected override void OnDisappearing()
        {
            base.OnDisappearing();
        }

        private void InitializeVLC()
        {
            try
            {
                _loggingService.Info("Initializing LibVLC");

                var options = new string[]
                {
                    "--avcodec-hw=any",
                    "--file-caching=3000",     // local files/streams
                    "--network-caching=3000",   // DVB/UDP/HTTP streams
                    "--live-caching=3000"
                };

                _LibVLC = new LibVLC(options);

                _mediaPlayer = new LibVLCSharp.Shared.MediaPlayer(_LibVLC);
                videoView.MediaPlayer = _mediaPlayer;

                //debug video
                /*
                var media = new Media(_LibVLC, new Uri("/storage/emulated/0/Android/media/net.petrjanousek.DVBTTelevizor/DVBT-MPEGTS-514MHz-2023-08-15-23-13-38.ts"));
                _mediaPlayer.Media = media;
                _mediaPlayer.Play();
                */
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Error while initializing VLC");
            }
        }

        private async void TuneButton_Clicked(object sender, EventArgs e)
        {
            await ShowPage<TuningDriverPage>();
        }

        private async void FilterButton_Clicked(object sender, EventArgs e)
        {
            await ShowPage<FilterPage>();
        }

        private void DriverButton_Clicked(object sender, EventArgs e)
        {
            // Handled elsewhere or placeholder
        }

        private void SwipeGestureRecognizer_Swiped(object sender, SwipedEventArgs e)
        {
            // Default swipe handler intentionally left blank
        }

        private void VideoSwiped_Left(object sender, SwipedEventArgs e)
        {
            Task.Run(async () =>
            {
                await ActionStop(true);
            });
        }

        private void VideoSwiped_Right(object sender, SwipedEventArgs e)
        {
            Task.Run(async () =>
            {
                await ActionStop(false);
            });
        }

        private async Task ActionOK(bool longPress)
        {
            _loggingService.Debug($"ActionOK");

            switch (_focusItems.FocusedItemName)
            {
                case "ChannelsListView":

                    if (longPress)
                    {
                        _viewModel.MenuVisible = !_viewModel.MenuVisible;
                        return;
                    }

                    if (_viewModel.PlayingState == PlayingStateEnum.Playing)
                    {
                        VideoStackLayout_Tapped(this, new TappedEventArgs(null));
                        return;
                    }

                    await Task.Run(async () =>
                    {
                        await ActionPlay();
                    });
                    break;
                case "SettingsButton":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        SettingsButton_Clicked(this, new EventArgs());
                    });
                    break;
                case "TuneButton":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        TuneButton_Clicked(this, new EventArgs());
                    });
                    break;
                case "FilterButton":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        FilterButton_Clicked(this, new EventArgs());
                    });
                    break;

                case "DVBTTelevizorButton":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        DVBTTelevizorButton_Clicked(this, new EventArgs());
                    });
                    break;
                case "MenuButton":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        MenuButton_Clicked(this, new EventArgs());
                    });
                    break;
                case "DriverStateButton":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        DriverStateButton_Clicked(this, new EventArgs());
                    });
                    break;
                case "QuickTuneButton":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        TuneButton_Clicked(this, new EventArgs());
                    });
                    break;
                case "EPGDetailGrid":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await EPGMenu_Tapped();
                    });
                    break;
            }
        }

        public async Task ActionBack(bool longPress)
        {
            _loggingService.Debug($"ActionBack");

            switch (PlayingState)
            {
                case PlayingStateEnum.Playing:

                    if (_viewModel.EPGDetailEnabled)
                    {
                        _viewModel.EPGDetailEnabled = false;
                    }
                    else
                    {
                        await ActionStop(false);
                    }
                    break;

                case PlayingStateEnum.PlayingInPreview:
                    await ActionStop(false);
                    break;
                case PlayingStateEnum.Stopped:

                    if ((_lastBackPressedTime == DateTime.MinValue) || ((DateTime.Now - _lastBackPressedTime).TotalSeconds > 3))
                    {
                        if (longPress)
                        {
                            WeakReferenceMessenger.Default.Send(new QuitAppMessage(null));
                            return;
                        }

                        WeakReferenceMessenger.Default.Send(new ToastMessage($"Press once again for exit".Translated()));
                        _lastBackPressedTime = DateTime.Now;
                    }
                    else
                    {
                        WeakReferenceMessenger.Default.Send(new QuitAppMessage(null));
                    }

                    break;
            }
        }


        public async Task ActionRight()
        {
            _loggingService.Debug($"ActionRight");

            if (_viewModel.PlayingState != PlayingStateEnum.Playing)
            {
                if ((_focusItems.FocusedItemName == "ChannelsListView") &&
                    (_viewModel.SelectedChannel != null))
                {
                    _viewModel.SelectedChannel.Focused = false;
                    _viewModel.SelectedChannel.NotifyChanges();
                }
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    _focusItems.FocusNextItem(true);

                    if (_focusItems.FocusedItem != null && _focusItems.FocusedItem.Name == "ChannelsListView")
                    {
                        if (_viewModel.AnyChannelExist.HasValue && !_viewModel.AnyChannelExist.Value)
                        {
                            // skip empty channels list
                            _focusItems.FocusNextItem(true);
                        }
                    }
                });
            } else
            {
                // right when playing:

                if (!_viewModel.EPGDetailEnabled)
                {
                    _viewModel.EPGDetailEnabled = true;
                } else
                {
                    if (_focusItems.FocusedItemName == "EPGDetailGrid")
                    {
                        _focusItems.DeFocusAll();
                    } else
                    {
                        _focusItems.FocusItem("EPGDetailGrid");
                    }
                }
            }
        }

        public async Task ActionLeft()
        {
            _loggingService.Debug($"ActionLeft");

            if (_viewModel.PlayingState != PlayingStateEnum.Playing)
            {
                if ((_focusItems.FocusedItemName == "ChannelsListView") && (_viewModel.SelectedChannel != null))
                {
                    _viewModel.SelectedChannel.Focused = false;
                    _viewModel.SelectedChannel.NotifyChanges();
                }

                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    _focusItems.FocusPreviousItem(true);

                    if (_focusItems.FocusedItem != null && _focusItems.FocusedItem.Name == "ChannelsListView")
                    {
                        if (_viewModel.AnyChannelExist.HasValue && !_viewModel.AnyChannelExist.Value)
                        {
                            // skip empty channels list
                            _focusItems.FocusPreviousItem(true);
                        }
                    }
                });
            } else
            {
                if (_lastPlayedChannels != null &&
                    _lastPlayedChannels[0] != _viewModel.SelectedChannel)
                {
                    _viewModel.SelectedChannel = _lastPlayedChannels[0];
                    await ActionPlay();
                }
            }
        }

        public async Task ActionDown(bool jump = false)
        {
            _loggingService.Debug($"ActionDown");

            if (_viewModel.PlayingState != PlayingStateEnum.Playing)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    if ((new List<string>() { null, "DVBTTelevizorButton", "DriverStateButton", "TuneButton", "MenuButton" }).Contains(_focusItems.FocusedItemName) &&
                    _viewModel.ChannelsListViewVisible)
                    {
                        _focusItems.FocusItem("ChannelsListView");
                    }
                    else if (_focusItems.FocusedItemName == "ChannelsListView")
                    {
                        _viewModel.SelectNextChannel(jump);
                        await FocusSelectedChannel();
                    }
                    else if (_focusItems.FocusedItemName == "EPGDetailGrid")
                    {
                        // scroll down
                        await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(
                            SelectedChannelEPGDescriptionScrollView.ScrollX,
                            SelectedChannelEPGDescriptionScrollView.ScrollY + 50, false);
                    }
                    else
                    {
                        _focusItems.FocusNextItem(true);

                        if (_focusItems.FocusedItem != null && _focusItems.FocusedItem.Name == "ChannelsListView")
                        {
                            if (_viewModel.AnyChannelExist.HasValue && !_viewModel.AnyChannelExist.Value)
                            {
                                // skip empty channels list
                                _focusItems.FocusNextItem(true);
                            }
                        }
                    }
                });
            }
            else
            {
                if (_viewModel.EPGDetailEnabled && _focusItems.FocusedItemName == "EPGDetailGrid")
                {
                    // scroll down
                    await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(
                        SelectedChannelEPGDescriptionScrollView.ScrollX,
                        SelectedChannelEPGDescriptionScrollView.ScrollY + 50, false);
                }
                else
                {
                    _viewModel.SelectNextChannel(jump);
                    await ActionPlay();
                }
            }
        }

        public async Task ActionUp(bool jump = false)
        {
            _loggingService.Debug($"ActionUp");

            if (_viewModel.PlayingState != PlayingStateEnum.Playing)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    if ((new List<string>() { null, "DVBTTelevizorButton", "DriverStateButton", "TuneButton", "MenuButton" }).Contains(_focusItems.FocusedItemName) &&
                    _viewModel.ChannelsListViewVisible)
                    {
                        _focusItems.FocusItem("ChannelsListView");
                    }
                    else if (_focusItems.FocusedItemName == "ChannelsListView")
                    {
                        _viewModel.SelectPreiousChannel(jump);
                        await FocusSelectedChannel();
                    }
                    else if (_focusItems.FocusedItemName == "EPGDetailGrid")
                    {
                        // scroll up
                        await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(
                            SelectedChannelEPGDescriptionScrollView.ScrollX,
                            SelectedChannelEPGDescriptionScrollView.ScrollY - (jump ? 3 : 1) * 50, false);
                    }
                    else
                    {
                        _focusItems.FocusPreviousItem(true);

                        if (_focusItems.FocusedItem != null && _focusItems.FocusedItem.Name == "ChannelsListView")
                        {
                            if (_viewModel.AnyChannelExist.HasValue && !_viewModel.AnyChannelExist.Value)
                            {
                                // skip empty channels list
                                _focusItems.FocusPreviousItem(true);
                            }
                        }
                    }
                });
            } else
            {
                if (_viewModel.EPGDetailEnabled && _focusItems.FocusedItemName == "EPGDetailGrid")
                {
                    // scroll up
                    await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(
                        SelectedChannelEPGDescriptionScrollView.ScrollX,
                        SelectedChannelEPGDescriptionScrollView.ScrollY - (jump ? 3 : 1) * 50, false);
                }
                else
                {
                    _viewModel.SelectPreiousChannel(jump);
                    await ActionPlay();
                }
            }
        }

        public async Task ActionStop(bool force)
        {
            _loggingService.Debug($"ActionStop (Force: {force}, PlayingState: {PlayingState})");

            if ((_driver == null) || (PlayingState == PlayingStateEnum.Stopped))
                return;

            // do not check _media or videoView.MediaPlayer.IsPlaying: in case of no signal is MediaPlayer stopped
            if (videoView == null || videoView.MediaPlayer == null)
                return;

            if (!force && (PlayingState == PlayingStateEnum.Playing))
            {
                PlayingState = PlayingStateEnum.PlayingInPreview;
                _viewModel.EPGDetailEnabled = true;
             }
            else
            {
                ResetRawAudioInput(keepEnabled: false);

                CallWithTimeout(delegate
                {
                    videoView.MediaPlayer.Stop();

                    if (_viewModel.RecordingChannel == null)
                    {
                        if (_viewModel.PlayingChannel != null &&
                        _viewModel.PlayingChannel.ChannelType != ChannelTypeEnum.SledovaniTV)
                        {
                            _driver.Stop();
                        }
                    }
                });

                PlayingState = PlayingStateEnum.Stopped;

                _lastActionPlayTime = DateTime.MinValue;

                _viewModel.PlayingChannelAspect = new Size(-1, -1);

                if (_viewModel.PlayingChannel != null)
                {
                    _viewModel.PlayingChannel.Subtitles.Clear();
                    _viewModel.PlayingChannel.AudioTracks.Clear();
                }

                _viewModel.PlayingChannel = null;
            }

            //_focusItems.DeFocusAll();

            var doNotAutomaticallyShowEPGDetail = _viewModel.DoNotAutomaticallyShowEPGDetail;
            _viewModel.DoNotAutomaticallyShowEPGDetail = true;
            _focusItems.FocusItem("ChannelsListView");
            await FocusSelectedChannel();
            _viewModel.DoNotAutomaticallyShowEPGDetail = doNotAutomaticallyShowEPGDetail;
       }

        public async Task ActionRecord(Channel channel = null)
        {
            _loggingService.Debug($"ActionRecord");

            if (_driver == null)
            {
                return;
            }

            try
            {
                if (channel == null)
                    channel = _viewModel.SelectedChannel;

                if (channel == null)
                    return;

                if (channel.ChannelType != ChannelTypeEnum.SledovaniTV && !_driver.Connected)
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage($"Record failed - device not connected".Translated()));
                    return;
                }

                _loggingService.Debug($"recording channel: {channel.Name} ({channel.Number})");

                if (PlayingState == PlayingStateEnum.Playing)
                {
                    if (_viewModel.PlayingChannel != channel)
                    {
                        // playing different channel
                        await ActionStop(true);
                        await ActionPlay(channel);
                    }
                }
                else
                {
                    await ActionPlay(channel);
                }

                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    _viewModel.RecordingChannel = channel;
                });

                if (_viewModel.RecordingChannel.ChannelType != ChannelTypeEnum.SledovaniTV)
                {
                    _driver.StartRecording(_configuration.OutputDirectory);
                } else
                {
                    _viewModel.SledovaniTVStartRecording();
                }

                var playStreamInfo = new PlayStreamInfo()
                {
                    Channel = channel,
                    CurrentEvent = await _viewModel.GetChannelEPG(channel)
                };

                WeakReferenceMessenger.Default.Send(new ShowRecordNotificationMessage(playStreamInfo));
                WeakReferenceMessenger.Default.Send(new ToastMessage("Recording started".Translated()));

                _viewModel.NotifyChannelChange();
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        public async Task ActionStopRecord()
        {
            _loggingService.Debug($"ActionStopRecord");

            if (_driver == null)
            {
                return;
            }

            if (_viewModel.RecordingChannel == null)
                return;

            try
            {
                string? fName = null;

                if (_viewModel.RecordingChannel.ChannelType != ChannelTypeEnum.SledovaniTV)
                {
                    fName = _driver.RecordFileName;

                    if (_driver.Recording)
                    {
                        _driver.StopRecording();
                    }

                    if (PlayingState == PlayingStateEnum.Stopped)
                    {
                        await _driver.Stop();
                    }
                }

                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    _viewModel.RecordingChannel = null;
                });

                WeakReferenceMessenger.Default.Send(new StopRecordNotificationMessage(null));
                WeakReferenceMessenger.Default.Send(new ToastMessage("Recording stopped".Translated()));

                _viewModel.NotifyChannelChange();

                if (fName != null)
                {
                    await Share.RequestAsync(new ShareFileRequest
                    {
                        Title = "Share record".Translated(),
                        File = new ShareFile(fName)
                    });
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private bool CanPlay(Channel? channel = null)
        {
            if (_viewModel.RecordingChannel != null && _viewModel.RecordingChannel != channel)
            {
                WeakReferenceMessenger.Default.Send(new ToastMessage("Playing {0} failed (recording in progress)".Translated(channel.Name)));
                return false;
            }

            if (channel.NonFree)
            {
                WeakReferenceMessenger.Default.Send(new ToastMessage("Playing {0} failed (non free channel)".Translated(channel.Name)));
                return false;
            }

            if (channel.ChannelType == ChannelTypeEnum.SledovaniTV)
            {
                // no driver check needed
                return true;
            }

            // TODO : DVBT/RTLSDDR driver installation check


            AppDriverTypeEnum? driverToChange = null;
            if ((channel.ChannelType == ChannelTypeEnum.FM) && (_driver.DriverType != TV.AppDriverTypeEnum.FM))
            {
                // need to change driver
                driverToChange = AppDriverTypeEnum.FM;
            }
            if ((channel.ChannelType == ChannelTypeEnum.DAB) && (_driver.DriverType != TV.AppDriverTypeEnum.DAB))
            {
                // need to change driver
                driverToChange = AppDriverTypeEnum.DAB;
            }
            if ((channel.ChannelType == ChannelTypeEnum.DVBT ||
                channel.ChannelType == ChannelTypeEnum.DVBT2) &&
                (_driver.DriverType != TV.AppDriverTypeEnum.DVBT))
            {
                // need to change driver
                driverToChange = AppDriverTypeEnum.DVBT;
            }

            if (driverToChange != null)
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    _appMenu.ShowConfirmChangeDriverMenu
                    (_driver, driverToChange);
                });

                return false;
            }

            if ( !(_driver.Connected || _driver.State.HasFlag(DVBTDriverStateEnum.Connected)))
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    _appMenu.ShowRetryPlayMenu(_driver, channel.UniqueIdentifier);
                });
                return false;
            }

            return true;
        }

        public async Task ActionPlay(Channel? channel = null)
        {
            _loggingService.Debug($"ActionPlay");

            try
            {
                if (_driver == null)
                {
                    return;
                }

                if (channel == null)
                {
                    channel = _viewModel.SelectedChannel;
                }

                if (channel == null)
                {
                    return;
                }

                _loggingService.Debug($"playing: {channel.Name} ({channel.Number})");

                if (!CanPlay(channel))
                {
                    return;
                }

                long? signalStrengthPercentage = null;

                var shouldDriverPlay = true;
                var shouldMediaPlay = true;
                var shouldMediaStop = false;

                // just playing  ?
                if (PlayingState != PlayingStateEnum.Stopped)
                {
                    if (_viewModel.PlayingChannel != channel)
                    {
                        // playing different channel
                        shouldMediaPlay = true;
                        shouldDriverPlay = true;
                        shouldMediaStop = true;
                    }
                    else
                    {
                        // playing the same channel
                        shouldDriverPlay = false;
                        shouldMediaPlay = false;
                        shouldMediaStop = false;
                    }
                }
                else
                {
                    if (_viewModel.RecordingChannel == channel)
                    {
                        shouldMediaPlay = true;
                        shouldDriverPlay = false;
                        shouldMediaStop = false;
                    }
                    else
                    {
                        shouldMediaPlay = true;
                        shouldDriverPlay = true;
                        shouldMediaStop = false;
                    }
                }

                _viewModel.EPGDetailEnabled = false;

                var tuneNeeded = true;
                // tuning only when changing frequency, bandwidth or DVBTType
                if (_viewModel.PlayingChannel != null &&
                    _viewModel.PlayingChannel.Frequency == channel.Frequency &&
                    _viewModel.PlayingChannel.Bandwdith == channel.Bandwdith &&
                    _viewModel.PlayingChannel.ChannelType == channel.ChannelType)
                {
                    tuneNeeded = false;
                }

                _viewModel.PlayingChannel = channel;

                PlayingState = PlayingStateEnum.Playing;

                _refreshGUIEnabled = false;
                _checkStreamEnabled = false;

                if (shouldMediaStop && (videoView.MediaPlayer.IsPlaying || _nativePcmActive))
                {
                    //await _driver.Stop(); // setting no PID
                    ResetRawAudioInput(keepEnabled: false);

                    if (videoView.MediaPlayer.IsPlaying)
                    {
                        CallWithTimeout(delegate
                        {
                            _loggingService.Debug("Stopping Media player");
                            videoView.MediaPlayer.Stop();
                        });
                    }
                }

                if (channel.ChannelType == ChannelTypeEnum.SledovaniTV)
                {
                    // no driver tuning needed; stop any active SDR/TV driver stream and raw audio input
                    shouldDriverPlay = false;
                    if (shouldMediaPlay)
                    {
                        ResetRawAudioInput(keepEnabled: false);
                        if (_viewModel.RecordingChannel == null)
                        {
                            CallWithTimeout(delegate
                            {
                                _driver.Stop();
                            });
                        }
                    }
                }
                else if (shouldMediaPlay &&
                    (_driver.DVBTDriverStreamType == DriverStreamTypeEnum.RAWPCMAudio ||
                     _driver.DVBTDriverStreamType == DriverStreamTypeEnum.RAWAACAudio))
                {
                    if (_demodulator is FMDemodulator fmDemod)
                    {
                        fmDemod.Mono = _configuration.FMMono;
                    }
                    ResetRawAudioInput(keepEnabled: true);
                }

                if (shouldDriverPlay)
                {
                    if (tuneNeeded)
                    {
                        WeakReferenceMessenger.Default.Send(new ToastMessage("Tuning {0} ....".Translated(channel.FrequencyShortLabel)));

                        var clearDriver = _driver.LastTunedFreq != channel.Frequency;

                        var tunedRes = await _driver.TuneEnhanced(channel.Frequency, channel.Bandwdith, (int)channel.ChannelType, false);

                        await _driver.GetStatus(); // for refreshing signal percents

                        if (clearDriver)
                        {
                            _driver.Clear();
                        }

                        if (tunedRes.Result != DVBTDriverSearchProgramResultEnum.OK)
                        {
                            var msg = "";

                            switch (tunedRes.Result)
                            {
                                case DVBTDriverSearchProgramResultEnum.NoSignal:
                                    msg = "No signal".Translated();
                                    WeakReferenceMessenger.Default.Send(new ToastMessage("No signal".Translated()));
                                    break;
                                default:
                                    msg = "Playing failed".Translated();
                                    break;
                            }

                            if (channel.ChannelType == ChannelTypeEnum.DAB)
                            {
                                msg += "...";
                            }

                            WeakReferenceMessenger.Default.Send(new ToastMessage(msg));

                            ResetRawAudioInput(keepEnabled: false);
                            _viewModel.PlayingChannel = null;
                            _refreshGUIEnabled = true;
                            PlayingState = PlayingStateEnum.Stopped;
                            return;
                        }

                        signalStrengthPercentage = tunedRes.SignalState.rfStrengthPercentage;
                    }

                    var cachedPIDs = _viewModel.DB.GetChannelPIDs(channel.UniqueIdentifier);
                    //var cachedPIDs = new List<long>();

                    if (cachedPIDs != null &&
                        cachedPIDs.Count > 0)
                    {
                        var setPIDres = await _driver.SetPIDs(cachedPIDs);

                        if (!setPIDres.SuccessFlag)
                        {
                            WeakReferenceMessenger.Default.Send(new ToastMessage("Playing failed".Translated()));
                            _viewModel.PlayingChannel = null;
                            _refreshGUIEnabled = true;
                            PlayingState = PlayingStateEnum.Stopped;
                            return;
                        }
                    }
                    else
                    {
                        var setupPIDsRes = await _driver.SetupChannelPIDs(channel.ProgramMapPID, false);

                        if (setupPIDsRes.Result != DVBTDriverSearchProgramResultEnum.OK)
                        {
                            WeakReferenceMessenger.Default.Send(new ToastMessage("Playing failed".Translated()));
                            _viewModel.PlayingChannel = null;
                            _refreshGUIEnabled = true;
                            PlayingState = PlayingStateEnum.Stopped;
                            return;
                        }

                      _viewModel.DB.AddChannelPIDs(channel.UniqueIdentifier, setupPIDsRes.PIDs);
                    }

                    // in case of play DAB channel, remember the service number for the tim ethe signal s up
                    if ((channel.ChannelType == ChannelTypeEnum.DAB) &&
                        (_demodulator is DABProcessor ds))
                    {
                        ds.SetProcessingService(Convert.ToInt32(channel.ProgramMapPID));
                    }

                    _driver.StartStream();

                    _lastActionPlayTime = DateTime.Now;
                }

                if (shouldMediaPlay)
                {
                    if (channel.ChannelType == ChannelTypeEnum.SledovaniTV ||
                        (_driver.DVBTDriverStreamType != DriverStreamTypeEnum.RAWPCMAudio &&
                         _driver.DVBTDriverStreamType != DriverStreamTypeEnum.RAWAACAudio))
                    {
                        _media = null;
                    }

                    if (channel.ChannelType == ChannelTypeEnum.SledovaniTV)
                    {
                        _media = new Media(_LibVLC, channel.Url, FromType.FromLocation);
                    }
                    else
                    {
                        switch (_driver.DVBTDriverStreamType)
                        {
                            case DriverStreamTypeEnum.UDP:
                                _media = new Media(_LibVLC, _driver.StreamUrl, FromType.FromLocation);
                                break;
                            case DriverStreamTypeEnum.Stream:
                                _media = new Media(_LibVLC, new StreamMediaInput(_driver.VideoStream), EmptyMediaOptions);
                                break;
                            case DriverStreamTypeEnum.RAWPCMAudio:

                                break;
                            case DriverStreamTypeEnum.RAWAACAudio:

                                break;
                            case DriverStreamTypeEnum.None:
                                break;
                        }
                    }

                    if (_media != null)
                    {
                        _media.AddOption(":fullscreen");
                        _media.AddOption(":avcodec-hw=any");

                        _media.AddOption(new MediaConfiguration()
                        {
                            EnableHardwareDecoding = true
                        });

                        CallWithTimeout(delegate
                        {
                            videoView.MediaPlayer.Play(_media);

                            /* Video is fixed in RefreshGUI
                            Task.Run(async () =>
                            {
                                // When user visits some page and return back, video is only black screen
                                // calls fix video will re-attach the video and set correct video position
                                await FixVideo(false);
                            });
                            */

                        }, 350);
                    }

                    if (!System.String.IsNullOrWhiteSpace(channel.SelectedAudioTrack))
                    {
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(3500); // wait for CheckStream

                            int trackId;
                            if (int.TryParse(channel.SelectedAudioTrack, out trackId))
                            {
                                SetAudio($"setAudio:{trackId}");
                            }
                        });
                    }

                    if (!System.String.IsNullOrWhiteSpace(channel.SelectedSubtitle))
                    {
                        _ = Task.Run(async () =>
                        {
                            await Task.Delay(3500); // wait for CheckStream

                            int spuId;
                            if (int.TryParse(channel.SelectedSubtitle, out spuId))
                            {
                                SetSubtitles($"setSubtitles:{spuId}");
                            }
                        });
                    }

                    //_viewModel.TeletextEnabled = false;
                }

                var playInfo = new PlayStreamInfo
                {
                    Channel = channel
                };

                if (signalStrengthPercentage.HasValue)
                {
                    playInfo.SignalStrengthPercentage = Convert.ToInt32(signalStrengthPercentage.Value);
                }

                _viewModel.SelectedChannel = channel;
                _viewModel.PlayingChannel.Subtitles.Clear();
                _viewModel.PlayingChannel.AudioTracks.Clear();
                _viewModel.PlayingChannelAspect = new Size(-1, -1);
                _viewModel.NotifyChannelChange();

                _lastActionPlayTime = DateTime.Now;

                //_mediaPlayer.Teletext = 100;

                if (_lastPlayedChannels[1] != channel)
                {
                    _lastPlayedChannels[0] = _lastPlayedChannels[1];
                    _lastPlayedChannels[1] = channel;
                }

                await Task.Run(async () =>
                {
                    playInfo.CurrentEvent = await _viewModel.GetChannelEPG(channel);

                    if (playInfo.CurrentEvent == null || playInfo.CurrentEvent.CurrentEventItem == null)
                    {
                        await _viewModel.ScanEPG(channel, true, true, 2000, 3000);
                    }

                    await _viewModel.ShowActualPlayingMessage(playInfo);
                });

                PlayingState = PlayingStateEnum.Playing;
                if (_configuration.PlayOnBackground)
                {
                    WeakReferenceMessenger.Default.Send(new PlayInBackgroundNotificationMessage(playInfo));
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
            finally
            {
                //_fixVideoNeeded = true;
                _checkStreamEnabled = true;
                _refreshGUIEnabled = true;

                //RefreshGUI();
            }
        }

        private void CallWithTimeout(Action action, int miliseconds = 1000)
        {
            // https://github.com/ZeBobo5/Vlc.DotNet/issues/542
            var task = Task.Run(() =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    ThreadPool.QueueUserWorkItem(_ => action());
                });
            });

            if (!task.Wait(TimeSpan.FromMilliseconds(miliseconds)))
            {
                _loggingService.Info("Action not completed!");
            }
        }

        /// <summary>
        /// Fix video position
        /// - workaround for black screen video/bad position/ when play/resume
        /// </summary>
        /// <param name="force">force re-attach videoview (will stop if playing)</param>
        /// <returns></returns>
        public async Task FixVideo(bool force)
        {
            _loggingService.Info($"FixVideo: {force}");

            if (_mediaPlayer == null)
                return;


            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                try
                {
                    if (force)
                    {
                        if (_viewModel.PlayingState != PlayingStateEnum.Stopped)
                        {
                            if (_mediaPlayer.VideoTrack != -1)
                            {
                                videoView.MediaPlayer.Stop();

                                VideoStackLayout.Children.Remove(videoView);
                                VideoStackLayout.Children.Add(videoView);

                                videoView.MediaPlayer.Play();
                            }
                        }
                        else
                        {
                            VideoStackLayout.Children.Remove(videoView);
                            VideoStackLayout.Children.Add(videoView);
                        }
                    }

                    videoView.MediaPlayer = null;
                    videoView.MediaPlayer = _mediaPlayer;
                } catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            });

            await Task.Delay(100);

            await MainThread.InvokeOnMainThreadAsync(async () =>
            {
                AbsoluteLayout.SetLayoutFlags(VideoStackLayout, AbsoluteLayoutFlags.All);
                AbsoluteLayout.SetLayoutBounds(VideoStackLayout, NoVideoStackLayoutPosition);
            });

            if (LastVideoStackLayoutPosition == null)
            {
                LastVideoStackLayoutPosition = FullScreenVideoPosition;
            }

            for (int i=8;i>=0;i--)
            {
                await Task.Delay(250);

                _loggingService.Info(LastVideoStackLayoutPosition.ToString());


                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, LastVideoStackLayoutPosition.Value);

                    /*
                    AbsoluteLayout.SetLayoutFlags(VideoStackLayout, AbsoluteLayoutFlags.All);
                    AbsoluteLayout.SetLayoutBounds(VideoStackLayout, new Rect(
                        LastVideoStackLayoutPosition.Value.Left,
                        LastVideoStackLayoutPosition.Value.Top,
                        LastVideoStackLayoutPosition.Value.Bottom - i / 10.0,
                        LastVideoStackLayoutPosition.Value.Right - i / 10.0));
                    */
                });
            }
        }

        private async void DriverStateButton_Clicked(object sender, EventArgs e)
        {
            ShowPage<SelectDriverPage>();
        }

        private void ShowOrHideMenu()
        {
            if (MainMenu.MenuVisible)
            {
                HideMenu();
            }
            else
            {
                ShowMenu();
            }
        }

        private void ShowMenu()
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                MainMenu.MenuVisible = true;
                _viewModel.MenuVisible = true;
            });
        }

        private void HideMenu()
        {
            MainMenu.MenuVisible = false;
            _viewModel.MenuVisible = false;
        }

        private async void MenuButton_Clicked(object sender, EventArgs e)
        {
            if (!_menuShowEnabled)
            {
                return;
            }

            _menuShowEnabled = false;
            try
            {
                ShowOrHideMenu();

                MainThread.BeginInvokeOnMainThread(async () =>
                {
                   if (MainMenu.IsVisible)
                   {
                        BuildMenu();
                    }
                });

            } finally
            {
                _menuShowEnabled = true;

                WeakReferenceMessenger.Default.Send(new ChangedMenuVisibilityMessage(MainMenu.MenuVisible));
            }
        }

        public static Page GetOrCreatePage<T>(
           ILoggingService loggingService,
           IDriverConnector driverConnector,
           SledovaniTV.SledovaniTV iptv,
           ITVConfiguration configuration,
           DBStorage db,
           IPublicDirectoryProvider publicDirectoryProvider,
           Action? dissapearing = null
           ) where T : Page
        {
            Page? page = null;

            if (Pages.ContainsKey(typeof(T)))
            {
                return Pages[typeof(T)];
            }
            else
            {
                // create new page

                switch (typeof(T))
                {
                    case Type t when t == typeof(SettingsPage):
                        page = new SettingsPage(loggingService, driverConnector, iptv, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(AboutPage):
                        page = new AboutPage(loggingService, driverConnector, configuration, publicDirectoryProvider);
                        break;
                    case Type t when t == typeof(FilterPage):
                        page = new FilterPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(SelectDriverPage):
                        page = new SelectDriverPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(TuningDriverPage):
                        page = new TuningDriverPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(ChannelPage):
                        page = new ChannelPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(GainPage):
                        page = new GainPage(loggingService, driverConnector, configuration, publicDirectoryProvider);
                        break;
                    case Type t when t == typeof(DriverStatPage):
                        page = new DriverStatPage(loggingService, driverConnector, configuration, publicDirectoryProvider);
                        break;
                    case Type t when t == typeof(TuningSelectDVBTPage):
                        page = new TuningSelectDVBTPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(TuningProgressPage):
                        page = new TuningProgressPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(TuningFrequenciesPage):
                        page = new TuningFrequenciesPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(FrequencyPage):
                        page = new FrequencyPage(loggingService, driverConnector, configuration, publicDirectoryProvider);
                        break;
                    case Type t when t == typeof(TuningModePage):
                        page = new TuningModePage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(DriverPage):
                        page = new DriverPage(loggingService, driverConnector, configuration, publicDirectoryProvider, db);
                        break;
                    case Type t when t == typeof(EPGPage):
                        page = new EPGPage(loggingService, driverConnector, configuration, publicDirectoryProvider);
                        break;


                    default:
                        throw new ArgumentException("Unknown page");
                }

                if (dissapearing != null)
                {
                    page.Disappearing += delegate
                    {
                        dissapearing.Invoke();
                    };
                }

                Pages.Add(typeof(T), page);

                return page;
            }
        }

        public Page GetOrCreatePage<T>() where T : Page
        {
            return MainPage.GetOrCreatePage<T>(_loggingService, _driver, _viewModel.IPTV, _configuration, _viewModel.DB,  _publicDirectoryProvider);
        }

        public async Task ShowPage<T>() where T : Page
        {
            await MainPage.ShowPage<T>(Navigation, _loggingService, _driver, _viewModel.IPTV, _configuration, _viewModel.DB, _publicDirectoryProvider);
        }

        public static async Task ShowPage<T>(
            INavigation navigation,
            ILoggingService loggingService,
            IDriverConnector driverConnector,
            SledovaniTV.SledovaniTV iptv,
            ITVConfiguration configuration,
            DBStorage db,
            IPublicDirectoryProvider publicDirectoryProvider
            ) where T : Page
        {

            var page = GetOrCreatePage<T>(loggingService, driverConnector, iptv, configuration, db, publicDirectoryProvider);

            await ShowPage<T>(navigation, page);
        }

        public static async Task ShowPage<T>(
           INavigation navigation,
           Page page
           ) where T : Page
        {
            try
            {
                if (page.IsLoaded)
                {
                    // preventing click when the settings page is just (or yet) loaded
                    return;
                }

                await navigation.PushAsync(page);

                return;
            } catch (Exception ex)
            {
                Console.WriteLine(ex);
            }
        }

        private async void SettingsButton_Clicked(object sender, EventArgs e)
        {
            await ShowPage<SettingsPage>();
        }

        private async void DVBTTelevizorButton_Clicked(object sender, EventArgs e)
        {
            await ShowPage<AboutPage>();
        }

        public Page GetPageFromStack(IReadOnlyList<Page> stack)
        {
            Page result = null;

            if (stack != null && stack.Count > 0)
            {
                if (stack[stack.Count - 1].GetType() != typeof(MainPage))
                {
                    // different page on navigation top

                    var pageOnTop = stack[stack.Count - 1];
                    if (pageOnTop is NavigationPage np)
                    {
                        result = np.CurrentPage;
                    } else if (pageOnTop is Page p)
                    {
                        result = p;
                    }
                }
            }

            return result;
        }

        private void OnVideo_LongPress(object sender, EventArgs e)
        {
            _loggingService.Debug("OnVideo_LongPress");

            MenuButton_Clicked(this, new EventArgs());
        }

        public async void OnKeyDown(string key, bool longPress)
        {
            _loggingService.Debug($"Main Page OnKeyDown {key}");

            var pageOnTop = GetPageFromStack(Navigation.NavigationStack);
            if ((pageOnTop != null) && (pageOnTop is IOnKeyDown okd))
            {
                okd.OnKeyDown(key, longPress);
                return;
            }

            var keyAction = KeyboardDeterminer.GetKeyAction(key);

            if (MainMenu.MenuVisible)
            {
                await MainThread.InvokeOnMainThreadAsync(async () =>
                {
                    OnMenuKeyDown(keyAction);
                });
                return;
            }

            switch (keyAction)
            {
                case KeyboardNavigationActionEnum.Left:

                    await ActionLeft();

                    return;

                case KeyboardNavigationActionEnum.Right:

                    await ActionRight();

                    return;

                case KeyboardNavigationActionEnum.Down:

                    await ActionDown();

                    return;


                case KeyboardNavigationActionEnum.Up:

                    await ActionUp();

                    return;

                case KeyboardNavigationActionEnum.Back:
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await ActionBack(longPress);
                    });
                    return;

                case KeyboardNavigationActionEnum.OK:

                    await ActionOK(longPress);

                    return;
            }

            switch (key.ToLower())
            {
                case "end":
                case "moveend":
                    await _viewModel.SelectLastChannel();
                    await FocusSelectedChannel();
                    break;
                case "home":
                case "movehome":
                    await _viewModel.SelectFirstChannel();
                    await FocusSelectedChannel();
                    break;
                case "mediafastforward":
                case "mediaforward":
                case "pagedown":
                    await ActionDown(true);
                    break;
                case "mediarewind":
                case "mediafastrewind":
                case "pageup":
                    await ActionUp(true);
                    break;
                case "mediaplaypause":
                case "mediaplaystop":
                case "playpause":
                    if (PlayingState == PlayingStateEnum.Stopped)
                    {
                        await ActionPlay();
                    }
                    else
                    {
                        await ActionStop(true);
                    }
                    break;
                case "mediastop":
                case "mediaclose":
                case "stop":
                    await ActionStop(true);
                    break;
                case "f7":
                case "mediapause":
                case "forwarddel": // delete
                case "delete":
                case "altleft":
                case "minus":
                case "period":
                case "apostrophe":
                case "buttonselect":
                case "break": // pause
                    await ActionStop(false);
                    break;
                case "buttonl2":
                case "info":
                case "guide":
                case "i":
                case "g":
                case "numpadadd":
                case "buttonthumbl":
                case "f1":
                case "f8":
                case "menu":
                case "tab":
                case "equals":
                case "slash":
                case "backslash":
                case "insert":
                case "tvcontentsmenu":
                    MenuButton_Clicked(this, new EventArgs());
                    break;
                case "0":
                case "num0":
                case "number0":
                    HandleNumKey(0);
                    break;
                case "1":
                case "num1":
                case "number1":
                    HandleNumKey(1);
                    break;
                case "2":
                case "num2":
                case "number2":
                    HandleNumKey(2);
                    break;
                case "3":
                case "num3":
                case "number3":
                    HandleNumKey(3);
                    break;
                case "4":
                case "num4":
                case "number4":
                    HandleNumKey(4);
                    break;
                case "5":
                case "num5":
                case "number5":
                    HandleNumKey(5);
                    break;
                case "6":
                case "num6":
                case "number6":
                    HandleNumKey(6);
                    break;
                case "7":
                case "num7":
                case "number7":
                    HandleNumKey(7);
                    break;
                case "8":
                case "num8":
                case "number8":
                    HandleNumKey(8);
                    break;
                case "9":
                case "num9":
                case "number9":
                    HandleNumKey(9);
                    break;
                case "red":
                case "progred":
                case "record":
                case "mediarecord":
                case "f9":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await ActionRecord();
                    });
                    break;
                case "green":
                case "proggreen":
                case "f10":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await EPGMenu_Tapped();
                    });
                    break;
                case "yellow":
                case "progyellow":
                case "f11":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        ToggleSubtitlesTrack();
                    });
                    break;
                case "blue":
                case "progblue":
                case "f12":
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        ToggleAudioStream();
                    });
                    break;
                default:
                    //WeakReferenceMessenger.Default.Send(new ToastMessage($"Unbound key: {key}"));
                    break;
            }

        }

        private void ToggleAudioStream()
        {
            try
            {
                if (videoView.MediaPlayer == null || videoView == null)
                {
                    return;
                }

                // checking stopped stream
                if (!videoView.MediaPlayer.IsPlaying ||
                    _viewModel.SelectedChannel == null)
                {
                    return;
                }

                var actualId = videoView.MediaPlayer.AudioTrack;

                var foundActual = false;
                int firstAudioTrack = -1;


                foreach (var track in _viewModel.SelectedChannel.AudioTracks)
                {
                    if (firstAudioTrack == -1)
                    {
                        firstAudioTrack = track.Key;
                    }

                    if (!foundActual)
                    {
                        if (actualId == track.Key)
                        {
                            foundActual = true;
                        }
                    } else
                    {
                        SetAudio($"setAudio:{track.Key}");
                        return;
                    }
                }

                SetAudio($"setAudio:{firstAudioTrack}");
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void ToggleSubtitlesTrack()
        {
            try
            {
                if (videoView.MediaPlayer == null)
                {
                    return;
                }

                // checking stopped stream
                if (!videoView.MediaPlayer.IsPlaying ||
                    _viewModel.SelectedChannel == null)
                {
                    return;
                }

                var actualId = videoView.MediaPlayer.Spu;

                var foundActual = false;
                int firstTrack = -1;


                foreach (var track in _viewModel.SelectedChannel.Subtitles)
                {
                    if (firstTrack == -1)
                    {
                        firstTrack = track.Key;
                    }

                    if (!foundActual)
                    {
                        if (actualId == track.Key)
                        {
                            foundActual = true;
                        }
                    }
                    else
                    {
                        SetSubtitles($"setSubtitles::{track.Key}");
                        return;
                    }
                }

                SetSubtitles($"setSubtitles::{firstTrack}");
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void HandleNumKey(int number)
        {
            _loggingService.Info($"HandleNumKey {number}");

            if ((DateTime.Now - _lastNumPressedTime).TotalSeconds > 2)
            {
                _lastNumPressedTime = DateTime.MinValue;
                _numberPressed = System.String.Empty;
            }

            _lastNumPressedTime = DateTime.Now;
            _numberPressed += number;


            WeakReferenceMessenger.Default.Send(new ToastMessage(_numberPressed));

            new Thread(() =>
            {
                Thread.CurrentThread.IsBackground = true;

                var numberPressedBefore = _numberPressed;

                Thread.Sleep(2000);

                if (numberPressedBefore == _numberPressed)
                {
                    Task.Run(async () =>
                    {
                        if (_numberPressed.StartsWith("0") && _numberPressed.Length>1)
                        {
                            // teletext number by 0XXX

                            if (_viewModel.PlayingState == PlayingStateEnum.Stopped)
                            {
                                return;
                            }

                            var teletextNumberAsString = _numberPressed.Substring(1);
                            int teletextNumber;
                            if (int.TryParse(teletextNumberAsString, out teletextNumber) && (teletextNumber>=100))
                            {
                                _mediaPlayer.Teletext = teletextNumber;
                                //_mediaPlayer.SetMarqueeInt(VideoMarqueeOption.Color, 0);
                                //var track = GetTeletextTrack();

                                WeakReferenceMessenger.Default.Send(new ToastMessage("Setting teletext page number: {0}".Translated(teletextNumberAsString)));
                            } else
                            {
                                WeakReferenceMessenger.Default.Send(new ToastMessage("Invalid teletext page number: {0}".Translated(teletextNumberAsString)));
                            }
                        }

                        if (_numberPressed == "0")
                        {
                            switch (_viewModel.PlayingState)
                            {
                                case PlayingStateEnum.Playing:
                                    await ActionLeft();
                                    break;
                                case PlayingStateEnum.PlayingInPreview:

                                    await MainThread.InvokeOnMainThreadAsync(async () =>
                                    {
                                        _viewModel.SelectedChannel = _viewModel.PlayingChannel;
                                    });
                                    await ActionPlay(_viewModel.PlayingChannel);

                                    break;

                                case PlayingStateEnum.Stopped:

                                    if (_focusItems.FocusedItemName == "ChannelsListView")
                                    {
                                        if (_viewModel.StandingOnEnd)
                                        {
                                            await _viewModel.SelectFirstChannel();
                                            _lastTimeHome = true;
                                        }
                                        else if (_viewModel.StandingOnStart)
                                        {
                                            await _viewModel.SelectLastChannel();
                                            _lastTimeHome = false;
                                        }
                                        else
                                        {
                                            if (_lastTimeHome)
                                            {
                                                await _viewModel.SelectLastChannel();
                                            }
                                            else
                                            {
                                                await _viewModel.SelectFirstChannel();
                                            }
                                            _lastTimeHome = !_lastTimeHome;
                                        }
                                    }
                                    break;
                            }
                            ;

                            return;
                        }

                        var selectedChannel = await _viewModel.SelectChannelByNumber(_numberPressed);
                        if ((selectedChannel != null) && (_numberPressed == selectedChannel.Number))
                        {
                            await ActionPlay(selectedChannel);
                            await FocusSelectedChannel();
                        }
                    });
                }

            }).Start();
        }


        public void OnTextSent(string text)
        {
            _loggingService.Debug($"Main Page OnTextSent: {text}");

            var pageOnTop = GetPageFromStack(Navigation.NavigationStack);
            if ((pageOnTop != null) && (pageOnTop is IOnKeyDown okd))
            {
                okd.OnTextSent(text);
                return;
            }
        }

        public static void SetToolBarColors(NavigationPage navigationPage, Color textColor, Color background)
        {
            if (navigationPage != null)
            {
                navigationPage.BarBackgroundColor = background;
                navigationPage.BarTextColor = textColor;
            }
        }

        private void ChannelsListView_ItemTapped(object sender, SelectedItemChangedEventArgs e)
        {
            _loggingService.Debug("ChannelsListView_ItemTapped");
        }

        private void ChannelsListView_ItemSelected(object sender, SelectedItemChangedEventArgs e)
        {
            _loggingService.Debug("ChannelsListView_ItemSelected");
        }

        private MenuItem? GetSelectedMenuItem()
        {
            var menuItems = _appMenu.IsVisible ? _appMenu.MenuItems : _activeMenuItems;

            if (menuItems == null)
                return null;

            foreach (var item in menuItems)
            {
                if (item.Selected)
                {
                    return item;
                }
            }

            return null;
        }

        private void OnMenuKeyDown(KeyboardNavigationActionEnum keyAction)
        {
            var menuItems = _appMenu.IsVisible ? _appMenu.MenuItems : _activeMenuItems;

            switch (keyAction)
            {
                case KeyboardNavigationActionEnum.Right:
                case KeyboardNavigationActionEnum.Down:
                    Task.Run(async () =>
                    {
                        await  MainMenu.SelectNextMenuItem(menuItems, false);
                    });
                    break;

                case KeyboardNavigationActionEnum.Left:
                case KeyboardNavigationActionEnum.Up:
                    Task.Run(async () =>
                    {
                        await MainMenu.SelectNextMenuItem(menuItems, true);
                    });
                    break;

                case KeyboardNavigationActionEnum.Back:
                    HideMenu();
                    break;

                case KeyboardNavigationActionEnum.OK:
                    var item = GetSelectedMenuItem();
                    if (item != null)
                    {
                        OnMenuIsTapped(item);
                    }
                    break;
            }
        }

        private async void EditChannel(Channel? channel)
        {
            if (_viewModel.SelectedChannel == null)
            {
                return;
            }

            var channelPage = GetOrCreatePage<ChannelPage>() as ChannelPage;

            if (channelPage == null)
            {
                return;
            }

            channelPage.Channel = channel;
            channelPage.Channels = _viewModel.Channels;

            MainPage.ShowPage<ChannelPage>(Navigation, channelPage);
        }

        /*
        private void FitMenuSize()
        {
            var h = 300; // menulabel, margin, .....

            // FontSizeForLabel ~ 12, Margin 10+10
            var labelHeight = _viewModel.GetScaledSize(12) + 10 + 10;

            h += labelHeight * _menuItems.Count;
            h += 30; // delimiter

            var relativeHeight = h / MainAbsoluteLayout.Height;

            var width = IsPortrait ? 0.75 : 0.35;

            AbsoluteLayout.SetLayoutBounds(MenuFrame, new Rect(0.5, 0.5, width, relativeHeight));
            AbsoluteLayout.SetLayoutFlags(MenuFrame, AbsoluteLayoutFlags.All);
        }
        */


        private async Task BuildTeletextMenu()
        {
            try
            {
                ShowMenu();

                _teletextMenuItems.Clear();

                var title = "Teletext menu".Translated();

                if (_currentTeletextNum == null)
                {
                    _teletextMenuItems.Add(MainMenu.CreateMenuItem("menuTeletextOn", "On".Translated(), "on.png"));
                    _teletextMenuItems.Add(MainMenu.CreateMenuItem("menuTeletextOff", "Off".Translated(), "off.png"));
                    _teletextMenuItems.Add(MainMenu.CreateMenuItem("menuTeletextNum", "Set Number ...".Translated(), "teletextnum.png")); ;


                    _teletextMenuItems.Add(MainMenu.CreateMenuItem("menuBack", "Back".Translated(), "back.png"));
                } else
                {
                    string dots = "";
                    switch (_currentTeletextNum.Length)
                    {
                        case 0:
                            title = "Teletext menu - set page number (first digit)".Translated();
                            dots = "..";
                            break;
                        case 1:
                            title = "Teletext menu - set page number  (second digit)".Translated();
                            dots = ".";
                            break;
                        case 2:
                            title = "Teletext menu - set page number".Translated();
                            break;
                    }

                    for (var i=0;i<=9;i++)
                    {
                        if ((_currentTeletextNum.Length==0) && (i==0))
                        {
                            continue; // no begin with 0
                        }

                        _teletextMenuItems.Add(MainMenu.CreateMenuItem("menuTeletextNum" + i.ToString(), _currentTeletextNum + i.ToString() + dots, "")); ;

                    }
                }

                _teletextMenuItems.Add(MainMenu.CreateMenuItem("menuClose", "Close".Translated(), "close.png"));

                _activeMenuItems = _teletextMenuItems;
                MainMenu.UpdateMenu((int)_configuration.AppFontSize, title, _teletextMenuItems);

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private async Task EPGMenu_Tapped()
        {
            if (_viewModel.SelectedChannel == null )
            {
                return;
            }

            var epgPage = GetOrCreatePage<EPGPage>() as EPGPage;

            if (epgPage == null)
            {
                return;
            }

            if (!_epgPageDisappearingHandled)
            {
                epgPage.Disappearing += delegate { Task.Run(async () => await FocusSelectedChannel()); };
                _epgPageDisappearingHandled = true;
            }

            epgPage.Channels = _viewModel.Channels;
            epgPage.DB = _viewModel.DB;
            epgPage.IPTV = _viewModel.IPTV;
            epgPage.Channel = _viewModel.SelectedChannel;

            await ShowPage<EPGPage>();

            await epgPage.Refresh();
        }

        private async Task AudioMenu_Tapped()
        {
            try
            {
                if (_viewModel.SelectedChannel == null ||
                    _viewModel.SelectedChannel.AudioTracks == null)
                {
                    return;
                }

                ShowMenu();

                _audioMenuItems.Clear();

                var actualId = -1;
                if (videoView != null && videoView.MediaPlayer != null)
                {
                    actualId = videoView.MediaPlayer.AudioTrack;
                }

                int index = 0;
                foreach (var track in _viewModel.SelectedChannel.AudioTracks)
                {
                    index++;
                    var title = track.Value;
                    if (track.Key == actualId)
                    {
                        title += " *";
                    }
                    _audioMenuItems.Add(MainMenu.CreateMenuItem($"setAudio:{track.Key}", title, "audio.png", index > _viewModel.SelectedChannel.AudioTracks.Count - 1));
                }

                _audioMenuItems.Add(MainMenu.CreateMenuItem("menuBack", "Back".Translated(), "back.png"));
                _audioMenuItems.Add(MainMenu.CreateMenuItem("menuClose", "Close".Translated(), "close.png"));

                _activeMenuItems = _audioMenuItems;
                MainMenu.UpdateMenu((int)_configuration.AppFontSize, "Audio menu".Translated(), _audioMenuItems);

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private async Task SubtitlesMenu_Tapped()
        {
            try
            {
                if (_viewModel.SelectedChannel == null ||
                    _viewModel.SelectedChannel.AudioTracks == null)
                {
                    return;
                }

                ShowMenu();

                _subtitleMenuItems.Clear();

                var actualId = -1;
                if (videoView != null && videoView.MediaPlayer != null)
                {
                    actualId = videoView.MediaPlayer.Spu;
                }

                int index = 0;
                foreach (var sub in _viewModel.SelectedChannel.Subtitles)
                {
                    index++;
                    var title = sub.Value;
                    if (sub.Key == actualId)
                    {
                        title += " *";
                    }
                    _subtitleMenuItems.Add(MainMenu.CreateMenuItem($"setSubtitles:{sub.Key}", title, "subtitles.png", index > _viewModel.SelectedChannel.Subtitles.Count - 1));
                }

                _subtitleMenuItems.Add(MainMenu.CreateMenuItem("menuBack", "Back".Translated(), "back.png"));
                _subtitleMenuItems.Add(MainMenu.CreateMenuItem("menuClose", "Close".Translated(), "close.png"));

                _activeMenuItems = _subtitleMenuItems;
                MainMenu.UpdateMenu((int)_configuration.AppFontSize, "Subtitles menu".Translated(), _subtitleMenuItems);

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private async Task AspectMenu_Tapped()
        {
            try
            {
                ShowMenu();

                _aspectMenuItems.Clear();

                /*
                        actions.Add("16:9");
                        actions.Add("4:3");
                        actions.Add("Original");
                        actions.Add("Fill");
                */

                _aspectMenuItems.Add(MainMenu.CreateMenuItem("setAspect:16:9", "16:9", "aspect.png", false));
                _aspectMenuItems.Add(MainMenu.CreateMenuItem("setAspect:4:3", "4:3", "aspect.png", false));
                _aspectMenuItems.Add(MainMenu.CreateMenuItem("setAspect:Original", "Original".Translated(), "aspect.png", false));
                _aspectMenuItems.Add(MainMenu.CreateMenuItem("setAspect:Fill", "Fill".Translated(), "aspect.png", true));

                _aspectMenuItems.Add(MainMenu.CreateMenuItem("menuBack", "Back".Translated(), "back.png"));
                _aspectMenuItems.Add(MainMenu.CreateMenuItem("menuClose", "Close".Translated(), "close.png"));

                _activeMenuItems = _aspectMenuItems;
                MainMenu.UpdateMenu((int)_configuration.AppFontSize, "Aspect menu".Translated(), _aspectMenuItems);

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void SetAspect(string command)
        {
            _loggingService.Info($"Setting Aspect: {command}");

            try
            {
                var valueAsString = command.Substring(10);

                if (videoView == null || videoView.MediaPlayer == null || PlayingState == PlayingStateEnum.Stopped || _viewModel.PlayingChannelAspect.Width == -1)
                {
                    return;
                }

                int width = Convert.ToInt32(_viewModel.PlayingChannelAspect.Width);
                int height = Convert.ToInt32(_viewModel.PlayingChannelAspect.Height);

                switch (valueAsString)
                {
                    case "16:9":
                        width = Convert.ToInt32(16.0 / 9.0 * _viewModel.PlayingChannelAspect.Height);
                        break;
                    case "4:3":
                        width = Convert.ToInt32(4.0 / 3.0 * _viewModel.PlayingChannelAspect.Height);
                        break;
                    case "Fill":
                        width = Convert.ToInt32(_lastAllocatedSize.Width);
                        height = Convert.ToInt32(_lastAllocatedSize.Height);
                        break;
                }

                CallWithTimeout(delegate
                {
                    videoView.MediaPlayer.AspectRatio = $"{width}:{height}";
                });

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void SetSubtitles(string command)
        {
            _loggingService.Info($"Setting SetSubtitles: {command}");

            try
            {
                var idAsString = command.Substring(13);
                var id = Convert.ToInt32(idAsString);

                if (videoView == null || videoView.MediaPlayer == null)
                    return;

                foreach (var desc in videoView.MediaPlayer.SpuDescription)
                {
                    if (
                        (desc.Id == id) &&
                        (videoView.MediaPlayer.Spu != id)
                        )
                    {
                        _loggingService.Info($"Changing subtitles to: {desc.Id} ({desc.Name})");
                        videoView.MediaPlayer.SetSpu(desc.Id);
                        WeakReferenceMessenger.Default.Send(new ToastMessage("Changing subtitle: ".Translated() + desc.Name));

                        if (_viewModel.SelectedChannel != null)
                        {
                            _viewModel.SelectedChannel.SelectedSubtitle = desc.Id.ToString();
                            _viewModel.DB.UpdateChannels(_viewModel.Channels);
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void SetAudio(string command)
        {
            _loggingService.Info($"Setting audio: {command}");

            try
            {
                var idAsString = command.Substring(9);
                var id = Convert.ToInt32(idAsString);

                if (videoView == null || videoView.MediaPlayer == null)
                    return;

                foreach (var desc in videoView.MediaPlayer.AudioTrackDescription)
                {
                    if (
                        (desc.Id == id) &&
                        (videoView.MediaPlayer.AudioTrack != id)
                        )
                    {
                        _loggingService.Info($"Changing audio track to: {desc.Id} ({desc.Name})");

                        MainThread.BeginInvokeOnMainThread(async () =>
                        {
                            videoView.MediaPlayer.SetAudioTrack(desc.Id);
                        });

                        WeakReferenceMessenger.Default.Send(new ToastMessage("Changing audio track: ".Translated() + desc.Name));

                        if (_viewModel.SelectedChannel != null)
                        {
                            _viewModel.SelectedChannel.SelectedAudioTrack = desc.Id.ToString();
                            _viewModel.DB.UpdateChannels(_viewModel.Channels);
                        }
                        break;
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }


        private void Menu_Tapped(object sender, EventArgs e)
        {
            if (e != null &&
                e is TappedEventArgs tea &&
                tea.Parameter is MenuItem item)
            {
                OnMenuIsTapped(item);
            }
        }

        private async void RefreshChannelsAfterFilterChanged()
        {
            try
            {
                await _viewModel.RefreshChannels();

                // is playing channel visible after filter changed?
                var chShown = false;
                if (_viewModel.PlayingChannel != null)
                {
                    foreach (var ch in _viewModel.Channels)
                    {
                        if (ch.UniqueIdentifier == _viewModel.PlayingChannel.UniqueIdentifier)
                        {
                            chShown = true;
                            break;
                        }
                    }
                }

                if (!chShown)
                {
                    await ActionStop(true);
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private async Task GoToChannelNumber()
        {
            try
            {
                string result = await DisplayPromptAsync(
                    title: "Go to channel number".Translated(),
                    message: "Channel number:",
                    accept: "OK",
                    cancel: "Cancel",
                    initialValue: "1",
                    keyboard: Keyboard.Numeric);

                if (double.TryParse(result, out double numericValue))
                {
                    // Use numericValue here

                    var ch =  await _viewModel.SelectChannelByNumber(result);

                    if (ch == null)
                    {
                        WeakReferenceMessenger.Default.Send(new ToastMessage("Channel number not found".Translated()));
                    } else
                    {
                        await FocusSelectedChannel();
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private async void OnMenuIsTapped(MenuItem menuItem)
        {
            var menuId = menuItem.Id;
            HideMenu();

            if (menuId.StartsWith("setAudio"))
            {
                SetAudio(menuId);
                return;
            }

            if (menuId.StartsWith("setAspect"))
            {
                SetAspect(menuId);
                return;
            }

            if (menuId.StartsWith("setSubtitles"))
            {
                SetSubtitles(menuId);
                return;
            }

            switch (menuId)
            {
                case "menuSettings":
                    SettingsButton_Clicked(this, null);
                    break;
                case "menuClose":
                        WeakReferenceMessenger.Default.Send(new ChangedMenuVisibilityMessage(false));
                    break;
                case "menuQuit":
                    WeakReferenceMessenger.Default.Send(new QuitAppMessage(null));
                    break;
                case "menuSubtitles":
                    await SubtitlesMenu_Tapped();
                    break;
                case "menuAudio":
                    await AudioMenu_Tapped();
                    break;
                case "menuEPG":
                    await EPGMenu_Tapped();
                    break;
                case "menuAspect":
                    await AspectMenu_Tapped();
                    break;
                case "menuScanEPG":
                    await _viewModel.ScanEPG(_viewModel.SelectedChannel, false, false);
                    break;
                case "menuShowEPG":
                    _viewModel.DoNotAutomaticallyShowEPGDetail = false;
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        if (_viewModel.SelectedChannel == null ||
                        _viewModel.SelectedChannel.CurrentEventItem == null)
                        {
                            WeakReferenceMessenger.Default.Send(new ToastMessage("No program info found".Translated()));
                        } else
                        {
                            _viewModel.EPGDetailEnabled = true;
                        }
                    });
                    RefreshGUI();
                    break;
                case "menuHideEPG":
                    _viewModel.EPGDetailEnabled = false;
                    _viewModel.DoNotAutomaticallyShowEPGDetail = true;
                    RefreshGUI();
                    break;
                case "menuChannel":
                    EditChannel(_viewModel.SelectedChannel);
                    break;
                case "menuRefresh":
                    _viewModel.SledovaniTVRefreshed = false;
                    await _viewModel.RefreshChannels();
                    break;
                case "menuBack":
                    _activeMenuItems = _menuItems;
                    ShowMenu();
                    MainMenu.UpdateMenu((int)_configuration.AppFontSize, "Menu".Translated(), _menuItems);
                    break;
                case "menuPlay":
                    await ActionPlay();
                    break;
                case "menuStop":
                    await ActionStop(true);
                    break;
                case "menuRecord":
                    await ActionRecord();
                    break;
                case "menuStopRecord":
                    await ActionStopRecord();
                    break;
                case "menuTeletext":
                    await BuildTeletextMenu();
                    break;
                case "menuTeletextNum":
                    _currentTeletextNum = System.String.Empty;
                    await BuildTeletextMenu();
                    break;
                case "menuTeletextOn":
                    TurnOnTeletext();
                    break;
                case "menuTeletextOff":
                    if (_mediaPlayer != null)
                    {
                        _mediaPlayer.SetSpu(-1);
                    }
                    break;
                case "menuFilter":
                        var filterPage = MainPage.GetOrCreatePage<FilterPage>(_loggingService, _driver, null, _configuration, _viewModel.DB, _publicDirectoryProvider, RefreshChannelsAfterFilterChanged);
                        await MainPage.ShowPage<FilterPage>(Navigation, filterPage);
                    await ShowPage<FilterPage>();
                    break;
                case "menuGoToChannelNumber":
                    await GoToChannelNumber();
                    break;
                case "menuCancelPlay":
                    await ActionStop(true);
                    break;

                case "menuDriver":
                    DriverStateButton_Clicked(this, null);
                    break;

                case "menuChangeDriver":
                    await ActionStop(true);
                    ResetRawAudioInput(keepEnabled: false);
                    //await _viewModel.ChangeDriver(menuItem.DriverType);
                    break;

                case "menuConfirmChangeDriver":
                    WeakReferenceMessenger.Default.Send(new SendConnectDriverRequestMessage(menuItem.DriverType));
                    break;

                case "menuConnectDriver":
                    WeakReferenceMessenger.Default.Send(new SendConnectDriverRequestMessage(_driver == null ? AppDriverTypeEnum.DVBT : _driver.DriverType));
                    break;

                case "DVBTDriverButton":
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                         await Browser.OpenAsync("https://play.google.com/store/apps/details?id=info.martinmarinov.dvbdriver", BrowserLaunchMode.External);
                    });
                    break;
                case "FMDABDriverButton":
                    MainThread.BeginInvokeOnMainThread(async () =>
                    {
                        await Browser.OpenAsync("https://play.google.com/store/apps/details?id=marto.rtl_tcp_andro", BrowserLaunchMode.External);
                    });
                    break;

                case "menuRetryPlay":

                    await ActionPlay(menuItem.ChannelId == null ?
                            null :
                            _viewModel.GetChannelByUniqueidentifier(menuItem.ChannelId));
                    break;
            }

            for (var i=0;i<=9;i++)
            {
                if (menuId == "menuTeletextNum" + i.ToString())
                {
                    _currentTeletextNum += i.ToString();

                    if (_currentTeletextNum.Length == 3)
                    {
                        if (_mediaPlayer != null)
                        {
                            _mediaPlayer.Teletext = Convert.ToInt32(_currentTeletextNum);
                            _currentTeletextNum = null;
                        }
                    }
                    else
                    {
                        await BuildTeletextMenu();
                    }
                }
            }
        }

        private void TurnOnTeletext()
        {
            if (_mediaPlayer == null)
                return;

            foreach  (var track in _mediaPlayer.SpuDescription)
            {
                if (track.Name.ToLower().Contains("teletext"))
                {
                    _mediaPlayer.SetSpu(track.Id);
                    return;
                }
            }

            WeakReferenceMessenger.Default.Send(new ToastMessage("No teletext found".Translated()));
        }

        private void BuildMenu()
        {
            _menuItems.Clear();

            if ((_viewModel.Channels.Count > 0) && (_viewModel.SelectedChannel != null))
            {
                if ((_viewModel.PlayingState == PlayingStateEnum.Playing) ||
                    (_viewModel.PlayingState == PlayingStateEnum.PlayingInPreview))
                {
                    _menuItems.Add(MainMenu.CreateMenuItem("menuStop", "Stop".Translated(), "stop.png"));

                    if (_viewModel.SelectedChannel.AudioTracks.Count > 0)
                    {
                        _menuItems.Add(MainMenu.CreateMenuItem("menuAudio", "Audio".Translated(), "audio.png"));
                    }
                    if (_viewModel.SelectedChannel.Subtitles.Count > 0)
                    {
                        _menuItems.Add(MainMenu.CreateMenuItem("menuSubtitles", "Subtitles".Translated(), "subtitles.png"));
                    }

                    _menuItems.Add(MainMenu.CreateMenuItem("menuAspect", "Aspect ratio".Translated(), "aspect.png"));
                    _menuItems.Add(MainMenu.CreateMenuItem("menuTeletext", "Teletext".Translated(), "teletext.png"));
                }
                else
                {
                    _menuItems.Add(MainMenu.CreateMenuItem("menuPlay", "Play".Translated(), "play.png"));
                }
                _menuItems.Add(MainMenu.CreateMenuItem("menuChannel", "Channel detail".Translated()/* + "(" + _viewModel.SelectedChannel.Name + ")"*/, "edit.png"));

                if (_viewModel.EPGDetailVisible)
                {
                    _menuItems.Add(MainMenu.CreateMenuItem("menuHideEPG", "Hide program info".Translated(), "programinfo.png"));
                }
                else
                {
                    _menuItems.Add(MainMenu.CreateMenuItem("menuShowEPG", "Show program info".Translated(), "programinfo.png"));
                }

                _menuItems.Add(MainMenu.CreateMenuItem("menuEPG", "EPG".Translated(), "epg.png"));

                _menuItems.Add(MainMenu.CreateMenuItem("menuScanEPG", "Scan EPG".Translated(), "epgscan.png"));

                if (_viewModel.RecordingChannel == null)
                {
                    _menuItems.Add(MainMenu.CreateMenuItem("menuRecord", "Record".Translated(), "recording.png"));
                }
                else
                {
                    _menuItems.Add(MainMenu.CreateMenuItem("menuStopRecord", "Stop record".Translated(), "stoprecord.png"));
                }
            }

            if (
                    (_viewModel.PlayingState != PlayingStateEnum.Playing) &&
                    (_viewModel.AnyChannelExist.HasValue &&
                    _viewModel.AnyChannelExist.Value)
                )
            {
                _menuItems.Add(MainMenu.CreateMenuItem("menuFilter", "Filter".Translated(), "filter.png"));
            }

            _menuItems.Add(MainMenu.CreateMenuItem("menuSettings", "Settings".Translated(), "settings.png"));

            if ((_viewModel.Channels.Count > 0) && (_viewModel.SelectedChannel != null))
            {
                _menuItems.Add(MainMenu.CreateMenuItem("menuGoToChannelNumber", "Go to channel number".Translated(), "num.png"));
            }

            _menuItems.Add(MainMenu.CreateMenuItem("menuRefresh", "Refresh channels".Translated(), "refresh.png"));
            _menuItems.Add(MainMenu.CreateMenuItem("menuQuit", "Quit application".Translated(), "quit.png", true));

            _menuItems.Add(MainMenu.CreateMenuItem("menuClose", "Close".Translated(), "close.png"));

            // _menuItems.First().Selected = true;
            _activeMenuItems = _menuItems;
            MainMenu.UpdateMenu((int)_configuration.AppFontSize,"Menu".Translated(), _menuItems);
            //FitMenuSize();
        }

        private void EPGDetailGrid_SwipeRight(object sender, SwipedEventArgs e)
        {
            _viewModel.EPGDetailEnabled = false;
            RefreshGUI();
        }

        private void VideoStackLayout_DoubleTapped(object sender, TappedEventArgs e)
        {
            if (_viewModel.PlayingState == PlayingStateEnum.Playing)
            {
                _viewModel.PlayingState = PlayingStateEnum.PlayingInPreview;
            }
            else if (_viewModel.PlayingState == PlayingStateEnum.PlayingInPreview)
            {
                _viewModel.PlayingState = PlayingStateEnum.Playing;
            }

            RefreshGUI();
        }

        private void VideoStackLayout_Tapped(object sender, TappedEventArgs e)
        {
            /*
            if (_viewModel.PlayingState == PlayingStateEnum.Playing ||
                _viewModel.PlayingState == PlayingStateEnum.PlayingInPreview)
            {
                _viewModel.EPGDetailEnabled = !_viewModel.EPGDetailEnabled;
                RefreshGUI();
            }
            */

            if (_viewModel.PlayingState == PlayingStateEnum.Playing)
            {
                MenuButton_Clicked(this, new EventArgs());
            }
        }

        private void DriverImageTapped(object sender, TappedEventArgs e)
        {
            WeakReferenceMessenger.Default.Send(new InstallDriverMessage(System.String.Empty));
        }

        private void TuneImageTapped(object sender, TappedEventArgs e)
        {
            TuneButton_Clicked(this, new EventArgs());
        }

        private async void DVBTDriverButton_Clicked(object sender, EventArgs e)
        {
            await Browser.OpenAsync("https://play.google.com/store/apps/details?id=info.martinmarinov.dvbdriver", BrowserLaunchMode.External);

        }

        private async void FMDABDriverButton_Clicked(object sender, EventArgs e)
        {
            await Browser.OpenAsync("https://play.google.com/store/apps/details?id=marto.rtl_tcp_andro", BrowserLaunchMode.External);
        }

        private async void OnEPGLabel_Tapped(object sender, TappedEventArgs e)
        {
            _loggingService.Info("OnEPGLabel_Tapped");
            await EPGMenu_Tapped();
        }

        private void OnChannel_Tapped(object sender, TappedEventArgs e)
        {
            _loggingService.Info("OnChannel_Tapped");

            // this event is fired immedietly after LongTappedEvent!
            if ((DateTime.Now - _lastLongTappedTime).TotalMilliseconds<1000)
            {
                return;
            }

            if (sender is Grid grid && grid.BindingContext is Channel channel)
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    _viewModel.SelectedChannel = channel;
                    await ActionPlay(channel);
                });
            }
        }

        private void OnChannel_LongTapped(object sender, EventArgs e)
        {
            _loggingService.Info("OnChannel_LongTapped");

            if (sender is Grid grid && grid.BindingContext is Channel channel)
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    _viewModel.SelectedChannel = channel;
                });

                _lastLongTappedTime = DateTime.Now;
            }
        }

        private async void VideoSwiped_Up(object sender, SwipedEventArgs e)
        {
            await ActionUp();
        }

        private async void VideoSwiped_Down(object sender, SwipedEventArgs e)
        {
            await ActionDown();
        }
    }
}
