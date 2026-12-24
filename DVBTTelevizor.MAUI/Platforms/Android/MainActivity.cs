using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Hardware.Usb;
using Android.OS;
using Android.Provider;
using Android.Views;
using Android.Widget;
using AndroidX.Core.App;
using AndroidX.Core.Content;
using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using Google.Android.Material.Snackbar;
using LoggerService;
using NLog;
using NLog.LayoutRenderers.Wrappers;
using RTLSDR;
using System.Diagnostics;
using System.Reflection;
using Environment = System.Environment;

namespace DVBTTelevizor.MAUI
{

    //AndroidTV:
        //[Activity(Theme = "@style/Maui.SplashTheme.TV", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
        //[IntentFilter(new[] { Intent.ActionMain }, AutoVerify = true, Categories = new[] { Intent.CategoryLeanbackLauncher })]
    // Android Phone:
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        private const int StartRequestCode = 1000;
        private const int StartRequestCodeRTLSDR = 1001;
        private const int StartRequestCodeDriverPreferences = 1002;
        private const int FolderAccessRequestCode = 1003;
        private const int StorageAccessRequestCode = 1004;
        private const int NotificationPermissionRequestCode = 1005;
        private readonly Dictionary<int,bool> _ignoreRequest = new Dictionary<int,bool>();
        private readonly int _audioSampleRate = 96000;
        private readonly int _audioChannels = 2;
        private readonly bool _startAudioReceiverThread = false;
        private int _SDRDriverStreamPort = 0;
        private int _SDRDriverPort = 0;
        private readonly int _audioRecieverPort = 8012;

        private CancellationTokenSource? _waitForinitCancellation;

        private Android.Widget.Toast? _instance;
        private ILoggingService _loggingService = null;

        private bool _dispatchKeyEventEnabled = false;
        private DateTime _dispatchKeyEventEnabledAt = DateTime.MaxValue;
        private bool _notificationPermissionRequested;

        protected override void OnCreate(Bundle savedInstanceState)
        {
            _loggingService = new DummyLoggingService();

            base.OnCreate(savedInstanceState);

            // prevent sleep:
            var  win = (this as Android.App.Activity).Window;
            win.AddFlags(WindowManagerFlags.KeepScreenOn);

            AppDomain.CurrentDomain.UnhandledException += CurrentDomain_UnhandledException; ;

            SubscribeMessages();

            var dir = GetAndroidDirectory(null);

            try
            {
                UsbManager manager = (UsbManager)GetSystemService(Context.UsbService);

                var usbReciever = new USBBroadcastReceiverSystem();
                var intentFilter = new IntentFilter(UsbManager.ActionUsbDeviceAttached);
                var intentFilter2 = new IntentFilter(UsbManager.ActionUsbDeviceDetached);
                RegisterReceiver(usbReciever, intentFilter);
                RegisterReceiver(usbReciever, intentFilter2);
                usbReciever.UsbAttachedOrDetached += UsbAttachedOrDetached;

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Error while initializing UsbManager");
            }

            WeakReferenceMessenger.Default.Send(new MainActivityStartedMessage(String.Empty));
        }

        private async void UsbAttachedOrDetached(object sender, EventArgs e)
        {
            _loggingService.Info("USB Attached or detached");

            WeakReferenceMessenger.Default.Send(new USBChangedMessage(String.Empty));
        }

        private void RequestNotificationPermissionIfNeeded()
        {
            if ((int)Build.VERSION.SdkInt < 33 || _notificationPermissionRequested ||
                ContextCompat.CheckSelfPermission(this, Manifest.Permission.PostNotifications) == Android.Content.PM.Permission.Granted)
            {
                return;
            }

            _notificationPermissionRequested = true;
            ActivityCompat.RequestPermissions(this, new[] { Manifest.Permission.PostNotifications }, NotificationPermissionRequestCode);
        }

        private void ShowRecordNotification(PlayStreamInfo recStreamInfo)
        {
            try
            {
                RequestNotificationPermissionIfNeeded();
                var title = recStreamInfo?.Channel == null ? string.Empty : $"Recording {recStreamInfo.Channel.Name}";
                new NotificationHelper(this).ShowRecordNotification(2, title, string.Empty, string.Empty);
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Showing recording notification");
            }
        }

        private void StopNotification(int notificationId)
        {
            try
            {
                if (notificationId == 1)
                {
                    PlaybackNotificationService.StopPlayback(this);
                }
                else
                {
                    new NotificationHelper(this).CloseNotification(notificationId);
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Stopping notification");
            }
        }

        private void ShareFile(string fileName)
        {
            try
            {
                var file = new Java.IO.File(fileName);
                if (!file.Exists())
                {
                    throw new FileNotFoundException("The file to share does not exist.", fileName);
                }

                var uri = AndroidX.Core.Content.FileProvider.GetUriForFile(this, $"{PackageName}.fileprovider", file);
                var extension = Path.GetExtension(fileName).TrimStart('.');
                var mimeType = Android.Webkit.MimeTypeMap.Singleton?.GetMimeTypeFromExtension(extension) ?? "application/octet-stream";
                var intent = new Intent(Intent.ActionSend);
                intent.SetType(mimeType);
                intent.PutExtra(Intent.ExtraStream, uri);
                intent.AddFlags(ActivityFlags.GrantReadUriPermission);

                StartActivity(Intent.CreateChooser(intent, "Share file"));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "Sharing file");
            }
        }

        private void CurrentDomain_UnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            _loggingService.Error(e.ExceptionObject as Exception, "CurrentDomain_UnhandledException");
        }

        private void SubscribeMessages()
        {
            WeakReferenceMessenger.Default.Register<ExternalDeviceWriteRequestMessage>(this, (r, m) =>
            {
                RequestStoragePermission();
            });

            WeakReferenceMessenger.Default.Register<SizedToastMessage>(this, (r, m) =>
            {
                ShowToastMessage(m.Value.Message, (int)m.Value.AppFontSize);
            });

            WeakReferenceMessenger.Default.Register<SetUDPLoggingIPMessage>(this, (r, m) =>
            {
                _loggingService = new LoggerProvider().GetLoggingService();
                if (_loggingService is NLogLoggingService nlogService)
                {
                    nlogService.GetConfiguration().FindTargetByName<NLog.Targets.NetworkTarget>("udp").Address = m.Value;
                }
            });

            WeakReferenceMessenger.Default.Register<DVBTDriverConnectAndroidMessage>(this, (r, m) =>
            {
                InitDriver();
            });

            WeakReferenceMessenger.Default.Register<RTLSDRDriverConnectMessage>(this, (sender, obj) =>
            {
                if (obj.Value is DriverSettings settings)
                {
                    InitRTLSDRDriver(settings.Port, settings.Streamport, settings.SDRSampleRate);
                    //_streamPort = settings.Streamport;
                }
            });

            WeakReferenceMessenger.Default.Register<DispatchKeyEventEnabledMessage>(this, (r, m) =>
            {
                _dispatchKeyEventEnabled = m.Value;
                _loggingService.Info($"DispatchKeyEventEnabled: {_dispatchKeyEventEnabled}");
                if (m.Value)
                {
                    _dispatchKeyEventEnabledAt = DateTime.Now;
                }
            });

            WeakReferenceMessenger.Default.Register<PlayInBackgroundNotificationMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    try
                    {
                        RequestNotificationPermissionIfNeeded();
                        var title = m.Value?.Channel == null ? string.Empty : $"Playing {m.Value.Channel.Name}";
                        PlaybackNotificationService.StartPlayback(this, title);
                    }
                    catch (Exception ex)
                    {
                        _loggingService.Error(ex, "Starting playback notification service");
                    }
                });
            });

            WeakReferenceMessenger.Default.Register<ShowRecordNotificationMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(() => ShowRecordNotification(m.Value));
            });

            WeakReferenceMessenger.Default.Register<StopRecordNotificationMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    StopNotification(2);
                });
            });

            WeakReferenceMessenger.Default.Register<StopPlayInBackgroundNotificationMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    StopNotification(1);
                });
            });

            WeakReferenceMessenger.Default.Register<ShareFileMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(() => ShareFile(m.Value));
            });

            WeakReferenceMessenger.Default.Register<QuitAppMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    StopNotification(1);
                    StopNotification(2);
                    Android.OS.Process.KillProcess(Android.OS.Process.MyPid());
                });
            });

            WeakReferenceMessenger.Default.Register<RemoteKeyPlatformActionMessage>(this, (r, m) =>
            {
                SendRemoteKey(m.Value);
            });

            WeakReferenceMessenger.Default.Register<ShowFullscreenMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(() =>
                {
                    SetFullScreen(m.Value);
                });
            });

            WeakReferenceMessenger.Default.Register<ShowDriverPrefrencesMessage>(this, (r, m) =>
            {
                ShowDriverAppPreferences(m.Value);
            });


            WeakReferenceMessenger.Default.Register<ExternalDeviceWriteAccessRestore>(this, (r, m) =>
            {
                RestorePersistedPermission(m.Value);
            });

            WeakReferenceMessenger.Default.Register<OpenURLMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    try
                    {
                        var uri = Android.Net.Uri.Parse(m.Value);
                        var intent = new Intent(Intent.ActionView, uri);
                        intent.AddFlags(ActivityFlags.NewTask);
                        Android.App.Application.Context.StartActivity(intent);
                    } catch (Exception ex)
                    {
                        _loggingService.Error(ex);
                    }
                });
            });

            WeakReferenceMessenger.Default.Register<OpenMailMessage>(this, (r, m) =>
            {
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await Email.Default.ComposeAsync(new EmailMessage
                    {
                        To = new List<string> { "petrjanousek.net@gmail.com" }
                    });
                });
            });

            WeakReferenceMessenger.Default.Register<CheckBatterySettingsMessage>(this, (r, m) =>
            {
                CheckBatterySettings();
            });

            WeakReferenceMessenger.Default.Register<OpenBatteryOptimizationSettingsMessage>(this, (r, m) =>
            {
                OpenBatterySettings();
            });

            WeakReferenceMessenger.Default.Register<CheckDriversRequestMessage>(this, (r, m) =>
            {
                WeakReferenceMessenger.Default.Send(new CheckDriversResultMessage(new CheckDriversResult()
                {
                    DVBT = IsAppAvailable("info.martinmarinov.dvbdriver"),
                    RTLSDR = IsAppAvailable("marto.rtl_tcp_andro")
                }));
            });
        }

        public void SetFullScreen(bool enable)
        {
            _loggingService.Debug($"SetFullScreen: {enable}");

            // created (including the comments) with A.I.

            try
            {
                if (enable)
                {
                    // --- Entering Fullscreen ---

                    // Enable drawing behind the display cutout (notch/hole punch)
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
                    {
                        Window.Attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
                    }

                    // Hide system bars and make layout immersive
                    Window.AddFlags(WindowManagerFlags.Fullscreen);

                    // For API 30+ use InsetsController
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                    {
                        var insetsController = Window.InsetsController;
                        if (insetsController != null)
                        {
                            // Hide all system bars (status bar and navigation bar)
                            insetsController.Hide(WindowInsets.Type.SystemBars());
                            // Set behavior to ensure bars stay hidden until explicitly shown
                            // Casting is still often required for the behavior property as MAUI's interface might not expose it directly.
                            // A safer approach is to manage flags for older versions and use the controller for newer ones.
                            // For the behavior, you might need to fallback to older flags if the controller doesn't behave as expected.
                        }
                    }
                    else
                    {
                        // For older Android versions
                        var uiOptions = (int)Window.DecorView.SystemUiVisibility;
                        uiOptions |= (int)SystemUiFlags.LayoutStable |
                                     (int)SystemUiFlags.LayoutHideNavigation |
                                     (int)SystemUiFlags.LayoutFullscreen |
                                     (int)SystemUiFlags.HideNavigation |
                                     (int)SystemUiFlags.Fullscreen |
                                     (int)SystemUiFlags.ImmersiveSticky;
                        Window.DecorView.SystemUiVisibility = (StatusBarVisibility)uiOptions;
                    }

                    // Optional: Make status bar transparent if desired, helps with seamless look
                    Window.SetStatusBarColor(Android.Graphics.Color.Transparent);
                    // This flag makes the window fill the entire screen, no overscan areas.
                    Window.AddFlags(WindowManagerFlags.LayoutNoLimits);
                }
                else
                {
                    // --- Exit Full Screen ---

                    // Clear the flag that enables drawing behind system bars.
                    Window.ClearFlags(WindowManagerFlags.LayoutInOverscan);

                    // Clear the fullscreen flag.
                    Window.ClearFlags(WindowManagerFlags.Fullscreen);

                    // Reset display cutout mode to default.
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.P)
                    {
                        Window.Attributes.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.Default;
                    }

                    // Restore status bar color (or set to a default if transparent was problematic)
                    // You might want to set this to a theme color if not transparent.
                    Window.SetStatusBarColor(Android.Graphics.Color.Black); // Or your app's default status bar color
                    Window.ClearFlags(WindowManagerFlags.LayoutNoLimits); // Ensure we are not limiting layout

                    // Restore system UI visibility flags.
                    var uiOptions = (int)Window.DecorView.SystemUiVisibility;
                    uiOptions &= ~(int)SystemUiFlags.ImmersiveSticky;
                    uiOptions &= ~(int)SystemUiFlags.Fullscreen;
                    uiOptions &= ~(int)SystemUiFlags.HideNavigation;
                    uiOptions &= ~(int)SystemUiFlags.LayoutHideNavigation;
                    uiOptions &= ~(int)SystemUiFlags.LayoutFullscreen;
                    // Ensure LayoutStable is also considered if it was set.
                    // uiOptions &= ~(int)SystemUiFlags.LayoutStable;

                    // Reapply the (now cleared) flags to ensure the system picks up the changes.
                    // For older versions, this is essential.
                    if (Build.VERSION.SdkInt < BuildVersionCodes.R)
                    {
                        Window.DecorView.SystemUiVisibility = (StatusBarVisibility)uiOptions;
                    }

                    // For Android 11+ (API 30+), explicitly show system bars.
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.R)
                    {
                        var insetsController = Window.DecorView.WindowInsetsController;
                        if (insetsController != null)
                        {
                            insetsController.Show(WindowInsets.Type.SystemBars());
                            // Resetting behavior if it was changed
                            // Note: Direct behavior setting is still tricky. We rely on showing SystemBars.
                        }
                    }

                    // Reset status bar color to default (or your theme's color)
                    // If not reset, it might remain transparent, causing the white box.
                    // You might need to explicitly get the system default or theme color.
                    // A simple way to force a refresh is often just clearing flags.
                    // If the white box persists, consider setting a default color explicitly.
                    // window.SetStatusBarColor(activity.Resources.GetColor(Android.Resource.Color.Transparent, null)); // Example for transparent if needed, or your theme's color
                }

            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void OpenBatterySettings()
        {
            _loggingService.Debug("OpenBatterySettings");

            try
            {
                    var intent = new Intent();
                    intent.SetAction(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings);
                    intent.SetFlags(ActivityFlags.NewTask);
                    Android.App.Application.Context.StartActivity(intent);
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void CheckBatterySettings()
        {
            _loggingService.Debug("CheckBatterySettings");

            try
            {
                var pm = (PowerManager)Android.App.Application.Context.GetSystemService(Context.PowerService);
                bool ignoring = pm.IsIgnoringBatteryOptimizations("net.petrjanousek.DVBTTelevizor");

                WeakReferenceMessenger.Default.Send(new CheckBatterySettingsReplyMessage(ignoring));

                /*
                if (!ignoring)
                {
                    var intent = new Intent();
                    intent.SetAction(Android.Provider.Settings.ActionIgnoreBatteryOptimizationSettings);
                    intent.SetFlags(ActivityFlags.NewTask);
                    Android.App.Application.Context.StartActivity(intent);
                }
                */
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void RequestStoragePermission()
        {
            try
            {
                _loggingService.Debug("RequestStoragePermission");

                int sdkInt = (int)Build.VERSION.SdkInt;

                if (sdkInt >= 29)
                {
                    // Scoped storage requires the system folder picker on Android 10 and later.
                    LaunchFolderPicker();
                }
                else if (sdkInt >= 23 &&
                    (ContextCompat.CheckSelfPermission(this, Manifest.Permission.WriteExternalStorage) != Android.Content.PM.Permission.Granted ||
                     ContextCompat.CheckSelfPermission(this, Manifest.Permission.ReadExternalStorage) != Android.Content.PM.Permission.Granted))
                {
                    ActivityCompat.RequestPermissions(this,
                        new[]
                        {
                            Manifest.Permission.WriteExternalStorage,
                            Manifest.Permission.ReadExternalStorage
                        }, StorageAccessRequestCode);
                }
                else
                {
                    WeakReferenceMessenger.Default.Send(new ExternalDeviceWriteAccessGranted(null));
                }
            } catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        }

        private void LaunchFolderPicker()
        {
            try
            {
                var intent = new Intent(Intent.ActionOpenDocumentTree);
                intent.AddFlags(ActivityFlags.GrantPersistableUriPermission);
                intent.AddFlags(ActivityFlags.GrantReadUriPermission);
                intent.AddFlags(ActivityFlags.GrantWriteUriPermission);
                StartActivityForResult(intent, FolderAccessRequestCode);
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "LaunchFolderPicker failed");
            }
        }

        private void SendRemoteKey(string code)
        {
            _loggingService.Debug($"SendRemoteKey: {code}");

            Android.Views.Keycode keyCode;
            if (Enum.TryParse<Android.Views.Keycode>(code, out keyCode))
            {
                try
                {
                    new Instrumentation().SendKeyDownUpSync(keyCode);
                }
                catch (Exception ex)
                {
                    DispatchKeyEvent(new KeyEvent(KeyEventActions.Down, keyCode));
                }
            }
            else
            {
                _loggingService.Info("SendRemoteKey: invalid key code");
            }
        }

        public override bool DispatchKeyEvent(KeyEvent e)
        {
            try
            {
                if (e.Action == KeyEventActions.Up)
                {
                    return true;
                }

                var code = e.KeyCode.ToString();
                var keyAction = KeyboardDeterminer.GetKeyAction(code);
                var res = new KeyDownMessage(e.KeyCode.ToString());

                if (e.IsLongPress)
                {
                    res.Long = true;
                }

                if (_dispatchKeyEventEnabled)
                {
                    // ignoring ENTER 1 second after DispatchKeyEvent enabled

                    var ms = (DateTime.Now - _dispatchKeyEventEnabledAt).TotalMilliseconds;

                    if (keyAction == KeyboardNavigationActionEnum.OK && ms < 1000)
                    {
                        _loggingService.Debug($"DispatchKeyEvent: {code} -> ignoring OK action");

                        return true;
                    }
                    else
                    {
                        _loggingService.Debug($"DispatchKeyEvent: {code} -> sending to ancestor");
                        return base.DispatchKeyEvent(e);
                    }
                }
                else
                {
                    if (keyAction != KeyboardNavigationActionEnum.None)
                    {
                        _loggingService.Debug($"DispatchKeyEvent: {code} -> sending to application, time: {e.EventTime - e.DownTime}");

                        WeakReferenceMessenger.Default.Send(res);

                        return true;
                    }
                    else
                    {
                        // unknown key

                        _loggingService.Debug($"DispatchKeyEvent: {code} -> unknown key sending to ancestor");
#if DEBUG
                        ShowToastMessage($"<{code}>");
#endif
                        return base.DispatchKeyEvent(e);
                    }
                }
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, $"DispatchKeyEvent error:");
                return true;
            }
        }

        public override bool DispatchGenericMotionEvent(MotionEvent? ev)
        {
            if (ev.Action == MotionEventActions.PointerIndexShift)
            {
                _loggingService.Info($"Wheel action axis: {ev.GetAxisValue(Axis.Vscroll)}");  // https://developer.android.com/reference/android/view/MotionEvent

                if (ev.GetAxisValue(Axis.Vscroll) <= 0)
                {
                    WeakReferenceMessenger.Default.Send(new KeyDownMessage("down"));
                }
                else
                {
                    WeakReferenceMessenger.Default.Send(new KeyDownMessage("up"));
                }

                return true; // disable further mouse wheel event propagation
            }
            else
            {
                return base.DispatchGenericMotionEvent(ev);
            }
        }

        public override bool OnGenericMotionEvent(MotionEvent? e)
        {
            if (e != null && e.Action == MotionEventActions.Scroll)
            {
                float vScroll = e.GetAxisValue(Axis.Vscroll);

                if (vScroll > 0)
                {
                    // Mouse wheel scrolled UP (away from user)
                    WeakReferenceMessenger.Default.Send(new KeyDownMessage("up"));
                }
                else if (vScroll < 0)
                {
                    // Mouse wheel scrolled DOWN (towards user)
                    WeakReferenceMessenger.Default.Send(new KeyDownMessage("down"));
                }
            }

            return base.OnGenericMotionEvent(e);
        }

        private void ShowToastMessage(string message, int AppFontSize = 0)
        {

            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    _instance?.Cancel();
                    _instance = Android.Widget.Toast.MakeText(Android.App.Application.Context, message, ToastLength.Short);

                    TextView textView;
                    Snackbar snackBar = null;

                    var bgColour = Android.Graphics.Color.DarkGray;
                    var txtColour = Android.Graphics.Color.White;

                    var tView = _instance.View;
                    if (tView == null)
                    {
                        // Since Android 11, custom toast is deprecated - using snackbar instead:

                        //Activity activity = CrossCurrentActivity.Current.Activity;
                        var view = FindViewById(Android.Resource.Id.Content);

                        snackBar = Snackbar.Make(view, message, Snackbar.LengthLong);

                        snackBar.View.SetBackgroundColor(bgColour);

                        textView = snackBar.View.FindViewById<TextView>(Resource.Id.snackbar_text);
                        textView.SetTextColor(txtColour);
                    }
                    else
                    {
                        // using Toast

                        //tView.Background.SetColorFilter(Android.Graphics.Color.Gray, PorterDuff.Mode.SrcIn); //Gets the actual oval background of the Toast then sets the color filter
                        textView = (TextView)tView.FindViewById(Android.Resource.Id.Message);
                        //textView.SetShadowLayer(0, 0, 0, Android.Graphics.Color.Transparent); // remove shadow
                        //textView.SetBackgroundColor(Android.Graphics.Color.Transparent);

                        var parent = textView.Parent;
                        if (parent is LinearLayout ll)
                        {
                            ll.SetBackgroundColor(bgColour);
                            ll.SetPadding(15,5,15,5);
                        }
                        textView.SetBackgroundColor(Android.Graphics.Color.Transparent);
                        textView.SetTextColor(txtColour);

                    }

                    var minTextSize = textView.TextSize; // 16

                    //textView.SetTypeface(Typeface.DefaultBold, TypefaceStyle.Bold);
                    //textView.SetTextColor(Android.Graphics.Color.Black);

                    var screenHeightRate = 0;

                    //configuration font size:

                    //Normal = 0,
                    //AboveNormal = 1,
                    //Big = 2,
                    //Biger = 3,
                    //VeryBig = 4,
                    //Huge = 5

                    if (DeviceDisplay.MainDisplayInfo.Height < DeviceDisplay.MainDisplayInfo.Width)
                    {
                        // Landscape

                        screenHeightRate = Convert.ToInt32(DeviceDisplay.MainDisplayInfo.Height / 16.0);
                        textView.SetMaxLines(5);
                    }
                    else
                    {
                        // Portrait

                        screenHeightRate = Convert.ToInt32(DeviceDisplay.MainDisplayInfo.Height / 32.0);
                        textView.SetMaxLines(5);
                    }

                    var fontSizeRange = screenHeightRate - minTextSize;
                    var fontSizePerValue = fontSizeRange / 5;

                    var fontSize = minTextSize + AppFontSize * fontSizePerValue;

                    textView.SetTextSize(Android.Util.ComplexUnitType.Px, Convert.ToSingle(fontSize));

                    if (snackBar != null)
                    {
                        snackBar.Show();
                    }
                    else
                    {
                        _instance.Show();
                    }
                }
                catch (Exception ex)
                {
                    _loggingService.Error(ex);
                }
            });
        }

        private void ShowDriverAppPreferences(string appIdentification)
        {
            try
            {
                var req = new Intent("android.settings.APPLICATION_DETAILS_SETTINGS");
                req.SetData(Android.Net.Uri.Parse($"package:{appIdentification}"));

                StartActivityForResult(req, StartRequestCodeDriverPreferences);
            }
            catch (Exception ex)
            {
                WeakReferenceMessenger.Default.Send(new ToastMessage("Failed to show driver preferences".Translated()));
                _loggingService.Error(ex, "Failed to show driver preferences");
            }
        }

        public bool IsAppAvailable(string packageName)
        {
            try
            {
                var pm = Android.App.Application.Context.PackageManager;
                // GetApplicationInfo throws NameNotFoundException if package not installed
                pm.GetApplicationInfo(packageName, 0);
                return true;
            }
            catch (PackageManager.NameNotFoundException)
            {
                return false;
            }
            catch (Exception ex)
            {
                _loggingService?.Error(ex, "IsAppAvailable failed");
                return false;
            }
        }

        private void InitRTLSDRDriver(int port, int streamPort, int samplerate = 2048000)
        {
            _loggingService.Info($"Initializing RTLSDR driver: port:{port}, sampleRate: {samplerate}");

            MainThread.BeginInvokeOnMainThread(() =>
            {
                try
                {
                    var req = new Intent(Intent.ActionView);
                    req.SetData(Android.Net.Uri.Parse($"iqsrc://-a 127.0.0.1 -p \"{port}\" -s \"{samplerate}\""));
                    //req.SetData(Android.Net.Uri.Parse($"iqsrc://-a 127.0.0.1 -p \"5658\" -s \"2048000\""));

                    req.PutExtra(Intent.ExtraReturnResult, true);
                    _SDRDriverStreamPort = streamPort;
                    _SDRDriverPort = port;

                    _ignoreRequest[StartRequestCodeRTLSDR] = false;
                    StartActivityForResult(req, StartRequestCodeRTLSDR);
                }
                catch (ActivityNotFoundException ex)
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage("Driver is not installed".Translated()));
                    _ignoreRequest[StartRequestCodeRTLSDR] = true;
                    _loggingService.Info("Activity not found");
                    WeakReferenceMessenger.Default.Send(new RTLSDRDriverNotInstalledMessage("Device response timeout".Translated()));
                }
                catch (Exception ex)
                {
                    WeakReferenceMessenger.Default.Send(new ToastMessage("Driver initializing failed".Translated()));
                }
            });
        }

        public async Task InitDriver()
        {
            try
            {
                var req = new Intent(Intent.ActionView);
                var scheme = new Android.Net.Uri.Builder().Scheme("dtvdriver");
                req.SetData(scheme.Build());
                req.PutExtra(Intent.ExtraReturnResult, true);

                var timeoutSecs = 10;
                var startTime = DateTime.Now;
                _waitForinitCancellation = new CancellationTokenSource();

                Task.Run(async () =>
                {
                    try
                    {
                        while ((DateTime.Now - startTime).TotalSeconds < timeoutSecs)
                        {
                            await Task.Delay(200);

                            if (_waitForinitCancellation.IsCancellationRequested)
                            {
                                _waitForinitCancellation?.Dispose();
                                return;
                            }
                        }

                        _loggingService.Info("Device response timeout");
                        WeakReferenceMessenger.Default.Send(new DVBTDriverConnectionFailedMessage("Device response timeout".Translated()));

                    }
                    catch (System.OperationCanceledException)
                    {
                        _waitForinitCancellation?.Dispose();
                    }
                }, _waitForinitCancellation.Token);

                _loggingService.Info("Starting activity");
                _ignoreRequest[StartRequestCode] = false;
                StartActivityForResult(req, StartRequestCode);

            } catch (ActivityNotFoundException e)
            {
                _loggingService.Info("Activity not found");
                _ignoreRequest[StartRequestCode] = true;
                WeakReferenceMessenger.Default.Send(new ToastMessage("Driver is not installed".Translated()));
                WeakReferenceMessenger.Default.Send(new DVBTDriverNotInstalledMessage("Device response timeout".Translated()));
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "InitDriver");
                _waitForinitCancellation?.Cancel();
            }
        }

        private static string GetAndroidDirectory(string specialFolder)
        {
            try
            {
                if (specialFolder == null)
                {
                    // internal storage - always writable directory
                    try
                    {
                        var pathToExternalMediaDirs = Android.App.Application.Context.GetExternalMediaDirs();

                        if (pathToExternalMediaDirs.Length == 0)
                            throw new DirectoryNotFoundException("No external media directory found");

                        return pathToExternalMediaDirs[0].AbsolutePath;
                    }
                    catch
                    {
                        // fallback for older API:

                        var internalStorageDir = Android.App.Application.Context.GetExternalFilesDir(Environment.SpecialFolder.MyDocuments.ToString());

                        return internalStorageDir.AbsolutePath;
                    }
                }
                else
                {
                    // external storage

                    // Android 11 has no access to external files -> using internal storage
                    if (Android.OS.Build.VERSION.SdkInt > Android.OS.BuildVersionCodes.P)
                    {
                        var internalStorageDir = Android.App.Application.Context.GetExternalFilesDir(Environment.SpecialFolder.MyDocuments.ToString());
                        return internalStorageDir.AbsolutePath;
                    }
                    else
                    {

                        var externalFolderPath = Android.OS.Environment.GetExternalStoragePublicDirectory(specialFolder);
                        return externalFolderPath.AbsolutePath;
                    }
                }

            }
            catch
            {
                var dir = Android.App.Application.Context.GetExternalFilesDir("");

                return dir.AbsolutePath;
            }
        }

        private void ProcessDriverConnectResult(Result resultCode, Intent data)
        {
            _waitForinitCancellation?.Cancel();

            if (resultCode == Result.Canceled)
            {
                return;
            }

            if (resultCode == Result.Ok)
            {
                if (data != null)
                {
                    var cfg = new DVBTDriverConfiguration();

                    if (data.HasExtra("ControlPort"))
                        cfg.ControlPort = data.GetIntExtra("ControlPort", 0);

                    if (data.HasExtra("TransferPort"))
                        cfg.TransferPort = data.GetIntExtra("TransferPort", 0);

                    if (data.HasExtra("DeviceName"))
                        cfg.DeviceName = data.GetStringExtra("DeviceName");

                    if (data.HasExtra("ProductIds"))
                        cfg.ProductIds = data.GetIntArrayExtra("ProductIds");

                    if (data.HasExtra("VendorIds"))
                        cfg.VendorIds = data.GetIntArrayExtra("VendorIds");

                    _loggingService.Info($"Received device configuration: {cfg}");

                    cfg.PublicDirectory = GetAndroidDirectory(null);

                    WeakReferenceMessenger.Default.Send(new DriverHasBeenConnectedMessage(cfg));
                }
                else
                {
                    WeakReferenceMessenger.Default.Send(new DVBTDriverConnectionFailedMessage("Bad result".Translated()));
                }
            }
            else
            {
                var errorCodeString = "Bad activity result";

                if (data != null && data.Extras != null && !data.Extras.IsEmpty)
                {
                    if (data.HasExtra("ErrorCode"))
                        errorCodeString = data.GetStringExtra("ErrorCode");

                    foreach (var key in data.Extras.KeySet())
                    {
                        var value = data.Extras.Get(key);
                        _loggingService.Info($"Key: {key}, Value: {value}");
                    }
                }
                WeakReferenceMessenger.Default.Send(new DVBTDriverConnectionFailedMessage(errorCodeString));
            }
        }

        /// <summary>
        /// AI generated code !!!
        /// </summary>
        /// <param name="treeUri"></param>
        /// <returns></returns>
        private string GetFullPathFromTreeUri(Android.Net.Uri treeUri)
        {
            var docId = DocumentsContract.GetTreeDocumentId(treeUri);
            // "primary:Download" / "XXXX-XXXX:MyFolder"

            string[] split = docId.Split(':');
            if (split.Length < 2)
                return null;

            string type = split[0];
            string relativePath = split[1];

            if (type.Equals("primary", StringComparison.OrdinalIgnoreCase))
            {
                return $"{Android.OS.Environment.ExternalStorageDirectory}/{relativePath}";
            }
            else
            {
                return $"/storage/{type}/{relativePath}";
            }
        }

        private void RestorePersistedPermission(string pathUri)
        {
            try
            {
                if (pathUri == null)
                    return;

                var uri = Android.Net.Uri.Parse(pathUri);

                ContentResolver.TakePersistableUriPermission(
                    uri,
                    ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission
                );
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex, "RestorePersistedPermission failed");
            }
        }

        public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Android.Content.PM.Permission[] grantResults)
        {
            base.OnRequestPermissionsResult(requestCode, permissions, grantResults);

            if (requestCode == NotificationPermissionRequestCode)
            {
                if (grantResults.Length == 0 || grantResults[0] != Android.Content.PM.Permission.Granted)
                {
                    _loggingService.Info("Notification permission was denied; background notifications may not be visible");
                }
            }
            else if (requestCode == StorageAccessRequestCode)
            {
                var storageAccessGranted = grantResults.Length >= 2 &&
                    grantResults[0] == Android.Content.PM.Permission.Granted &&
                    grantResults[1] == Android.Content.PM.Permission.Granted;

                if (storageAccessGranted)
                {
                    WeakReferenceMessenger.Default.Send(new ExternalDeviceWriteAccessGranted(null));
                }
                else
                {
                    _loggingService.Info("Legacy storage permission was denied");
                    WeakReferenceMessenger.Default.Send(new ToastMessage("Storage permission is required to write to the selected location"));
                }
            }
        }

        protected override void OnActivityResult(int requestCode, Result resultCode, Intent data)
        {
            try
            {
                if (_ignoreRequest.ContainsKey(requestCode) && _ignoreRequest[requestCode])
                {
                    _loggingService.Debug($"Ignoring activity result for request code: {requestCode}");
                    _ignoreRequest[requestCode] = false; // reset the flag
                    return;
                }

                if (requestCode == StartRequestCode)
                {
                    ProcessDriverConnectResult(resultCode, data);
                }
                if (requestCode == StartRequestCodeRTLSDR)
                {
                    if (resultCode == Result.Ok)
                    {
                        var x = data.GetIntExtra("SDRDriverPort", 1234);
                        var y = data.GetIntExtra("SDRDriverStreamPort", 1235);

                        WeakReferenceMessenger.Default.Send(new DriverHasBeenConnectedMessage(new DVBTDriverConfiguration()
                        {
                            //SupportedTcpCommands = data.GetIntArrayExtra("supportedTcpCommands"),
                            DeviceName = data.GetStringExtra("deviceName"),
                            ControlPort = _SDRDriverPort,
                            TransferPort = _SDRDriverStreamPort,
                            PublicDirectory = GetAndroidDirectory(null)
                        }));

                        //+RestartAudio();
                    }
                    else
                    {
                        var errorMsg = (data == null ? "no description" : data.GetStringExtra("detailed_exception_message"));

                        _loggingService.Info($"Driver Init failed: {errorMsg}");

                        WeakReferenceMessenger.Default.Send(new DVBTDriverConnectionFailedMessage(errorMsg));/*(""));DVBTDriverConfiguration()
                    {
                        ErrorId = data == null ? -1 : data.GetIntExtra("marto.rtl_tcp_andro.RtlTcpExceptionId", -1),
                        ExceptionCode = data == null ? 0 : data.GetIntExtra("detailed_exception_code", 0),
                        DetailedDescription = data == null ? "unknown" : data.GetStringExtra("detailed_exception_message")
                    }));*/
                    }
                }

                if (requestCode == FolderAccessRequestCode && resultCode == Result.Ok && data != null)
                {
                    Android.Net.Uri treeUri = data.Data;

                    _loggingService.Info($"Setting External directory: {treeUri.ToString()}");

                    var takeFlags = data.Flags & (ActivityFlags.GrantReadUriPermission | ActivityFlags.GrantWriteUriPermission);
                    ContentResolver.TakePersistableUriPermission(treeUri, takeFlags);

                    var path = GetFullPathFromTreeUri(treeUri);

                    _loggingService.Info($"full path directory: {path}");

                    WeakReferenceMessenger.Default.Send(new ExternalDeviceWriteAccessGranted(new ExternalDeviceWriteAccessGrantedSettings()
                    {
                        Path = path,
                        PathUri = treeUri.ToString()
                    }));
                }
            } catch(Exception ex)
            {
                _loggingService.Error(ex);
            }
        }
    }
}
