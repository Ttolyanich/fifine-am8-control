#pragma warning disable CS0618
using NAudio.CoreAudioApi;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;

namespace FifineAm8Control;

public sealed class OutputDeviceInfo
{
    public string Id { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public override string ToString() => FriendlyName;
}

public sealed class SidetoneEngine : IDisposable
{
    private readonly Action<string> _log;
    private readonly object _sync = new();

    private MMDevice? _captureDev;
    private MMDevice? _renderDev;
    private WasapiCapture? _capture;
    private WasapiOut? _output;
    private BufferedWaveProvider? _buffer;
    private EqSampleProvider? _eqProvider;
    private VolumeSampleProvider? _volumeProvider;

    private float _volume = 0.70f;
    private bool _running;
    private EqBandSetting[] _eqBands = AppSettings.CreateDefaultEqBands();
    private bool _eqEnabled = true;

    public bool IsRunning => _running;
    public float Volume => _volume;

    public SidetoneEngine(Action<string> log)
    {
        _log = log;
    }

    public static List<OutputDeviceInfo> GetOutputDevices()
    {
        var list = new List<OutputDeviceInfo>();
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            var devices = enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active);
            foreach (var d in devices)
            {
                list.Add(new OutputDeviceInfo { Id = d.ID, FriendlyName = d.FriendlyName });
                d.Dispose();
            }
        }
        catch { }
        return list;
    }

    public static string? GetPreferredOutputDeviceId()
    {
        try
        {
            using var enumerator = new MMDeviceEnumerator();
            using var def = enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            return def.ID;
        }
        catch
        {
            return null;
        }
    }

    public bool Start(string captureDeviceId, string? renderDeviceId, float volume)
    {
        lock (_sync)
        {
            StopInternal();
            _volume = Math.Clamp(volume, 0f, 1.5f);

            try
            {
                using var enumerator = new MMDeviceEnumerator();
                _captureDev = enumerator.GetDevice(captureDeviceId);
                _renderDev = !string.IsNullOrEmpty(renderDeviceId)
                    ? enumerator.GetDevice(renderDeviceId)
                    : enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);

                _capture = new WasapiCapture(_captureDev, true, 20);
                var capFmt = _capture.WaveFormat;

                _buffer = new BufferedWaveProvider(capFmt)
                {
                    DiscardOnBufferOverflow = true
                };
                int maxBufferBytes = Math.Max(4096, capFmt.AverageBytesPerSecond / 10);

                ISampleProvider sample = _buffer.ToSampleProvider();
                _output = new WasapiOut(_renderDev, AudioClientShareMode.Shared, true, 25);

                // Match sample rate and channels to render device mix format
                WaveFormat outFmt;
                using (var ac = _renderDev.CreateAudioClient())
                {
                    outFmt = ac.MixFormat;
                }

                if (sample.WaveFormat.SampleRate != outFmt.SampleRate)
                {
                    sample = new WdlResamplingSampleProvider(sample, outFmt.SampleRate);
                }

                if (sample.WaveFormat.Channels == 1 && outFmt.Channels == 2)
                {
                    sample = new MonoToStereoSampleProvider(sample);
                }
                else if (sample.WaveFormat.Channels == 2 && outFmt.Channels == 1)
                {
                    sample = new StereoToMonoSampleProvider(sample);
                }

                _eqProvider = new EqSampleProvider(sample, _eqBands) { Enabled = _eqEnabled };
                _volumeProvider = new VolumeSampleProvider(_eqProvider) { Volume = _volume };

                _capture.DataAvailable += (_, a) =>
                {
                    if (a.BytesRecorded > 0 && _buffer != null)
                    {
                        if (_buffer.BufferedBytes > maxBufferBytes)
                            _buffer.ClearBuffer();
                        _buffer.AddSamples(a.Buffer, 0, a.BytesRecorded);
                    }
                };
                _capture.RecordingStopped += (_, a) =>
                {
                    if (a.Exception != null)
                        _log($"[SIDETONE] Capture stopped with error: {a.Exception.Message}");
                };

                _output.Init(_volumeProvider);
                _capture.StartRecording();
                _output.Play();
                _running = true;

                _log($"[SIDETONE] Started: '{_captureDev.FriendlyName}' -> '{_renderDev.FriendlyName}' (vol={Math.Round(_volume * 100)}%, {capFmt.SampleRate}Hz->{outFmt.SampleRate}Hz)");
                return true;
            }
            catch (Exception ex)
            {
                _log($"[ERR] Sidetone start failed: {ex.Message}");
                StopInternal();
                return false;
            }
        }
    }

    public void SetVolume(float volume)
    {
        lock (_sync)
        {
            _volume = Math.Clamp(volume, 0f, 1.5f);
            if (_volumeProvider != null)
                _volumeProvider.Volume = _volume;
        }
    }

    public void UpdateEq(EqBandSetting[] bands, bool enabled)
    {
        lock (_sync)
        {
            _eqBands = bands;
            _eqEnabled = enabled;
            _eqProvider?.UpdateBands(bands, enabled);
        }
    }

    public void Stop()
    {
        lock (_sync)
        {
            if (_running)
                _log("[SIDETONE] Stopped.");
            StopInternal();
        }
    }

    private void StopInternal()
    {
        _running = false;
        try { _capture?.StopRecording(); } catch { }
        try { _output?.Stop(); } catch { }
        try { _capture?.Dispose(); } catch { }
        try { _output?.Dispose(); } catch { }
        try { _captureDev?.Dispose(); } catch { }
        try { _renderDev?.Dispose(); } catch { }
        _capture = null;
        _output = null;
        _buffer = null;
        _eqProvider = null;
        _volumeProvider = null;
        _captureDev = null;
        _renderDev = null;
    }

    public void Dispose()
    {
        Stop();
    }
}
