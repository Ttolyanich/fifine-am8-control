using Microsoft.Win32;

namespace FifineAm8Control;

public sealed class VoiceClarityStatus
{
    public bool Available { get; init; }
    public bool Enabled { get; init; }
    public string Label { get; init; } = "Не обнаружен";
}

/// <summary>
/// Read-only inspection of Windows 11 Voice Clarity (VocaEffectPack) status without admin privileges.
/// </summary>
public static class VoiceClarityHelper
{
    private const string CaptureRoot = @"SOFTWARE\Microsoft\Windows\CurrentVersion\MMDevices\Audio\Capture";
    private const string DisableSysFxValue = "{1da5d803-d492-4edd-8c23-e0c0ffee7f0e},5";

    public static VoiceClarityStatus Check(string? fullDeviceId)
    {
        if (string.IsNullOrWhiteSpace(fullDeviceId))
            return new VoiceClarityStatus { Available = false, Enabled = false, Label = "Устройство не выбрано" };

        // fullDeviceId looks like "{0.0.1.00000000}.{9938383f-1a5d-4ba8-a380-141db0187819}"
        int dot = fullDeviceId.LastIndexOf('.');
        string guidPart = dot >= 0 ? fullDeviceId[(dot + 1)..] : fullDeviceId;

        try
        {
            using var fxKey = Registry.LocalMachine.OpenSubKey($@"{CaptureRoot}\{guidPart}\FxProperties", false);
            if (fxKey == null)
                return new VoiceClarityStatus { Available = false, Enabled = false, Label = "Не поддерживается" };

            bool hasVoca = false;
            foreach (var name in fxKey.GetValueNames())
            {
                if (fxKey.GetValue(name) is string s && s.Contains("VocaEffectPack", StringComparison.OrdinalIgnoreCase))
                {
                    hasVoca = true;
                    break;
                }
            }

            bool sysFxDisabled = false;
            var disableVal = fxKey.GetValue(DisableSysFxValue);
            if (disableVal is int intVal && intVal != 0)
                sysFxDisabled = true;

            if (!hasVoca)
                return new VoiceClarityStatus { Available = false, Enabled = false, Label = "Не установлен" };

            if (sysFxDisabled)
                return new VoiceClarityStatus { Available = true, Enabled = false, Label = "Выкл (Улучшения отключены)" };

            return new VoiceClarityStatus { Available = true, Enabled = true, Label = "Вкл (Voice Clarity)" };
        }
        catch
        {
            return new VoiceClarityStatus { Available = false, Enabled = false, Label = "Нет доступа" };
        }
    }
}
