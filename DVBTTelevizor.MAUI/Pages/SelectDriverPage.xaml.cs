
using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;
using LoggerService;
using static System.Net.Mime.MediaTypeNames;

namespace DVBTTelevizor.MAUI;

public partial class SelectDriverPage : ContentPage, IOnKeyDown
{
    private SelectDriverPageViewModel _viewModel;

    private ILoggingService _loggingService;
    private IDriverConnector _driver;
    private ITVConfiguration _configuration;

    private KeyboardFocusableItemList _focusItems;
    private IPublicDirectoryProvider _publicDirectoryProvider;
    private DBStorage _dbStorage;

    public SelectDriverPage(ILoggingService loggingService, IDriverConnector driver, ITVConfiguration tvConfiguration,  IPublicDirectoryProvider publicDirectoryProvider, DBStorage dbStorage)
    {
        InitializeComponent();

        _loggingService = loggingService;
        _driver = driver;
        _configuration = tvConfiguration;
        _publicDirectoryProvider = publicDirectoryProvider;
        _dbStorage = dbStorage;

        BindingContext = _viewModel = new SelectDriverPageViewModel(loggingService, driver, tvConfiguration, publicDirectoryProvider);

        BuildFocusableItems();

        WeakReferenceMessenger.Default.Register<ShowSelectDriverDriverPageMessage>(this, (r, m) =>
        {
            Task.Run(async () => await MainThread.InvokeOnMainThreadAsync(
                        async () =>await ShowPage(m.Value)
                    ));
        });
    }

    private void BuildFocusableItems()
    {
        _focusItems = new KeyboardFocusableItemList();

        _focusItems
            .AddItem(KeyboardFocusableItem.CreateFrom("DVBT", new List<View>() { DVBTDriverButton }))
            .AddItem(KeyboardFocusableItem.CreateFrom("FM", new List<View>() { FMDriverButton }))
            .AddItem(KeyboardFocusableItem.CreateFrom("DAB", new List<View>() { DABDriverButton }));

        //_focusItems.OnItemFocusedEvent += Page_OnItemFocusedEvent;
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        _focusItems.DeFocusAll();
        MainPage.SetToolBarColors(Parent as NavigationPage, Colors.White, Color.FromArgb("#29242a"));

    }

    protected override void OnDisappearing()
    {
        base.OnDisappearing();
        //_tuningSettings.SaveToConfiguration(_configuration);
    }

    public void OnKeyDown(string key, bool longPress)
    {
        _loggingService.Debug($"SelectDriverPage OnKeyDown {key}");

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
                        case "DVBT":
                            WeakReferenceMessenger.Default.Send(new ShowSelectDriverDriverPageMessage(AppDriverTypeEnum.DVBT));
                            break;
                        case "FM":
                            WeakReferenceMessenger.Default.Send(new ShowSelectDriverDriverPageMessage(AppDriverTypeEnum.FM));
                            break;
                        case "DAB":
                            WeakReferenceMessenger.Default.Send(new ShowSelectDriverDriverPageMessage(AppDriverTypeEnum.DAB));
                            break;
                    }
                });
                break;
        }
    }

    public void OnTextSent(string text)
    {
        _loggingService.Debug($"SelectDriverPage OnTextSent {text}");
    }

    private async Task ShowPage(AppDriverTypeEnum driverType)
    {
        var page = MainPage.GetOrCreatePage<DriverPage>(_loggingService, _driver, null, _configuration, _dbStorage, _publicDirectoryProvider) as DriverPage;

        page.PageDriver = driverType;

        await MainPage.ShowPage<DriverPage>(Navigation, page);
    }

    private async void DVBTButton_Clicked(object sender, EventArgs e)
    {
        _loggingService.Debug($"SelectDriverPage: DVBTButton_Clicked");

        _viewModel.CommandDVBT.Execute(null);
    }

    private async void FMButton_Clicked(object sender, EventArgs e)
    {
        _loggingService.Debug($"SelectDriverPage: FMButton_Clicked");

        _viewModel.CommandFM.Execute(null);
    }

    private async void DABButton_Clicked(object sender, EventArgs e)
    {
        _loggingService.Debug($"SelectDriverPage: DABButton_Clicked(object sender, EventArgs e)\r\n");

        _viewModel.CommandDAB.Execute(null);
    }
}