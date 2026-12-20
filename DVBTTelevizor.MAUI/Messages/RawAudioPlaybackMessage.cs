using CommunityToolkit.Mvvm.Messaging.Messages;

namespace DVBTTelevizor.MAUI.Messages
{
    internal class RawAudioPlaybackMessage : ValueChangedMessage<bool>
    {
        public RawAudioPlaybackMessage(bool value) : base(value)
        {
        }
    }
}
