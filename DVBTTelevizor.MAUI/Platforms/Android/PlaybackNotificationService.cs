using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Util;
using AndroidX.Core.Content;

namespace DVBTTelevizor.MAUI
{
    [Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaPlayback)]
    public class PlaybackNotificationService : Service
    {
        private const int PlaybackNotificationId = 1;
        private const string StartPlaybackAction = "net.petrjanousek.DVBTTelevizor.START_PLAYBACK";
        private const string StopPlaybackAction = "net.petrjanousek.DVBTTelevizor.STOP_PLAYBACK";
        private const string ChannelNameExtra = "ChannelName";

        public override IBinder? OnBind(Intent? intent) => null;

        public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
        {
            try
            {
                if (intent?.Action == StartPlaybackAction)
                {
                    var title = intent.GetStringExtra(ChannelNameExtra) ?? string.Empty;
                    var notification = new NotificationHelper(this).CreatePlayNotification(
                        PlaybackNotificationId,
                        title,
                        string.Empty,
                        string.Empty);

                    if (Build.VERSION.SdkInt >= BuildVersionCodes.Q)
                    {
                        StartForeground(PlaybackNotificationId, notification, ForegroundService.TypeMediaPlayback);
                    }
                    else
                    {
                        StartForeground(PlaybackNotificationId, notification);
                    }

                    return StartCommandResult.NotSticky;
                }

                if (intent?.Action == StopPlaybackAction)
                {
                    if (Build.VERSION.SdkInt >= BuildVersionCodes.N)
                    {
                        StopForeground(StopForegroundFlags.Remove);
                    }
                    else
                    {
                        StopForeground(true);
                    }

                    StopSelf(startId);
                    return StartCommandResult.NotSticky;
                }

                StopSelf(startId);
                return StartCommandResult.NotSticky;
            }
            catch (Exception ex)
            {
                Log.Error(nameof(PlaybackNotificationService), $"Unable to update playback foreground service: {ex}");
                StopSelf(startId);
                return StartCommandResult.NotSticky;
            }
        }

        public static void StartPlayback(Context context, string channelName)
        {
            var intent = new Intent(context, typeof(PlaybackNotificationService));
            intent.SetAction(StartPlaybackAction);
            intent.PutExtra(ChannelNameExtra, channelName);

            if (Build.VERSION.SdkInt >= BuildVersionCodes.O)
            {
                ContextCompat.StartForegroundService(context, intent);
            }
            else
            {
                context.StartService(intent);
            }
        }

        public static void StopPlayback(Context context)
        {
            var intent = new Intent(context, typeof(PlaybackNotificationService));
            intent.SetAction(StopPlaybackAction);
            context.StopService(intent);
            new NotificationHelper(context).CloseNotification(PlaybackNotificationId);
        }
    }
}
