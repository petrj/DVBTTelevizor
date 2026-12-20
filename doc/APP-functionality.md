# DVBTTelevizor — App Architecture, IQ Data Pipeline & Demodulation Process

This document describes how **DVBTTelevizor** handles RTL-SDR IQ data in **FM** (and related **DAB**) mode, from USB/TCP capture through demodulation, spectrum analysis, RDS decoding, recording, and audio playback via **LibVLC**.

> **Package note:** Low-level SDR transport, common DSP utilities, FM/DAB demodulators, and base audio helpers live in NuGet packages referenced by `DVBTTelevizor.TV.csproj` and `DVBTTelevizor.MAUI.csproj`:
> - `RTLSDR` `1.5.1` (`ISDR`, `RTLSDRDriver`, `RTLSDRPCDriver`, `RTLSRDTestDriver`)
> - `RTLSDR.Common` `1.5.9` (`AudioTools`, `SpectrumWorker`, `DataDemodulatedEventArgs`, `BitRateCalculation`, `Wave`, `ThreadWorker<T>`)
> - `RTLSDR.FM` `1.5.4` (`FMDemodulator`, `FMStereoDecoder`, `RDSDecoder`, `RDSData`)
> - `RTLSDR.DAB` `1.6.5` (`DABProcessor`)
> - `RTLSDR.Audio` `1.5.3` (`VLCMediaInput`, `VLCSoundAudioPlayer`)

---

## 1. High-Level Architecture

The solution consists of four projects:

| Project | Role |
| --- | --- |
| `DVBTTelevizor.MAUI` | .NET MAUI UI (`MainPage`, `DriverStatPage`, tuning/settings pages), `BufferedVLCMediaInput`, LibVLC playback, platform bridges (Android & Windows). |
| `DVBTTelevizor.TV` | Driver connectors (`IDriverConnector`, `RTLSDRDriverConnector`, `RTLSDRFMDriverConnector`, `RTLSDRDABDriverConnector`, `RTLSDRTestDriverConnector`, `DVBTDriverConnector`, `RemoteVLCDriverConnector`), configuration, SQLite DB, channels/EPG models. |
| `DVBTTelevizor.Driver` | Protocol DTOs/enums (`DriverStreamTypeEnum`, `DVBTDriverStateEnum`, `DVBTDriverStatus`, etc.). |
| `LibVLCSharp.MAUI.Windows` | Windows `VideoView` hosting wrapper for LibVLC. |

### Key Constants (`RTLSDR.Common.AudioTools`)

| Constant | Value | Meaning |
| --- | --- | --- |
| `FMMinFreq` | `88,000,000 Hz` (88 MHz) | Lower FM band limit |
| `FMMaxFreq` | `108,000,000 Hz` (108 MHz) | Upper FM band limit |
| `FMSampleRate` | `1,000,000 Hz` (1.0 MS/s) | FM IQ sample rate (`2,000,000 bytes/s`) |
| `DABSampleRate` | `2,048,000 Hz` (2.048 MS/s) | DAB IQ sample rate (`4,096,000 bytes/s`) |

---

## 2. End-to-End FM Data Pipeline

```text
RTL-SDR Dongle (USB) / rtl_tcp
        │  (Android: marto.rtl_tcp_andro launched via iqsrc:// Intent)
        │  (Windows / Remote: RTLSDRPCDriver -> rtl_tcp TCP socket)
        ▼
RTLSDRDriver.DataWorkerThreadLoop  (1,000,000-byte read buffer)
        │  OnDataReceived(byte[] Data, int Size)   [2,000,000 B/s u8 I/Q]
        ▼
RTLSDRDriverConnector.OnDataReceived
        ├──► FMDemodulator.AddSamples(Data, Size)  [Queue<byte> protected by lock]
        ├──► SpectrumWorker.AddData(Data, Size)    [FFT size 16384 for tune/signal check]
        └──► RawDataReceived event                 [optional DriverStatPage spectrum view]
                │
                ▼ (FMDemodulator BackgroundWorker thread)
FMDemodulator._worker_DoWork
        │  Waits until _queue.Count >= _bufferSize (102,400 bytes = 51.2 ms)
        │  Copies bytes into _buffer[102,400]
        ▼
  1. LowPassWithMove(_buffer, _demodBuffer, count, 96000, -127)
        │  Centers u8 [0..255] -> s16 via (sample - 127)
        │  Boxcar sum + decimate by downsample = Convert.ToInt32(1_000_000/96_000 + 1) = 11
        │  Output rate = 1,000,000 / 11 = 90,909.09 Hz (~4,654 IQ pairs / block)
        ▼
  2. FMDemodulate(_demodBuffer, decimatedCount, fast: false)
        │  Polar discriminator: atan2(Im(a·conj(b)), Re(a·conj(b))) / π × 16384
        │  Returns short[] (~4,654 baseband MPX samples)
        ▼
  3a. Mono == true  ──► GetBytes() -> 1 ch, 16-bit LE PCM
  3b. Mono == false (default)
        │  FMStereoDecoder.DecodeStereoFromShort()
        │    - 15 kHz LPF (L+R mono)
        │    - 19 kHz BPF (pilot) + PI PLL
        │    - 38 kHz BPF × sin(2·pllPhase) + 15 kHz LPF (L−R)
        │    - Matrix: L = 0.5·((L+R)+(L−R)), R = 0.5·((L+R)−(L−R))
        │  InterleaveStereo(L, R) + ShortsToBytes()
        │  2 ch, 16-bit LE PCM (~18,616 B / block)
        ▼
  4. OnDemodulated event
        ├──► RTLSDRFMDriverConnector.OnDataDemodulated
        │       └──► Optional WAV file recording (Wave.WriteSampleData at 90,909 Hz)
        └──► MainPage.OnRawAudioDemodulated -> ProcessPCMAudioData
                └──► BufferedVLCMediaInput.PushData(ed.Data)
                        └──► LibVLC (:demux=rawaud, s16l, 2 ch, 90909 Hz, caching 400 ms)
                                └──► Audio Output
        │
  5. RDSDecoder.ProcessIQData(_buffer, count)
        │  Decimates 1 MS/s by 2 -> 500 kHz, FM-demodulates MPX,
        │  runs double-precision biquad filters + sin/cos PLL
        ├──► OnServiceFound (FMServiceFoundEventArgs)
        └──► OnDynamicLabelChanged (RadioText)
```

---

## 3. Connection & IQ Capture Details

### 3.1 Driver Selection (`MainPage.InitDriver`)

When `AppDriverTypeEnum.FM` is active:
1. Instantiates `new FMDemodulator(_loggingService)`.
2. Determines `startupFreq` from `_configuration.FMFrequencyKHz * 1000` (defaulted to `AudioTools.FMMinFreq` = 88 MHz if out of range).
3. Selects the `ISDR` backend:
   - **Testing mode:** `RTLSDRTestDriverConnector` (reads prerecorded `.raw` files).
   - **Remote SDR (`AllowRemoteSDR`):** `RTLSDRPCDriver` pointed at `RemoteSDRIP:RemoteSDRPort`.
   - **Local Android:** `RTLSDRDriver` via `Platforms/Android/RTLSDRDriverPlatformImplementation.cs`.
   - **Local Windows:** `RTLSDRPCDriver` via `Platforms/Windows/RTLSDRDriverPlatformImplementation.cs`.
4. Wraps it in `RTLSDRFMDriverConnector`.
5. Calls `_demodulator.Start()`, starting the demodulator `BackgroundWorker`.
6. Enables raw audio output (`_rawAudioEnabled = true`) and subscribes to `_driver.OnRawAudioDemodulated`, `_demodulator.OnDynamicLabelChanged`, and `_demodulator.OnSlideShowChanged`.

### 3.2 Launching the RTL-SDR TCP Server (Android)

`MainPage.SendConnectDriverRequest` dispatches `RTLSDRDriverConnectMessage` with `SDRSampleRate = AudioTools.FMSampleRate` (`1,000,000 Hz`).

`Platforms/Android/MainActivity.cs` handles it by launching `marto.rtl_tcp_andro` via an Android `Intent`:

```text
iqsrc://-a 127.0.0.1 -p "<port>" -s "<samplerate>"
```

### 3.3 TCP IQ Stream Reception (`RTLSDR.RTLSDRDriver`)

- Connects via TCP (`NoDelay = true`, `ReceiveTimeout = 500 ms`, `SendTimeout = 500 ms`).
- Reads the 12-byte `rtl_tcp` header: 4-byte ASCII magic (`RTL0`), 4-byte tuner type (last byte), 4-byte gain count (last byte).
- Spawns two threads:
  - `_dataWorker` (`DataWorkerThreadLoop`): reads raw bytes into a `1,000,000`-byte buffer from `NetworkStream.Read(...)` and invokes `OnDataReceived(buffer, bytesRead)`.
  - `_commandWorker` (`CommandWorkerThreadLoop`): sends control commands (`SetFrequency`, `SetSampleRate`, `SetGain`, `SetGainMode`, `SetAGCMode`, `SetIfGain`, `SetDirectSampling`, `SetFrequencyCorrection`).
- **IQ format:** interleaved unsigned 8-bit samples `[I0, Q0, I1, Q1, ...]`, range `0..255`, DC center around `127`/`128`.
- `RTLSDRFMDriverConnector.Connect()` sets `_driver.Settings.SDRSampleRate = AudioTools.FMSampleRate` (`1,000,000 Hz`), sends tuning/sample-rate commands, and recreates `_spectrumWorker` with the FM sample rate.
- **Demodulator pause & backpressure (`RTLSDRDriverConnector`):** `Stop()` and `StopStream()` set `_demodulatorPaused = true` and call `_demodulator?.Clear()` so IQ samples are not queued while playback is stopped or an online (`SledovaniTV`) channel is playing. `Connect()`, `StartStream()`, `Tune()`, and `RawAudioPlaybackMessage(true)` (when stopped) resume feeding. `OnDataReceived` also enforces `MaxDemodulatorQueueBytes` (`16 MB`) on `_demodulator.QueueSize` to prevent unbounded memory growth if demodulation falls behind under CPU load.

### 3.4 Signal Detection & Spectrum (`SpectrumWorker`)

- `RTLSDRDriverConnector` owns a `SpectrumWorker` (`SpectrumFFTSize = 16384`).
- `AddData` copies each incoming chunk (capped at `2 * FFTSize = 32,768` queued bytes).
- `PrepareBufferFromBytes` converts `u8` to normalized `float` via `(sample - 128) / 128f`.
- `RTLSDRFMDriverConnector.IsOnSpectrumSignal()` scales the spectrum to `1024 × 100`, computes the median noise floor, and checks `SpectrumWorker.GetPeaksAroundCenter(..., thresholdOffset: 15)`.
- `TuneEnhanced` waits 1,000 ms after tuning, then polls `IsOnSpectrumSignal()` up to 10 times every 250 ms.
- `DriverStatPage` maintains its own `SpectrumWorker` (FFT size `16384`) fed by `_driver.RawDataReceived` and redraws via SkiaSharp every 200 ms.

---

## 4. FM Demodulation Details (`RTLSDR.FM`)

### 4.1 Input Buffering (`FMDemodulator`)

- Uses a `Queue<byte>` protected by `lock (_lock)`.
- `AddSamples` enqueues incoming bytes synchronously from the TCP receive thread.
- `_worker_DoWork` waits until `_queue.Count >= _bufferSize` (`102,400 bytes` = `51,200 IQ samples` = `51.2 ms` at 1 MS/s), sleeping `50 ms` when insufficient data is queued.
- Once enough bytes are available, it dequeues `_bufferSize` bytes into `_buffer`.

### 4.2 Low-Pass Filtering & Decimation (`LowPassWithMove`)

- Default `FMDemodulator.Samplerate` is `96,000 Hz`.
- `LowPassWithMove` computes:
  ```csharp
  int downsample = Convert.ToInt32(1000000.0 / samplerate + 1.0); // 11 for 96,000 Hz
  ```
- Subtracts `127` (`moveVector = -127`) from each `I` and `Q` byte and accumulates `11` consecutive samples into `short now_r, now_j` (boxcar / integrate-and-dump filter + decimation by 11).
- Carries `now_r`, `now_j`, and `prev_index` across blocks for continuity.
- **Actual output sample rate:** `1,000,000 / 11 ≈ 90,909 Hz` (~`4,654` or `4,655` IQ pairs per 102,400-byte block).
- `MainPage.GetActualFMSampleRate` and `RTLSDRFMDriverConnector.OnDataDemodulated` convert the reported `96,000 Hz` rate to `90,909 Hz` so LibVLC playback and WAV recording match the true sample rate.

### 4.3 Frequency Discriminator (`FMDemodulate`)

- Uses polar discrimination on consecutive complex IQ samples `a = (I[n], Q[n])`, `b = (I[n-1], Q[n-1])`:
  - `Re = ar * br + aj * bj`
  - `Im = aj * br - ar * bj`
  - `out = (short)(Math.Atan2(Im, Re) / 3.14159 * 16384.0)`
- Carries `pre_r` and `pre_j` from the final IQ pair of the previous block.
- Writes output in-place into the first half of `lp[]` and copies `count / 2` shorts into a newly allocated `short[]`.

### 4.4 Stereo Decoding (`FMStereoDecoder`)

When `Mono == false` (default):
1. Converts `short[]` baseband to normalized `float[]` (`sample / 32768f`).
2. Filters baseband through:
   - `lowpassMono`: biquad LPF at `15,000 Hz`, `Q = 0.707` → `(L + R)`
   - `bandpassPilot`: biquad BPF at `19,000 Hz`, `Q = 0.707` → 19 kHz pilot
   - `bandpassStereoSub`: biquad BPF at `38,000 Hz`, `Q = 0.707` → `(L − R)` DSB-SC
3. Tracks the 19 kHz pilot phase with a PI phase-locked loop (`pllKp = 0.02`, `pllKi = 0.0005`).
4. Demodulates `(L − R)` by multiplying `bandpassStereoSub` output by `Math.Sin(2 * pllPhase)`, then filters with `lowpassLR` (`15,000 Hz`, `Q = 0.707`).
5. Computes `L = 0.5 * (mono + diff)`, `R = 0.5 * (mono - diff)`, clamps to `[-1, 1]`, scales by `32767`, interleaves `[L0, R0, L1, R1, ...]`, and packs little-endian bytes (`ShortsToBytes`).
6. Emits `DataDemodulatedEventArgs` (`16-bit`, `2 ch` stereo or `1 ch` mono, ~`18,616 B` stereo per ~`51.2 ms` block).

### 4.5 RDS Decoding (`RDSDecoder`)

- Created by `FMDemodulator` with `inputSampleRate = 1,000,000`.
- `_downsampleFactor = Math.Max(1, 1_000_000 / 500_000) = 2` → runs at `500,000 Hz`.
- Runs synchronously in `FMDemodulator._worker_DoWork` after each audio block is emitted:
  - Executes `LowPassRDS` + `FMDemodulateRDS` on the 102,400-byte IQ buffer.
  - Filters pilot and RDS subcarrier with double-precision biquads and PLL tracking.
- Raises `OnServiceFound` (`FMServiceFoundEventArgs`) once per tune when RDS is detected and `OnDynamicLabelChanged` when new RadioText arrives.
- `MainPage.OnDynamicLabelChanged` and `MainPage.OnSlideShowChanged` ignore events when the active channel is `SledovaniTV`, and `OnDynamicLabelChanged` dispatches `NotifyChanges()` / `NotifyChannelChange()` onto `MainThread`.

---

## 5. Audio Buffering, Playback (LibVLC) & Recording

### 5.1 LibVLC Initialization (`MainPage.InitializeVLC`)

Global LibVLC options:
```csharp
--avcodec-hw=any
--file-caching=3000
--network-caching=3000
--live-caching=3000
```

### 5.2 Stream Adapter (`BufferedVLCMediaInput`)

`DVBTTelevizor.MAUI/BufferedVLCMediaInput.cs` implements `LibVLCSharp.Shared.MediaInput` for both FM PCM and DAB AAC streams:
- Uses a bounded `ConcurrentQueue<byte[]>` (`MaxQueuedChunks = 128`) with an `AutoResetEvent` wakeup signal.
- Preserves partial-chunk leftovers (`_leftover` / `_leftoverOffset`) across `Read` calls so no bytes are dropped.
- Returns immediately once data is copied instead of blocking to fill the full request size; opportunistically appends already-queued chunks up to `MaxDataRequestSize`.
- Enforces `FrameAlignment` (`channels * 2` bytes for s16l PCM, `1` for AAC) on `Read` requests.
- Returns `0` cleanly on `Close()` / EOF.
- Managed via `MainPage.ResetRawAudioInput(...)`, which closes, clears, and disposes the input on stop, driver disconnect, driver switch, and channel changes.

### 5.3 FM PCM Playback vs. DAB AAC Playback (LibVLC)

| Setting | FM (`ProcessPCMAudioData`) | DAB (`ProcessAACAudioData`) |
| --- | --- | --- |
| Demuxer | `rawaud` (`s16l`) | `aac` (ADTS frames) |
| Sample rate passed to VLC | `90,909 Hz` (via `GetActualFMSampleRate`) | ADTS header rate |
| `MaxDataRequestSize` | `32,768` bytes | `8,192` bytes |
| `MaxQueuedChunks` | `256` | `128` |
| `FrameAlignment` | `channels * 2` (`4` stereo / `2` mono) | `1` |
| `:live-caching` | `600 ms` | `200 ms` |
| `:file-caching` | `600 ms` | `200 ms` |

### 5.4 Native Android Audio (`AndroidAudioTrackPlayer` / `IRawPcmPlayer`)

- When `UseAndroidAudioTrack` is enabled on Android (`UseNativePcmPlayer`), `ProcessPCMAudioData` routes FM PCM directly to `AndroidAudioTrackPlayer` (`Android.Media.AudioTrack`, `Encoding.Pcm16bit`, buffer `max(6 × minBuf, 350 ms)`, `MaxQueuedChunks = 128`) instead of LibVLC `rawaud`, reducing CPU overhead on Android TV devices.
- `FMDemodulator.Mono` is synchronized with `_configuration.FMMono` during driver initialization, `OnAppearing`, and `ActionPlay`.
- `RawAudioPlaybackMessage` enables/disables raw audio output for tuning and driver pages (`TuningModePage`, `TuningFrequenciesPage`, `TuningProgressPage`, `DriverPage`) and resumes `_driver.StartStream()` when stopped.

### 5.5 Stream Monitoring & Startup Guards (`CheckStream` / `RefreshGUI` / `ActionPlay`)

- `CheckStream()` skips `MediaPlayer.Stop()` / `Play()` restarts when `UseNativePcmPlayer` is active for `RAWPCMAudio`, when waiting for the first raw audio frame (`_vlcRawAudioInput == null`), or while `MediaPlayer.State` is `VLCState.Opening` or `VLCState.Buffering` (preventing DAB startup interruptions).
- `RefreshGUI()` skips `FixVideo(true)` for audio-only raw streams (`RAWPCMAudio` / `RAWAACAudio`, excluding `SledovaniTV`).
- `ActionPlay()` preserves `_media` for `RAWPCMAudio` / `RAWAACAudio` streams so it does not overwrite a `Media` already created on the demodulator thread.

### 5.6 WAV Recording (`RTLSDRFMDriverConnector`)

- `StartRecording(path)` generates `yyyyMMdd_HHmmss_<freq>.wav`.
- `OnDataDemodulated` lazily creates a `Wave` file (correcting `96,000 Hz` → `90,909 Hz`) and appends `dargs.Data` via `WriteSampleData`.
- `StopRecording()` closes the file and returns its filename.
