namespace DVBTTelevizor.MAUI
{
    internal sealed class RawPcmPlayer : IRawPcmPlayer
    {
        private readonly Platforms.Android.AndroidAudioTrackPlayer _player = new Platforms.Android.AndroidAudioTrackPlayer();

        public bool IsSupported => _player.IsSupported;

        public void EnsureStarted(int sampleRate, int channels) => _player.EnsureStarted(sampleRate, channels);

        public void PushData(byte[] data) => _player.PushData(data);

        public void Stop() => _player.Stop();

        public void Dispose() => _player.Dispose();
    }
}
