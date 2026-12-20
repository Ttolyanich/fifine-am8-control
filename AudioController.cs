using NAudio.CoreAudioApi;

namespace FifineAm8Control;

public sealed class MicDeviceInfo
{
    public string Id { get; init; } = "";
    public string FriendlyName { get; init; } = "";
    public bool IsFifine => FriendlyName.Contains("fifine", StringComparison.OrdinalIgnoreCase);

    public override string ToString() => FriendlyName;
}

public sealed class MicStateChangedEventArgs : EventArgs
{
    public bool Muted { get; init; }
    public float Volume { get; init; }
    public Guid EventContext { get; init; }
    public bool IsExternal { get; init; }
}

public sealed class AudioController : IDisposable
{
    private readonly MMDeviceEnumerator _enumerator;
    private readonly Guid _ownContextGuid = Guid.NewGuid();
    private readonly Action<string> _log;

    private MMDevice? _device;
    private AudioEndpointVolume? _endpointVolume;
    private bool _disposed;

    public bool VolumeLockEnabled { get; set; }
    public float LockedVolume { get; set; } = 0.80f;

    public string? CurrentDeviceId => _device?.ID;
    public string? CurrentDeviceName => _device?.FriendlyName;
    public bool IsConnected => _device != null && _endpointVolume != null;

    public event EventHandler<MicStateChangedEventArgs>? StateChanged;

    public AudioController(Action<string> log)
    {
        _log = log;
        _enumerator = new MMDeviceEnumerator();
        _log($"CoreAudio initialized. Own EventContext={_ownContextGuid}");
    }

    public List<MicDeviceInfo> GetCaptureDevices()
    {
        var list = new List<MicDeviceInfo>();
        try
        {
            var devices = _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
            foreach (var d in devices)
            {
                list.Add(new MicDeviceInfo { Id = d.ID, FriendlyName = d.FriendlyName });
                d.Dispose();
            }
        }
        catch (Exception ex)
        {
            _log($"[ERR] EnumerateAudioEndPoints failed: {ex.Message}");
        }
        return list;
    }

    public bool SelectDevice(string? deviceId = null)
    {
        DetachCurrent();

        try
        {
            MMDevice? chosen = null;

            if (!string.IsNullOrEmpty(deviceId))
            {
                chosen = _enumerator.GetDevice(deviceId);
            }
            else
            {
                var all = _enumerator.EnumerateAudioEndPoints(DataFlow.Capture, DeviceState.Active);
                foreach (var d in all)
                {
                    if (d.FriendlyName.Contains("fifine", StringComparison.OrdinalIgnoreCase))
                    {
                        chosen = d;
                        break;
                    }
                    d.Dispose();
                }

                if (chosen == null)
                {
                    try
                    {
                        chosen = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                    }
                    catch
                    {
                        // no default capture device
                    }
                }
            }

            if (chosen == null)
            {
                _log("[WARN] No active capture device found.");
                return false;
            }

            _device = chosen;
            _endpointVolume = _device.AudioEndpointVolume;
            _endpointVolume.OnVolumeNotification += OnVolumeNotification;

            var muted = _endpointVolume.Mute;
            var vol = _endpointVolume.MasterVolumeLevelScalar;
            LockedVolume = vol;

            string fmtInfo = "unknown";
            try
            {
                using var ac = _device.CreateAudioClient();
                var wf = ac.MixFormat;
                fmtInfo = $"{wf.SampleRate}Hz / {wf.BitsPerSample}-bit / {wf.Channels}ch";
            }
            catch { }

            _log($"Attached: '{_device.FriendlyName}' | ID={_device.ID}");
            _log($"  Format={fmtInfo} | Volume={Math.Round(vol * 100)}% | Muted={muted} | Channels={_endpointVolume.Channels.Count}");
            return true;
        }
        catch (Exception ex)
        {
            _log($"[ERR] SelectDevice failed: {ex.Message}");
            DetachCurrent();
            return false;
        }
    }

    public bool GetMute()
    {
        if (_endpointVolume == null) return false;
        try { return _endpointVolume.Mute; }
        catch { return false; }
    }

    public float GetVolume()
    {
        if (_endpointVolume == null) return 0f;
        try { return _endpointVolume.MasterVolumeLevelScalar; }
        catch { return 0f; }
    }

    public float GetVolumeDb()
    {
        if (_endpointVolume == null) return 0f;
        try { return _endpointVolume.MasterVolumeLevel; }
        catch { return 0f; }
    }

    public float GetPeakLevel()
    {
        if (_device == null) return 0f;
        try { return _device.AudioMeterInformation.MasterPeakValue; }
        catch { return 0f; }
    }

    public void SetMute(bool mute, string reason = "UI")
    {
        if (_endpointVolume == null) return;
        try
        {
            _endpointVolume.NotificationGuid = _ownContextGuid;
            _endpointVolume.Mute = mute;
            _log($"SetMute({mute}) via {reason}");
        }
        catch (Exception ex)
        {
            _log($"[ERR] SetMute failed: {ex.Message}");
        }
    }

    public bool ToggleMute(string reason = "UI")
    {
        bool next = !GetMute();
        SetMute(next, reason);
        return next;
    }

    public void SetVolume(float scalar, string reason = "UI")
    {
        if (_endpointVolume == null) return;
        scalar = Math.Clamp(scalar, 0f, 1f);
        try
        {
            LockedVolume = scalar;
            _endpointVolume.NotificationGuid = _ownContextGuid;
            _endpointVolume.MasterVolumeLevelScalar = scalar;
            _log($"SetVolume({Math.Round(scalar * 100)}%) via {reason}");
        }
        catch (Exception ex)
        {
            _log($"[ERR] SetVolume failed: {ex.Message}");
        }
    }

    private void OnVolumeNotification(AudioVolumeNotificationData data)
    {
        bool isExternal = data.EventContext != _ownContextGuid;
        _log($"[EVENT] CoreAudio OnVolumeNotification: Muted={data.Muted}, Vol={Math.Round(data.MasterVolume * 100)}%, External={isExternal}, Ctx={data.EventContext}");

        if (isExternal && VolumeLockEnabled && Math.Abs(data.MasterVolume - LockedVolume) > 0.008f)
        {
            float restore = LockedVolume;
            _log($"[LOCK] External volume change detected ({Math.Round(data.MasterVolume * 100)}%). Restoring locked {Math.Round(restore * 100)}%...");
            Task.Run(() =>
            {
                try
                {
                    if (_endpointVolume != null)
                    {
                        _endpointVolume.NotificationGuid = _ownContextGuid;
                        _endpointVolume.MasterVolumeLevelScalar = restore;
                    }
                }
                catch (Exception ex)
                {
                    _log($"[ERR] VolumeLock restore failed: {ex.Message}");
                }
            });
        }

        StateChanged?.Invoke(this, new MicStateChangedEventArgs
        {
            Muted = data.Muted,
            Volume = data.MasterVolume,
            EventContext = data.EventContext,
            IsExternal = isExternal
        });
    }

    private void DetachCurrent()
    {
        if (_endpointVolume != null)
        {
            try { _endpointVolume.OnVolumeNotification -= OnVolumeNotification; } catch { }
            _endpointVolume = null;
        }
        if (_device != null)
        {
            try { _device.Dispose(); } catch { }
            _device = null;
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DetachCurrent();
        _enumerator.Dispose();
    }
}
