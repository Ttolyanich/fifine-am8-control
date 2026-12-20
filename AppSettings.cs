using System.Text.Json;

namespace FifineAm8Control;

public sealed class AppSettings
{
    public string? MicDeviceId { get; set; }
    public string? OutputDeviceId { get; set; }
    public bool VolumeLockEnabled { get; set; }
    public float LockedVolume { get; set; } = 0.80f;
    public bool AntiClipEnabled { get; set; }
    public int AntiClipThreshold { get; set; } = 92;

    public bool SidetoneEnabled { get; set; }
    public float SidetoneVolume { get; set; } = 0.65f;

    public uint HotkeyModifiers { get; set; } = HotkeyHelper.MOD_CONTROL | HotkeyHelper.MOD_SHIFT | HotkeyHelper.MOD_NOREPEAT;
    public uint HotkeyVirtualKey { get; set; } = (uint)Keys.M;
    public string HotkeyLabel { get; set; } = "Ctrl + Shift + M";

    public bool HudEnabled { get; set; } = true;
    public string HudPosition { get; set; } = "bottom-right";
    public bool SoundFeedbackEnabled { get; set; } = true;
    public bool MinimizeToTray { get; set; } = true;
    public bool StartMinimized { get; set; } = false;

    public bool EqEnabled { get; set; } = true;
    public string EqPreset { get; set; } = "Default";
    public EqBandSetting[] EqBands { get; set; } = CreateDefaultEqBands();

    public static EqBandSetting[] CreateDefaultEqBands() =>
    [
        new EqBandSetting { Frequency = 80f,   GainDb = 0f, Q = 1.0f },
        new EqBandSetting { Frequency = 250f,  GainDb = 0f, Q = 1.0f },
        new EqBandSetting { Frequency = 1000f, GainDb = 0f, Q = 1.0f },
        new EqBandSetting { Frequency = 4000f, GainDb = 0f, Q = 1.0f },
        new EqBandSetting { Frequency = 12000f,GainDb = 0f, Q = 1.0f }
    ];

    public static string AppDataDir
    {
        get
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "FifineAm8Control");
            Directory.CreateDirectory(dir);
            return dir;
        }
    }

    private static string FilePath => Path.Combine(AppDataDir, "settings.json");

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                var json = File.ReadAllText(FilePath);
                return JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            }
        }
        catch { }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }
        catch { }
    }
}
