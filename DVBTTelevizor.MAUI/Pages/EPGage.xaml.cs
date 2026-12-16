using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;
using LoggerService;
using Microsoft.Maui.Controls.PlatformConfiguration;
using Microsoft.Maui.Layouts;
using MPEGTS;
using System.Collections.ObjectModel;
using System.Linq.Expressions;
using static System.Net.Mime.MediaTypeNames;

namespace DVBTTelevizor.MAUI;


public enum EPGPageActiveItemEnum
{
    List,
    EPG,
    LeftButton,
    RightButton
}

public partial class EPGPage : ContentPage, IOnKeyDown
{
    private EPGPageViewModel _epgPageViewModel;
    private ILoggingService _loggingService;

    private bool IsPortrait { get; set; } = false;
    private Size _lastAllocatedSize = new Size(-1, -1);

    private Rect LandscapeItemsPosition { get; } = new Rect(0.0, 0.5, 0.4, 1.0);
    private Rect LandscapeDetailPosition { get; } = new Rect(1.0, 0.0, 0.6, 1.0);

    private Rect PortraitItemsPosition { get; } = new Rect(0.5, 0.0, 1.0, 0.4);
    private Rect PortraitDetailPosition { get; } = new Rect(0.5, 1.0, 1.0, 0.6);

    private DateTime _lastLongTappedTime = DateTime.MinValue;

    public EPGPage(ILoggingService loggingService, IDriverConnector driver, ITVConfiguration tvConfiguration, IPublicDirectoryProvider publicDirectoryProvider)
    {
        InitializeComponent();

        _loggingService = loggingService;

        BindingContext = _epgPageViewModel = new EPGPageViewModel(loggingService, driver, tvConfiguration, publicDirectoryProvider);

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

        WeakReferenceMessenger.Default.Send(new ChangedSizeMessage(new Size(width, height)));

        Task.Run(async () => await RefreshGUI());
    }

    private async Task RefreshGUI()
    {
        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            EPGAbsoluteLayout.InvalidateMeasure();
            EPGRefreshView.InvalidateMeasure();
            EPGListView.InvalidateMeasure();

            AbsoluteLayout.SetLayoutFlags(EPGRefreshView, AbsoluteLayoutFlags.All);
            AbsoluteLayout.SetLayoutFlags(EPGDetailGrid, AbsoluteLayoutFlags.All);

            if (IsPortrait)
            {
                // Refresh GUI for portrait mode
                AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, PortraitDetailPosition);
                AbsoluteLayout.SetLayoutBounds(EPGRefreshView, PortraitItemsPosition);
            }
            else
            {
                // Refresh GUI for landscape mode
                AbsoluteLayout.SetLayoutBounds(EPGDetailGrid, LandscapeDetailPosition);
                AbsoluteLayout.SetLayoutBounds(EPGRefreshView, LandscapeItemsPosition);
            }
        });

        await _epgPageViewModel.NotifyChange();
    }

    protected override void OnAppearing()
    {
        base.OnAppearing();

        MainPage.SetToolBarColors(Parent as NavigationPage, Colors.White, Color.FromArgb("#29242a"));
    }

    public async Task Refresh()
    {
        await _epgPageViewModel.RefreshOnlineEvents();
        if (_epgPageViewModel?.RefreshCommand?.CanExecute(null) == true)
        {
            await _epgPageViewModel.RefreshCommand.ExecuteAsync(null);
        }
    }

    public Channel? Channel
    {
        get
        {
            return _epgPageViewModel?.Channel;
        }
        set
        {
            if (_epgPageViewModel == null)
                return;

            _epgPageViewModel.Channel = value;

            _epgPageViewModel.Channel?.NotifyChanges();

            Task.Run(async () =>
            {
                if (_epgPageViewModel?.RefreshCommand?.CanExecute(null) == true)
                {
                    await _epgPageViewModel.RefreshCommand.ExecuteAsync(null);
                }
            });
        }
    }

    public ObservableCollection<Channel>? Channels
    {
        get
        {
            return _epgPageViewModel?.Channels;
        }
        set
        {
            if (_epgPageViewModel == null)
                return;

            _epgPageViewModel.Channels = value;
        }
    }
    public DBStorage? DB
    {
        get
        {
            return _epgPageViewModel?.DB;
        }
        set
        {
            if (_epgPageViewModel == null)
                return;

            _epgPageViewModel.DB = value;
        }
    }

    public SledovaniTV.SledovaniTV? IPTV
    {
        get
        {
            return _epgPageViewModel?.IPTV;
        }
        set
        {
            if (_epgPageViewModel == null)
                return;

            _epgPageViewModel.IPTV = value;
        }
    }

    private void HandleListKeyDown(KeyboardNavigationActionEnum keyAction)
    {
        _loggingService.Debug($"EPGPage HandleListKeyDown {keyAction}");

        switch (keyAction)
        {
            case KeyboardNavigationActionEnum.Down:
                _epgPageViewModel?.SelectNextItem();
                Task.Run(async () => await FocusSelectedItem());
                break;
            case KeyboardNavigationActionEnum.Up:
                _epgPageViewModel?.SelectPreviousItem();
                Task.Run(async () => await FocusSelectedItem());
                break;
        }

        _epgPageViewModel?.NotifyChange();
    }

    private void HandleEPGGridKeyDown(KeyboardNavigationActionEnum keyAction)
    {
        _loggingService.Debug($"EPGPage HandleEPGGridKeyDown {keyAction}");

        switch (keyAction)
        {
            case KeyboardNavigationActionEnum.Down:
                // scroll down
                Task.Run(async () =>
                {
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(
                        SelectedChannelEPGDescriptionScrollView.ScrollX,
                        SelectedChannelEPGDescriptionScrollView.ScrollY + 50, false);
                    });
                });
                break;
            case KeyboardNavigationActionEnum.Up:
                // scroll up
                Task.Run(async () =>
                {
                    await MainThread.InvokeOnMainThreadAsync(async () =>
                    {
                        await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(
                        SelectedChannelEPGDescriptionScrollView.ScrollX,
                        SelectedChannelEPGDescriptionScrollView.ScrollY - 50, false);
                    });
                });
                break;
        }
    }

    private void HandleButtonsKeyDown(KeyboardNavigationActionEnum keyAction)
    {
        _loggingService.Debug($"EPGPage HandleButtonsKeyDown {keyAction}");

        switch (keyAction)
        {
            case KeyboardNavigationActionEnum.OK:

                if (_epgPageViewModel?.ActiveItem == EPGPageActiveItemEnum.LeftButton)
                {
                    LeftToolbarItem_Clicked(this, EventArgs.Empty);
                }
                else if (_epgPageViewModel?.ActiveItem == EPGPageActiveItemEnum.RightButton)
                {
                    RightToolbarItem_Clicked(this, EventArgs.Empty);
                }
                break;
        }
    }

    private void HandleSwitchFocusKeyDown(KeyboardNavigationActionEnum keyAction)
    {
        switch (keyAction)
        {
            case KeyboardNavigationActionEnum.Right:

                switch (_epgPageViewModel?.ActiveItem)
                {
                    case EPGPageActiveItemEnum.List:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.EPG;
                        _epgPageViewModel?.SelectedItem?.Focused = false;
                        _epgPageViewModel?.SelectedItem?.NotifyChanges();
                        break;
                    case EPGPageActiveItemEnum.EPG:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.LeftButton;
                        Task.Run(async () => { await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(0, 0, false); });
                        break;
                    case EPGPageActiveItemEnum.LeftButton:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.RightButton;
                        break;
                    case EPGPageActiveItemEnum.RightButton:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.List;
                        _epgPageViewModel?.SelectedItem?.Focused = true;
                        _epgPageViewModel?.SelectedItem?.NotifyChanges();
                        break;
                }

                break;
            case KeyboardNavigationActionEnum.Left:

                switch (_epgPageViewModel?.ActiveItem)
                {
                    case EPGPageActiveItemEnum.List:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.RightButton;
                        _epgPageViewModel?.SelectedItem?.Focused = false;
                        _epgPageViewModel?.SelectedItem?.NotifyChanges();
                        break;
                    case EPGPageActiveItemEnum.EPG:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.List;
                        _epgPageViewModel?.SelectedItem?.Focused = true;
                        _epgPageViewModel?.SelectedItem?.NotifyChanges();
                        break;
                    case EPGPageActiveItemEnum.LeftButton:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.EPG;
                        Task.Run(async () => { await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(0, 0, false); });
                        break;
                    case EPGPageActiveItemEnum.RightButton:
                        _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.LeftButton;
                        break;
                }

                break;
        }
    }

    public async Task FocusSelectedItem()
    {
        await _epgPageViewModel.NotifyChange();

        await MainThread.InvokeOnMainThreadAsync(async () =>
        {
            if (_epgPageViewModel.SelectedItem == null)
            {
                return;
            }

            try
            {
                _epgPageViewModel.SelectedItem.Focused = true;
                _epgPageViewModel.SelectedItem.NotifyChanges();

                EPGListView.ScrollTo(_epgPageViewModel.SelectedItem, position: ScrollToPosition.MakeVisible, animate: false);

                await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(0, 0, false);
            }
            catch (Exception ex)
            {
                _loggingService.Error(ex);
            }
        });
    }


    public void OnKeyDown(string key, bool longPress)
    {
        _loggingService.Debug($"EPGPage Page OnKeyDown {key}");

        // handle special keys

        switch (key.ToLower())
        {
            case "end":
            case "moveend":
                _epgPageViewModel?.SelectLastItem();
                Task.Run(async () => await FocusSelectedItem());
                return;
            case "home":
            case "movehome":
                _epgPageViewModel?.SelectFirstItem();
                Task.Run(async () => await FocusSelectedItem());
                return;
            case "mediafastforward":
            case "mediaforward":
            case "pagedown":
                _epgPageViewModel?.SelectNextItem(true);
                Task.Run(async () => await FocusSelectedItem());
                return;
            case "mediarewind":
            case "mediafastrewind":
            case "pageup":
                _epgPageViewModel?.SelectPreviousItem(true);
                Task.Run(async () => await FocusSelectedItem());
                return;
            case "green":
            case "proggreen":
            case "f10":
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await Navigation.PopAsync();
                });
                return;
        }

        var keyAction = KeyboardDeterminer.GetKeyAction(key);

        // handle
        //  - left/right key actions for switching between list/epg/buttons
        //  - back key action for going back to the previous page
        //
        switch (keyAction)
        {
            case KeyboardNavigationActionEnum.Right:
            case KeyboardNavigationActionEnum.Left:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    HandleSwitchFocusKeyDown(keyAction);
                });
                Task.Run(async () => { await _epgPageViewModel.NotifyChange(); });
                return;
            case KeyboardNavigationActionEnum.Back:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    await Navigation.PopAsync();
                });
                return;
        }

        // handle key actions based on the active item

        switch (_epgPageViewModel?.ActiveItem)
        {
            case EPGPageActiveItemEnum.List:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    HandleListKeyDown(keyAction);
                });
                return;
            case EPGPageActiveItemEnum.EPG:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    HandleEPGGridKeyDown(keyAction);
                });
                return;
            case EPGPageActiveItemEnum.LeftButton:
            case EPGPageActiveItemEnum.RightButton:
                MainThread.BeginInvokeOnMainThread(async () =>
                {
                    HandleButtonsKeyDown(keyAction);
                });
                return;
        }
    }

    public void OnTextSent(string text)
    {
        _loggingService.Debug($"AboutPage Page OnTextSent {text}");
    }

    private void OnEventItem_Tapped(object sender, TappedEventArgs e)
    {
        _loggingService.Debug($"OnEventItem_Tapped");
        if (e.Parameter is EventItem eventItem)
        {
            _loggingService.Debug($"OnEventItem_Tapped: {eventItem.EventName}");
        }
    }

    private void LeftToolbarItem_Clicked(object sender, EventArgs e)
    {
        _loggingService.Debug($"LeftToolbarItem_Clicked");

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            _epgPageViewModel?.SelectPreviousChannel();
            _epgPageViewModel?.RefreshCommand.Execute(null);
            EPGListView.ScrollTo(_epgPageViewModel?.SelectedItem, position: ScrollToPosition.MakeVisible, animate: false);
        });
    }

    private void RightToolbarItem_Clicked(object sender, EventArgs e)
    {
        _loggingService.Debug($"RightToolbarItem_Clicked");

        MainThread.BeginInvokeOnMainThread(async () =>
        {
            _epgPageViewModel?.SelectNextChannel();
            _epgPageViewModel?.RefreshCommand.Execute(null);
            EPGListView.ScrollTo(_epgPageViewModel?.SelectedItem, position: ScrollToPosition.MakeVisible, animate: false);
        });
    }

    private void OnItem_Tapped(object sender, TappedEventArgs e)
    {
        _loggingService.Info("OnItem_Tapped");

        // this event is fired immedietly after LongTappedEvent!
        if ((DateTime.Now - _lastLongTappedTime).TotalMilliseconds < 1000)
        {
            return;
        }

        if (sender is Grid grid && grid.BindingContext is EPGEventItem item)
        {
            MainThread.BeginInvokeOnMainThread(async () =>
            {
                _epgPageViewModel?.SelectItem(item);
                await SelectedChannelEPGDescriptionScrollView.ScrollToAsync(0, 0, false);;
                _epgPageViewModel?.ActiveItem = EPGPageActiveItemEnum.List;
                _epgPageViewModel?.NotifyChange();
            });
        }
    }

    private void OnItem_LongTapped(object sender, EventArgs e)
    {
        _lastLongTappedTime = DateTime.Now;
    }
}