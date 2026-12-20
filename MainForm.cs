using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace FifineAm8Control;

public sealed class MainForm : Form
{
    private const int DWMWA_WINDOW_CORNER_PREFERENCE = 33;
    private const int DWMWCP_ROUND = 2;
    private const int WM_NCLBUTTONDOWN = 0xA1;
    private const int HTCAPTION = 0x2;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int attrValue, int attrSize);

    [DllImport("user32.dll")]
    private static extern bool ReleaseCapture();

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, int lParam);

    private readonly bool _launchMinimized;
    private readonly AppSettings _settings;
    private readonly AudioController _audio;
    private readonly SidetoneEngine _sidetone;
    private readonly WebView2 _webView;
    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _trayMuteItem;
    private readonly ToolStripMenuItem _traySidetoneItem;
    private readonly System.Windows.Forms.Timer _vuTimer;
    private readonly System.Windows.Forms.Timer _notifyDebounceTimer;
    private readonly System.Windows.Forms.Timer _vcPollTimer;
    private string _pendingNotifySource = "";
    private string _lastVcLabel = "";
    private bool _lastVcEnabled;

    private readonly string _logFilePath;
    private readonly object _logLock = new();
    private readonly List<string> _logBuffer = new();

    private bool _webReady;
    private bool _hotkeyRegistered;
    private string _hotkeyStatus = "";
    private bool _hotkeyOk = true;
    private bool _exiting;
    private bool? _lastKnownMuted;
    private DateTime _lastClipDipUtc = DateTime.MinValue;
    private Icon? _currentTrayIcon;

    public MainForm(bool launchMinimized = false)
    {
        _launchMinimized = launchMinimized;

        Text = "Fifine AM8 Control";
        FormBorderStyle = FormBorderStyle.None;
        Size = new Size(850, 585);
        MinimumSize = new Size(760, 520);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(12, 13, 28);

        _logFilePath = Path.Combine(AppSettings.AppDataDir, "debug.log");
        _settings = AppSettings.Load();

        _audio = new AudioController(Log);
        _audio.VolumeLockEnabled = _settings.VolumeLockEnabled;
        _audio.LockedVolume = _settings.LockedVolume;
        _audio.StateChanged += Audio_StateChanged;

        _sidetone = new SidetoneEngine(Log);

        // Styled dark tray menu matching FIFINE Genie palette
        var trayMenu = new ContextMenuStrip
        {
            Renderer = new DarkTrayMenuRenderer(),
            ShowImageMargin = false,
            ShowCheckMargin = false,
            Padding = new Padding(0, 6, 0, 6),
            Font = SystemFonts.MenuFont ?? new Font("Segoe UI", 9f)
        };
        DarkTrayMenuRenderer.ApplyRoundedCorners(trayMenu);

        _trayMuteItem = new ToolStripMenuItem("Выключить микрофон (Mute)", null, (_, _) => ToggleMuteWithFeedback("Трей")) { AutoSize = false, Size = new Size(230, 30) };
        _traySidetoneItem = new ToolStripMenuItem("Мониторинг (Sidetone): Выкл", null, (_, _) => ToggleSidetone(!_settings.SidetoneEnabled)) { AutoSize = false, Size = new Size(230, 30) };
        var trayShowItem = new ToolStripMenuItem("Открыть пульт", null, (_, _) => RestoreFromTray()) { AutoSize = false, Size = new Size(230, 30) };
        var trayExitItem = new ToolStripMenuItem("Выход", null, (_, _) => { _exiting = true; Close(); }) { AutoSize = false, Size = new Size(230, 30) };
        trayMenu.Items.AddRange([_trayMuteItem, _traySidetoneItem, new ToolStripSeparator(), trayShowItem, trayExitItem]);

        _trayIcon = new NotifyIcon
        {
            Text = "Fifine AM8 Control",
            ContextMenuStrip = trayMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => RestoreFromTray();
        _trayIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Middle)
                ToggleMuteWithFeedback("Средняя кнопка (трей)");
        };

        // WebView2 host
        _webView = new WebView2
        {
            Dock = DockStyle.Fill,
            DefaultBackgroundColor = Color.FromArgb(12, 13, 28)
        };
        Controls.Add(_webView);

        // VU + Anti-Clip timer (~30 FPS)
        _vuTimer = new System.Windows.Forms.Timer { Interval = 33 };
        _vuTimer.Tick += VuTimer_Tick;
        _vuTimer.Start();

        // Debounce native Windows notifications so rapid mute clicks show only the final status
        _notifyDebounceTimer = new System.Windows.Forms.Timer { Interval = 260 };
        _notifyDebounceTimer.Tick += (_, _) =>
        {
            _notifyDebounceTimer.Stop();
            if (!_audio.IsConnected) return;
            bool finalMuted = _audio.GetMute();
            int vol = (int)Math.Round(_audio.GetVolume() * 100);
            string title = finalMuted ? "🔴 Микрофон выключен" : "🟢 Микрофон включён";
            string body = $"Fifine AM8 · {_pendingNotifySource} · Gain {vol}%";
            _trayIcon.ShowBalloonTip(1500, title, body, ToolTipIcon.None);
        };

        // Live poll for Windows Voice Clarity changes (no restart needed)
        _vcPollTimer = new System.Windows.Forms.Timer { Interval = 1500 };
        _vcPollTimer.Tick += (_, _) => CheckVoiceClarityChanged();
        _vcPollTimer.Start();

        Activated += (_, _) => CheckVoiceClarityChanged();

        Load += async (_, _) => await InitializeAsync();
        Shown += (_, _) =>
        {
            if (_launchMinimized || (_settings.StartMinimized && StartupHelper.IsEnabled() && _launchMinimized))
                Hide();
        };
    }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int cornerPref = DWMWCP_ROUND;
        try { DwmSetWindowAttribute(Handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref cornerPref, sizeof(int)); } catch { }
    }

    private async Task InitializeAsync()
    {
        Log("=== Fifine AM8 Control (Genie UI) started ===");
        Log($"Settings: {Path.Combine(AppSettings.AppDataDir, "settings.json")}");

        SelectInitialDevices();
        RegisterCurrentHotkey();
        UpdateTrayAndIcon();
        _sidetone.UpdateEq(_settings.EqBands, _settings.EqEnabled);

        if (_settings.SidetoneEnabled && _audio.IsConnected && !string.IsNullOrEmpty(_audio.CurrentDeviceId))
        {
            if (!_sidetone.Start(_audio.CurrentDeviceId, _settings.OutputDeviceId, _settings.SidetoneVolume))
                _settings.SidetoneEnabled = false;
        }

        try
        {
            var userDataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FifineAm8Control", "WebView2");
            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await _webView.EnsureCoreWebView2Async(env);

            _webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
#if DEBUG
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = true;
#else
            _webView.CoreWebView2.Settings.AreDevToolsEnabled = false;
#endif
            _webView.CoreWebView2.WebMessageReceived += WebView_MessageReceived;

            string uiPath = Path.Combine(AppContext.BaseDirectory, "ui", "index.html");
            _webView.CoreWebView2.Navigate(new Uri(uiPath).AbsoluteUri);
        }
        catch (Exception ex)
        {
            Log($"[FATAL] WebView2 init failed: {ex.Message}");
            MessageBox.Show($"Не удалось запустить WebView2: {ex.Message}", "Fifine AM8 Control", MessageBoxButtons.OK, MessageBoxIcon.Error);
        }
    }

    private void SelectInitialDevices()
    {
        var mics = _audio.GetCaptureDevices();
        var chosenMic = mics.FirstOrDefault(m => m.Id == _settings.MicDeviceId)
                        ?? mics.FirstOrDefault(m => m.IsFifine)
                        ?? mics.FirstOrDefault();

        _audio.SelectDevice(chosenMic?.Id);
        if (_audio.IsConnected)
        {
            _lastKnownMuted = _audio.GetMute();
            if (_settings.VolumeLockEnabled)
                _audio.LockedVolume = _settings.LockedVolume;
            else
                _settings.LockedVolume = _audio.GetVolume();
        }

        var outs = SidetoneEngine.GetOutputDevices();
        if (string.IsNullOrEmpty(_settings.OutputDeviceId) || outs.All(o => o.Id != _settings.OutputDeviceId))
        {
            _settings.OutputDeviceId = SidetoneEngine.GetPreferredOutputDeviceId() ?? outs.FirstOrDefault()?.Id;
        }
    }

    private void WebView_MessageReceived(object? sender, CoreWebView2WebMessageReceivedEventArgs e)
    {
        try
        {
            using var doc = JsonDocument.Parse(e.TryGetWebMessageAsString());
            var root = doc.RootElement;
            string type = root.GetProperty("type").GetString() ?? "";

            switch (type)
            {
                case "ready":
                    _webReady = true;
                    PushDevicesToUi();
                    PushStateToUi();
                    FlushLogBufferToUi();
                    break;

                case "dragWindow":
                    ReleaseCapture();
                    SendMessage(Handle, WM_NCLBUTTONDOWN, HTCAPTION, 0);
                    break;

                case "minimizeWindow":
                    WindowState = FormWindowState.Minimized;
                    break;

                case "closeWindow":
                    Close();
                    break;

                case "requestState":
                    PushStateToUi();
                    break;

                case "refreshDevices":
                    SelectInitialDevices();
                    PushDevicesToUi();
                    PushStateToUi();
                    UpdateTrayAndIcon();
                    break;

                case "selectMic":
                {
                    string id = root.GetProperty("id").GetString() ?? "";
                    _settings.MicDeviceId = id;
                    _settings.Save();
                    _audio.SelectDevice(id);
                    _lastKnownMuted = _audio.IsConnected ? _audio.GetMute() : null;
                    if (_settings.SidetoneEnabled && _audio.IsConnected && !string.IsNullOrEmpty(_audio.CurrentDeviceId))
                        _sidetone.Start(_audio.CurrentDeviceId, _settings.OutputDeviceId, _settings.SidetoneVolume);
                    PushStateToUi();
                    UpdateTrayAndIcon();
                    break;
                }

                case "selectOutput":
                {
                    string id = root.GetProperty("id").GetString() ?? "";
                    _settings.OutputDeviceId = id;
                    _settings.Save();
                    if (_settings.SidetoneEnabled && _audio.IsConnected && !string.IsNullOrEmpty(_audio.CurrentDeviceId))
                        _sidetone.Start(_audio.CurrentDeviceId, _settings.OutputDeviceId, _settings.SidetoneVolume);
                    PushStateToUi();
                    break;
                }

                case "toggleMute":
                    ToggleMuteWithFeedback("Пульт");
                    break;

                case "setVolume":
                {
                    int v = root.GetProperty("value").GetInt32();
                    float scalar = Math.Clamp(v / 100f, 0f, 1f);
                    _settings.LockedVolume = scalar;
                    _settings.Save();
                    _audio.SetVolume(scalar, "UI");
                    PushStateToUi();
                    UpdateTrayAndIcon();
                    break;
                }

                case "setVolumeLock":
                {
                    bool en = root.GetProperty("enabled").GetBoolean();
                    _settings.VolumeLockEnabled = en;
                    _settings.LockedVolume = _audio.GetVolume();
                    _audio.VolumeLockEnabled = en;
                    _audio.LockedVolume = _settings.LockedVolume;
                    _settings.Save();
                    Log($"VolumeLock={en} (target={Math.Round(_settings.LockedVolume * 100)}%)");
                    PushStateToUi();
                    break;
                }

                case "setAntiClip":
                {
                    _settings.AntiClipEnabled = root.GetProperty("enabled").GetBoolean();
                    _settings.AntiClipThreshold = Math.Clamp(root.GetProperty("threshold").GetInt32(), 75, 98);
                    _settings.Save();
                    Log($"AntiClip={_settings.AntiClipEnabled} (threshold={_settings.AntiClipThreshold}%)");
                    PushStateToUi();
                    break;
                }

                case "setSidetone":
                    ToggleSidetone(root.GetProperty("enabled").GetBoolean());
                    break;

                case "setSidetoneVolume":
                {
                    int v = root.GetProperty("value").GetInt32();
                    _settings.SidetoneVolume = Math.Clamp(v / 100f, 0f, 1.5f);
                    _sidetone.SetVolume(_settings.SidetoneVolume);
                    _settings.Save();
                    break;
                }

                case "setHotkey":
                {
                    _settings.HotkeyModifiers = root.GetProperty("modifiers").GetUInt32();
                    _settings.HotkeyVirtualKey = root.GetProperty("vk").GetUInt32();
                    _settings.HotkeyLabel = root.GetProperty("label").GetString() ?? "Не назначен";
                    _settings.Save();
                    RegisterCurrentHotkey();
                    PushStateToUi();
                    break;
                }

                case "setHud":
                {
                    _settings.HudEnabled = root.GetProperty("enabled").GetBoolean();
                    _settings.Save();
                    PushStateToUi();
                    break;
                }

                case "testHud":
                    ShowNativeNotification(_audio.GetMute(), "Тестовое уведомление");
                    break;

                case "setSoundFeedback":
                {
                    _settings.SoundFeedbackEnabled = root.GetProperty("enabled").GetBoolean();
                    _settings.Save();
                    Log($"SoundFeedback={_settings.SoundFeedbackEnabled}");
                    PushStateToUi();
                    break;
                }

                case "testSound":
                    SoundFeedback.PlayMuteChime(_audio.GetMute(), _settings.OutputDeviceId);
                    break;

                case "setAutoStart":
                {
                    bool en = root.GetProperty("enabled").GetBoolean();
                    bool startMin = root.GetProperty("startMinimized").GetBoolean();
                    _settings.StartMinimized = startMin;
                    _settings.Save();
                    StartupHelper.SetEnabled(en, startMin);
                    Log($"AutoStart={StartupHelper.IsEnabled()}, StartMinimized={startMin}");
                    PushStateToUi();
                    break;
                }

                case "setMinimizeToTray":
                    _settings.MinimizeToTray = root.GetProperty("enabled").GetBoolean();
                    _settings.Save();
                    PushStateToUi();
                    break;

                case "openWindowsSound":
                    try
                    {
                        Process.Start(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });
                        Log("Opened Windows Sound settings (Voice Clarity).");
                    }
                    catch (Exception ex)
                    {
                        Log($"[ERR] Cannot open Windows Sound settings: {ex.Message}");
                    }
                    break;

                case "setEq":
                {
                    _settings.EqEnabled = root.GetProperty("enabled").GetBoolean();
                    _settings.EqPreset = root.GetProperty("preset").GetString() ?? "Custom";
                    var bandsEl = root.GetProperty("bands");
                    var list = new List<EqBandSetting>();
                    foreach (var b in bandsEl.EnumerateArray())
                    {
                        list.Add(new EqBandSetting
                        {
                            Frequency = b.GetProperty("frequency").GetSingle(),
                            GainDb = b.GetProperty("gainDb").GetSingle(),
                            Q = b.TryGetProperty("q", out var qProp) ? qProp.GetSingle() : 1.0f
                        });
                    }
                    if (list.Count > 0)
                        _settings.EqBands = [.. list];
                    _settings.Save();
                    _sidetone.UpdateEq(_settings.EqBands, _settings.EqEnabled);
                    break;
                }

                case "exportEq":
                    ExportEqPreset();
                    break;

                case "importEq":
                    ImportEqPreset();
                    break;

                case "blinkTest":
                    _ = RunLedBlinkTestAsync();
                    break;

                case "openLogFile":
                    if (File.Exists(_logFilePath))
                        Process.Start(new ProcessStartInfo(_logFilePath) { UseShellExecute = true });
                    break;
            }
        }
        catch (Exception ex)
        {
            Log($"[ERR] WebMessage error: {ex.Message}");
        }
    }

    private void ToggleSidetone(bool enable)
    {
        _settings.SidetoneEnabled = enable;
        if (enable)
        {
            if (!_audio.IsConnected || string.IsNullOrEmpty(_audio.CurrentDeviceId))
            {
                _settings.SidetoneEnabled = false;
                Log("[WARN] Cannot start Sidetone: no microphone connected.");
            }
            else if (!_sidetone.Start(_audio.CurrentDeviceId, _settings.OutputDeviceId, _settings.SidetoneVolume))
            {
                _settings.SidetoneEnabled = false;
            }
        }
        else
        {
            _sidetone.Stop();
        }

        _settings.Save();
        _traySidetoneItem.Checked = _settings.SidetoneEnabled;
        PushStateToUi();
    }

    private void ToggleMuteWithFeedback(string source)
    {
        if (!_audio.IsConnected) return;
        bool nowMuted = _audio.ToggleMute(source);
        _lastKnownMuted = nowMuted;
        UpdateTrayAndIcon();
        PushStateToUi();
        if (_settings.HudEnabled)
            ShowNativeNotification(nowMuted, source);
        if (_settings.SoundFeedbackEnabled)
            SoundFeedback.PlayMuteChime(nowMuted, _settings.OutputDeviceId);
    }

    private void Audio_StateChanged(object? sender, MicStateChangedEventArgs e)
    {
        if (IsDisposed) return;
        BeginInvoke(() =>
        {
            bool muteChanged = _lastKnownMuted.HasValue && _lastKnownMuted.Value != e.Muted;
            _lastKnownMuted = e.Muted;

            UpdateTrayAndIcon();
            PushStateToUi();

            if (e.IsExternal && muteChanged)
            {
                if (_settings.HudEnabled)
                    ShowNativeNotification(e.Muted, "Внешняя кнопка / система");
                if (_settings.SoundFeedbackEnabled)
                    SoundFeedback.PlayMuteChime(e.Muted, _settings.OutputDeviceId);
            }
        });
    }

    private void VuTimer_Tick(object? sender, EventArgs e)
    {
        if (!_audio.IsConnected)
        {
            if (_webReady) PostJson(new { type = "vu", peak = 0f, muted = true });
            return;
        }

        bool muted = _audio.GetMute();
        float peak = muted ? 0f : _audio.GetPeakLevel();

        if (_settings.AntiClipEnabled && !muted && peak * 100f >= _settings.AntiClipThreshold)
        {
            if ((DateTime.UtcNow - _lastClipDipUtc).TotalMilliseconds > 450)
            {
                _lastClipDipUtc = DateTime.UtcNow;
                float curVol = _audio.GetVolume();
                if (curVol > 0.15f)
                {
                    float nextVol = Math.Max(0.10f, curVol - 0.04f);
                    _settings.LockedVolume = nextVol;
                    _audio.SetVolume(nextVol, "Anti-Clip");
                    Log($"[ANTI-CLIP] Peak={Math.Round(peak * 100)}% >= {_settings.AntiClipThreshold}%, reduced gain {Math.Round(curVol * 100)}% -> {Math.Round(nextVol * 100)}%");
                    PushStateToUi();
                }
            }
        }

        if (_webReady)
            PostJson(new { type = "vu", peak, muted });
    }

    private void ShowNativeNotification(bool muted, string source)
    {
        _pendingNotifySource = source;
        _notifyDebounceTimer.Stop();
        _notifyDebounceTimer.Start();
    }

    private void RegisterCurrentHotkey()
    {
        if (!IsHandleCreated) return;
        if (_hotkeyRegistered)
        {
            HotkeyHelper.UnregisterHotKey(Handle, HotkeyHelper.MUTE_HOTKEY_ID);
            _hotkeyRegistered = false;
        }

        if (_settings.HotkeyVirtualKey == 0)
        {
            _hotkeyStatus = "Отключён";
            _hotkeyOk = true;
            Log("Global hotkey disabled.");
            return;
        }

        bool ok = HotkeyHelper.RegisterHotKey(Handle, HotkeyHelper.MUTE_HOTKEY_ID, _settings.HotkeyModifiers, _settings.HotkeyVirtualKey);
        _hotkeyRegistered = ok;
        _hotkeyOk = ok;
        if (ok)
        {
            _hotkeyStatus = $"Активен ({_settings.HotkeyLabel})";
            Log($"Global hotkey registered: {_settings.HotkeyLabel}");
        }
        else
        {
            int err = Marshal.GetLastWin32Error();
            _hotkeyStatus = $"Занят другой программой (err={err}) — выберите другую клавишу";
            Log($"[WARN] Hotkey '{_settings.HotkeyLabel}' failed (err={err})");
        }
    }

    private void UpdateTrayAndIcon()
    {
        bool? muted = _audio.IsConnected ? _audio.GetMute() : null;
        int vol = _audio.IsConnected ? (int)Math.Round(_audio.GetVolume() * 100) : 0;

        var newIcon = MicIconRenderer.CreateTrayIcon(muted, 32);
        _trayIcon.Icon = newIcon;
        Icon = newIcon;
        _currentTrayIcon?.Dispose();
        _currentTrayIcon = newIcon;

        _trayMuteItem.Enabled = _audio.IsConnected;
        _trayMuteItem.Text = muted == true ? "Включить микрофон (Unmute)" : "Выключить микрофон (Mute)";
        _traySidetoneItem.Text = _settings.SidetoneEnabled ? "Мониторинг (Sidetone): Вкл" : "Мониторинг (Sidetone): Выкл";

        _trayIcon.Text = muted switch
        {
            true => $"Fifine AM8: MUTED ({vol}%)",
            false => $"Fifine AM8: LIVE ({vol}%)",
            null => "Fifine AM8: Не подключён"
        };
    }

    private void PushDevicesToUi()
    {
        if (!_webReady) return;
        var mics = _audio.GetCaptureDevices().Select(d => new { id = d.Id, name = d.FriendlyName }).ToList();
        var outs = SidetoneEngine.GetOutputDevices().Select(d => new { id = d.Id, name = d.FriendlyName }).ToList();
        PostJson(new
        {
            type = "devices",
            mics,
            selectedMicId = _audio.CurrentDeviceId ?? "",
            outputs = outs,
            selectedOutputId = _settings.OutputDeviceId ?? ""
        });
    }

    private void CheckVoiceClarityChanged()
    {
        if (!_webReady || !Visible) return;
        var vc = VoiceClarityHelper.Check(_audio.CurrentDeviceId);
        if (vc.Label != _lastVcLabel || vc.Enabled != _lastVcEnabled)
        {
            _lastVcLabel = vc.Label;
            _lastVcEnabled = vc.Enabled;
            PushStateToUi();
        }
    }

    private void PushStateToUi()
    {
        if (!_webReady) return;
        var vc = VoiceClarityHelper.Check(_audio.CurrentDeviceId);
        _lastVcLabel = vc.Label;
        _lastVcEnabled = vc.Enabled;
        PostJson(new
        {
            type = "state",
            connected = _audio.IsConnected,
            deviceName = _audio.CurrentDeviceName ?? "Нет устройства",
            muted = _audio.IsConnected && _audio.GetMute(),
            volume = _audio.IsConnected ? (int)Math.Round(_audio.GetVolume() * 100) : 0,
            volumeDb = _audio.IsConnected ? _audio.GetVolumeDb() : 0f,
            volumeLock = _settings.VolumeLockEnabled,
            antiClip = _settings.AntiClipEnabled,
            antiClipThreshold = _settings.AntiClipThreshold,
            sidetone = _settings.SidetoneEnabled && _sidetone.IsRunning,
            sidetoneVolume = (int)Math.Round(_settings.SidetoneVolume * 100),
            hotkeyLabel = _settings.HotkeyLabel,
            hotkeyStatus = _hotkeyStatus,
            hotkeyOk = _hotkeyOk,
            hudEnabled = _settings.HudEnabled,
            hudPosition = _settings.HudPosition,
            soundFeedback = _settings.SoundFeedbackEnabled,
            autoStart = StartupHelper.IsEnabled(),
            startMinimized = _settings.StartMinimized,
            minimizeToTray = _settings.MinimizeToTray,
            voiceClarityEnabled = vc.Enabled,
            voiceClarityLabel = vc.Label,
            eqEnabled = _settings.EqEnabled,
            eqPreset = _settings.EqPreset,
            eqBands = _settings.EqBands.Select(b => new { frequency = b.Frequency, gainDb = b.GainDb, q = b.Q }).ToArray()
        });
    }

    private void ExportEqPreset()
    {
        using var dlg = new SaveFileDialog
        {
            Title = "Экспорт пресета EQ",
            Filter = "JSON Preset (*.json)|*.json|Equalizer APO (*.txt)|*.txt",
            FileName = $"fifine_am8_{_settings.EqPreset.ToLowerInvariant()}"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            if (dlg.FileName.EndsWith(".txt", StringComparison.OrdinalIgnoreCase))
            {
                var lines = new List<string> { "# Fifine AM8 Control - Equalizer APO Preset" };
                for (int i = 0; i < _settings.EqBands.Length; i++)
                {
                    var b = _settings.EqBands[i];
                    lines.Add(string.Format(System.Globalization.CultureInfo.InvariantCulture,
                        "Filter {0}: ON PK Fc {1:0.#} Hz Gain {2:0.#} dB Q {3:0.##}", i + 1, b.Frequency, b.GainDb, b.Q));
                }
                File.WriteAllLines(dlg.FileName, lines);
            }
            else
            {
                var json = JsonSerializer.Serialize(_settings.EqBands, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(dlg.FileName, json);
            }
            Log($"[EQ] Exported preset to {dlg.FileName}");
        }
        catch (Exception ex)
        {
            Log($"[ERR] EQ export failed: {ex.Message}");
        }
    }

    private void ImportEqPreset()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "Импорт пресета EQ",
            Filter = "JSON Preset (*.json)|*.json"
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var json = File.ReadAllText(dlg.FileName);
            var bands = JsonSerializer.Deserialize<EqBandSetting[]>(json);
            if (bands != null && bands.Length > 0)
            {
                _settings.EqBands = bands;
                _settings.EqPreset = "Custom";
                _settings.Save();
                _sidetone.UpdateEq(_settings.EqBands, _settings.EqEnabled);
                PushStateToUi();
                Log($"[EQ] Imported {bands.Length} bands from {dlg.FileName}");
            }
        }
        catch (Exception ex)
        {
            Log($"[ERR] EQ import failed: {ex.Message}");
        }
    }

    private void PostJson(object payload)
    {
        if (!_webReady || _webView.CoreWebView2 == null) return;
        try
        {
            _webView.CoreWebView2.PostWebMessageAsJson(JsonSerializer.Serialize(payload));
        }
        catch { }
    }

    private async Task RunLedBlinkTestAsync()
    {
        if (!_audio.IsConnected) return;
        bool initial = _audio.GetMute();
        Log($"[TEST] LED sync blink test (initial muted={initial})...");
        for (int i = 0; i < 4; i++)
        {
            _audio.ToggleMute($"BlinkTest#{i + 1}");
            await Task.Delay(320);
        }
        if (_audio.GetMute() != initial)
            _audio.SetMute(initial, "BlinkTestRestore");
        _lastKnownMuted = initial;
        UpdateTrayAndIcon();
        PushStateToUi();
        Log("[TEST] LED blink test finished.");
    }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == (int)Program.WM_SHOW_FIFINE_AM8)
        {
            RestoreFromTray();
            return;
        }
        if (m.Msg == HotkeyHelper.WM_HOTKEY && m.WParam.ToInt32() == HotkeyHelper.MUTE_HOTKEY_ID)
        {
            Log($"[HOTKEY] {_settings.HotkeyLabel} pressed");
            ToggleMuteWithFeedback($"Хоткей ({_settings.HotkeyLabel})");
            return;
        }
        base.WndProc(ref m);
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!_exiting && e.CloseReason == CloseReason.UserClosing && _settings.MinimizeToTray)
        {
            e.Cancel = true;
            Hide();
            Log("Minimized to tray.");
            return;
        }
        base.OnFormClosing(e);
    }

    private void RestoreFromTray()
    {
        Show();
        WindowState = FormWindowState.Normal;
        Activate();
    }

    private void Log(string message)
    {
#if DEBUG
        string line = $"[{DateTime.Now:HH:mm:ss.fff}] {message}";
        lock (_logLock)
        {
            try { File.AppendAllText(_logFilePath, line + Environment.NewLine); } catch { }
            _logBuffer.Add(line);
            if (_logBuffer.Count > 300) _logBuffer.RemoveAt(0);
        }

        if (_webReady && !IsDisposed)
        {
            void Push() => PostJson(new { type = "log", line });
            if (InvokeRequired) BeginInvoke(Push);
            else Push();
        }
#endif
    }

    private void FlushLogBufferToUi()
    {
        List<string> snapshot;
        lock (_logLock) { snapshot = [.. _logBuffer]; }
        foreach (var line in snapshot)
            PostJson(new { type = "log", line });
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _vuTimer.Stop();
            _vuTimer.Dispose();
            _notifyDebounceTimer.Stop();
            _notifyDebounceTimer.Dispose();
            _vcPollTimer.Stop();
            _vcPollTimer.Dispose();
            if (_hotkeyRegistered && IsHandleCreated)
                HotkeyHelper.UnregisterHotKey(Handle, HotkeyHelper.MUTE_HOTKEY_ID);
            _sidetone.Dispose();
            _audio.Dispose();
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _currentTrayIcon?.Dispose();
        }
        base.Dispose(disposing);
    }
}
