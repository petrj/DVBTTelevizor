namespace DVBTTelevizor.MAUI
{
    internal sealed class RawPcmPlayer : IRawPcmPlayer
    {
        public bool IsSupported => false;

        public void EnsureStarted(int sampleRate, int channels)
        {
        }

        public void PushData(byte[] data)
        {
        }

        public void Stop()
        {
        }

        public void Dispose()
        {
        }
    }
}
