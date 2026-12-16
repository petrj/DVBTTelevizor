using CommunityToolkit.Mvvm.Messaging;
using DVBTTelevizor.MAUI.Messages;
using DVBTTelevizor.TV;

namespace DVBTTelevizor.MAUI
{
    public partial class App : Application
    {
        private MainPage _mp;
        private bool _resuming = false;

        public App(MainPage mp)
        {
            InitializeComponent();

            _mp = mp;
            MainPage = new NavigationPage(_mp);
        }

        protected override void OnStart()
        {
            // always check driver change when appearing main page
            WeakReferenceMessenger.Default.Send(new CheckDriversRequestMessage(null));
        }

        protected override async void OnSleep()
        {
            if (_mp.Configuration.PlayOnBackground)
                return;

            try
            {
                await _mp.ActionStop(true);
            }
            catch (Exception ex)
            {
                _mp.LogBackgroundException(ex, "Stopping playback while the app sleeps");
            }
        }

        protected override async void OnResume()
        {
            if (_resuming)
                return;

            _resuming = true;
            try
            {
                // always check driver change when appearing main page
                WeakReferenceMessenger.Default.Send(new CheckDriversRequestMessage(null));

                if (_mp.PlayingState != PlayingStateEnum.Stopped)
                {
                    await _mp.FixVideo(true);
                }
                else
                {
                    _mp.SetFixVideNeeded();
                }

                await _mp.FocusSelectedChannel();
            }
            catch (Exception ex)
            {
                _mp.LogBackgroundException(ex, "Resuming the app");
            }
            finally
            {
                _resuming = false;
            }
        }
    }
}
