using System;

namespace DVBTTelevizor.MAUI
{
    public interface IRawPcmPlayer : IDisposable
    {
        bool IsSupported { get; }
        void EnsureStarted(int sampleRate, int channels);
        void PushData(byte[] data);
        void Stop();
    }
}
