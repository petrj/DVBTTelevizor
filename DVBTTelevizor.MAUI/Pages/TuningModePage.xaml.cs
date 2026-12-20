
using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;
using LoggerService;
using static System.Net.Mime.MediaTypeNames;

namespace DVBTTelevizor.MAUI;

public partial class TuningModePage : ContentPage, IOnKeyDown, ITuningPage
{
    private TuningModePageViewModel _viewModel;

    private ILoggingService _loggingService;
    private IDriverConnector _driver;
    private ITVConfiguration _configuration;
    private IPublicDirectoryProvider _publicDirectoryProvider;
    private DBStorage _dbStorage;

    private KeyboardFocusableItemList _focusItems;

    public TuningModePage(ILoggingService loggingService, IDriverConnector driver, ITVConfiguration tvConfiguration,  IPublicDirectoryProvider publicDirectoryProvider, DBStorage dbStorage)
    {
        InitializeComponent();

        _loggingService = loggingService;
        _driver = driver;
        _configuration = tvConfiguration;
        _publicDirectoryProvider = publicDirectoryProvider;
        _dbStorage = dbStorage;

        BindingContext = _viewModel = new TuningModePageViewModel(loggingService, driver, tvConfiguration, publicDirectoryProvider);

        _viewModel.Settings = new TuningSettings(_loggingService);

        BuildFocusableItems();
    }

    public void UpdateSettings(TuningSettings tuningSettings)
    {
        _viewModel.Settings = tuningSettings;
    }

    private void BuildFocusableItems()
    {
        _focusItems = new KeyboardFocusableItemList();

        _focusItems
            .AddItem(KeyboardFocusableItem.CreateFrom("Auto", new List<View>() { AutoScanButton }))
            .AddItem(KeyboardFocusableItem.CreateFrom("Manual", new List<View>() { ManualScanButton }))
            .AddItem(KeyboardFocusableItem.CreateFrom("Tune", new List<View>() { TuneButton }));

        //_focusItems.OnItemFocusedEvent += Page_OnItemFocusedEvent;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        if (_driver?.DriverType == AppDriverTypeEnum.FM)
        {
            WeakReferenceMessenger.Default.Send(new RawAudioPlaybackMessage(true));
        }

        _focusItems.DeFocusAll();
        MainPage.SetToolBarColors(Parent as NavigationPage, Colors.White, Color.FromArgb("#29242a"));
    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();

        if (_driver?.DriverType == AppDriverTypeEnum.FM)
        {
            WeakReferenceMessenger.Default.Send(new RawAudioPlaybackMessage(false));
        }
    }


    public void OnKeyDown(string key, bool longPress)
    {
        _loggingService.Debug($"TuningModePage Page OnKeyDown {key}");

        var keyAction = KeyboardDeterminer.GetKeyAction(key);

        switch (keyAction)
        {
            case KeyboardNavigationActionEnum.Down:
            case KeyboardNavigationActionEnum.Right:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    _focusItems.FocusNextItem();
                });
                break;

            case KeyboardNavigationActionEnum.Up:
            case KeyboardNavigationActionEnum.Left:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    _focusItems.FocusPreviousItem();
                });
                break;

            case KeyboardNavigationActionEnum.Back:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await Navigation.PopAsync();
                });
                break;

            case KeyboardNavigationActionEnum.OK:

                if (_focusItems.FocusedItem == null)
                    return;

                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    switch (_focusItems.FocusedItem.Name)
                    {
                        case "Auto":
                            AutoScanButton_Clicked(this, new EventArgs());
                            break;
                        case "Manual":
                            ManualScanButton_Clicked(this, new EventArgs());
                            break;
                        case "Tune":
                            TuneButton_Clicked(this, new EventArgs());
                            break;
                    }
                });
                break;
        }
    }

    public void OnTextSent(string text)
    {
        _loggingService.Debug($"TuningModePage Page OnTextSent {text}");
    }

    private async void AutoScanButton_Clicked(object sender, EventArgs e)
    {
        try
        {
            _loggingService.Debug($"TuningModePage: AutoScanButton_Clicked");
            await ShowPage<TuningProgressPage>(TuneModeEnum.Automatic);
        }
        catch (Exception ex)
        {
            _loggingService.Error(ex);
        }
    }

    public async Task ShowPage<T>(TuneModeEnum mode) where T : Page
    {
        var page = MainPage.GetOrCreatePage<T>(_loggingService, _driver, null, _configuration, _dbStorage, _publicDirectoryProvider);

        _viewModel?.Settings.TuningMode = mode;

        if (_configuration.AppDriverType == TV.AppDriverTypeEnum.DVBT)
        {
            switch (mode)
            {
                case TuneModeEnum.Automatic:
                    _viewModel?.Settings.DVBT = true;
                    _viewModel?.Settings.DVBT2 = true;
                    _viewModel?.Settings.TuneDVBTPreferred = false;
                    break;
                case TuneModeEnum.Manual:

                    _viewModel?.Settings.DVBT = _configuration.TuneDVBTEnabled;
                    _viewModel?.Settings.DVBT2 = _configuration.TuneDVBT2Enabled;
                    _viewModel?.Settings.TuneDVBTPreferred = _configuration.TuneDVBTPreferred;

                    break;
                case TuneModeEnum.Frequency:

                    _viewModel?.Settings.DVBT = _configuration.TuneDVBTEnabled;
                    _viewModel?.Settings.DVBT2 = _configuration.TuneDVBT2Enabled;
                    _viewModel?.Settings.TuneDVBTPreferred = _configuration.TuneDVBTPreferred;


                    break;
            }
        }
        //} else if (_configuration.AppDriverType == TV.AppDriverTypeEnum.FM)
        //{
        //    _viewModel?.Settings.SetFMSettings();
        //}
        //else if (_configuration.AppDriverType == TV.AppDriverTypeEnum.DAB)
        //{
        //    _viewModel?.Settings.SetDABSettings();
        //}

        switch (mode)
        {
            case TuneModeEnum.Automatic:
            case TuneModeEnum.Frequency:
                _viewModel?.Settings.FrequencyFromKHz = _viewModel.Settings.DefaultFrequencyMinKHz;
                _viewModel?.Settings.FrequencyToKHz = _viewModel.Settings.DefaultFrequencyMaxKHz;
                _viewModel?.Settings.FrequencyKHz = _viewModel.Settings.FrequencyKHz;
                break;
            case TuneModeEnum.Manual:
                _viewModel?.Settings.FrequencyFromKHz = _viewModel.Settings.FrequencyFromKHz;
                _viewModel?.Settings.FrequencyToKHz = _viewModel.Settings.FrequencyToKHz;
                _viewModel?.Settings.FrequencyKHz = _viewModel.Settings.FrequencyKHz;
                break;
        }

        if (page is ITuningPage tuPage)
        {
            tuPage.UpdateSettings(_viewModel?.Settings);
        }

        if (page is TuningProgressPage tp)
        {
            tp.ResetTune(true);
        }
        await MainPage.ShowPage<T>(Navigation, page);
    }

    private async void ManualScanButton_Clicked(object sender, EventArgs e)
    {
        try
        {
            _loggingService.Debug($"TuningModePage: ManualScanButton_Clicked");

            if (_viewModel.Settings.DVBT || _viewModel.Settings.DVBT2)
            {
                await ShowPage<TuningSelectDVBTPage>(TuneModeEnum.Manual);
            }
            else
            {
                await ShowPage<TuningFrequenciesPage>(TuneModeEnum.Manual);
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error(ex);
        }
    }

    private async void TuneButton_Clicked(object sender, EventArgs e)
    {
        try
        {
            _loggingService.Debug($"TuningModePage: TuneButton_Clicked");

            if (_viewModel.Settings.DVBT || _viewModel.Settings.DVBT2)
            {
                await ShowPage<TuningSelectDVBTPage>(TuneModeEnum.Frequency);
            }
            else
            {
                await ShowPage<TuningProgressPage>(TuneModeEnum.Frequency);
            }
        }
        catch (Exception ex)
        {
            _loggingService.Error(ex);
        }
    }
}