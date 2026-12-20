using Microsoft.Win32;

namespace FifineAm8Control;

public sealed class VoiceClarityStatus
{
    public bool Available { get; init; }
    public bool Enabled { get; init; }
    public string Label { get; init; } = "Не обнаружено";
}

/// <summary>
/// Universal read-only detector for Windows audio enhancements / noise suppression APOs
/// (Voice Clarity, AMD Noise Suppression, Realtek Audio Effects, etc.) without admin privileges.
/// </summary>
public static class VoiceClarityHelper
{
    private const string CaptureRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
    private const string DisableSysFxValue = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";
    private const string FxClsidPrefix = "{d04e05a6-594b-4fb6-a80d-01af5eed7d1d},";

    public static VoiceClarityStatus Check(string? fullDeviceId)
    {
        if (string.IsNullOrWhiteSpace(fullDeviceId))
            return new VoiceClarityStatus { Available = false, Enabled = false, Label = "Не выбрано" };

        int dot = fullDeviceId.LastIndexOf('.');
        string guidPart = dot >= 0 ? fullDeviceId[(dot + 1)..] : fullDeviceId;

        try
        {
            using var fxKey = Registry.LocalMachine.OpenSubKey($@"{CaptureRoot}\{guidPart}\FxProperties", false);
            if (fxKey == null)
                return new VoiceClarityStatus { Available = false, Enabled = false, Label = "Нет эффектов" };

            bool sysFxDisabled = fxKey.GetValue(DisableSysFxValue) is int intVal && intVal != 0;
            string? detectedName = DetectEnhancementName(fxKey);

            if (string.IsNullOrEmpty(detectedName))
            {
                return sysFxDisabled
                    ? new VoiceClarityStatus { Available = false, Enabled = false, Label = "Выкл" }
                    : new VoiceClarityStatus { Available = false, Enabled = false, Label = "Нет эффектов" };
            }

            if (sysFxDisabled)
                return new VoiceClarityStatus { Available = true, Enabled = false, Label = $"Выкл · {detectedName}" };

            return new VoiceClarityStatus { Available = true, Enabled = true, Label = $"Вкл · {detectedName}" };
        }
        catch
        {
            return new VoiceClarityStatus { Available = false, Enabled = false, Label = "Нет доступа" };
        }
    }

    private static string? DetectEnhancementName(RegistryKey fxKey)
    {
        string? fallbackClsidName = null;

        foreach (var valueName in fxKey.GetValueNames())
        {
            var raw = fxKey.GetValue(valueName);
            if (raw is not string s || string.IsNullOrWhiteSpace(s))
                continue;

            // 1. Modern Windows 11 APO SoftwareComponent reference (SWD\DRIVERENUM\...)
            if (s.StartsWith(@"SWD\DRIVERENUM\", StringComparison.OrdinalIgnoreCase))
            {
                if (s.Contains("VocaEffectPack", StringComparison.OrdinalIgnoreCase))
                    return "Voice Clarity";
                if (s.Contains("AMDFDANS", StringComparison.OrdinalIgnoreCase))
                    return "AMD Noise Suppression";

                var friendly = TryReadPnpFriendlyName(s);
                if (!string.IsNullOrWhiteSpace(friendly))
                    return CleanName(friendly);

                // Fallback: extract token after '#' or last '\'
                int hash = s.IndexOf('#');
                if (hash >= 0 && hash + 1 < s.Length)
                {
                    string token = s[(hash + 1)..].Split('&')[0];
                    if (!string.IsNullOrWhiteSpace(token)) return token;
                }
            }

            // 2. Classic APO CLSID entries ({d04e05a6-...})
            if (valueName.StartsWith(FxClsidPrefix, StringComparison.OrdinalIgnoreCase) &&
                s.StartsWith('{') && s.EndsWith('}') &&
                !s.Equals("{00000000-0000-0000-0000-000000000000}", StringComparison.OrdinalIgnoreCase))
            {
                var clsidName = TryReadClsidName(s);
                if (!string.IsNullOrWhiteSpace(clsidName))
                    fallbackClsidName ??= CleanName(clsidName);
            }
        }

        return fallbackClsidName;
    }

    private static string? TryReadPnpFriendlyName(string pnpInstanceId)
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey($@"SYSTEM\CurrentControlSet\Enum\{pnpInstanceId}", false);
            if (key == null) return null;

            if (key.GetValue("FriendlyName") is string fn && !string.IsNullOrWhiteSpace(fn))
                return fn;
            if (key.GetValue("DeviceDesc") is string dd && !string.IsNullOrWhiteSpace(dd))
            {
                int semi = dd.LastIndexOf(';');
                return semi >= 0 ? dd[(semi + 1)..] : dd;
            }
        }
        catch { }
        return null;
    }

    private static string? TryReadClsidName(string clsid)
    {
        try
        {
            using var key = Registry.ClassesRoot.OpenSubKey($@"CLSID\{clsid}", false);
            if (key?.GetValue(null) is string name && !string.IsNullOrWhiteSpace(name))
                return name;
        }
        catch { }
        return null;
    }

    private static string CleanName(string name)
    {
        name = name.Trim();
        if (name.Contains("AMDFDANS", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("AMD-Dynamic Audio Noise", StringComparison.OrdinalIgnoreCase))
            return "AMD Noise Suppression";
        if (name.Contains("Voice Clarity", StringComparison.OrdinalIgnoreCase) ||
            name.Contains("VocaEffect", StringComparison.OrdinalIgnoreCase))
            return "Voice Clarity";
        return name.Length > 28 ? name[..27] + "…" : name;
    }
}
