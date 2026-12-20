using System.Runtime.InteropServices;

namespace FifineAm8Control;

public sealed class HotkeyOption
{
    public string Label { get; init; } = "";
    public uint Modifiers { get; init; }
    public uint VirtualKey { get; init; }
    public bool Disabled => VirtualKey == 0;

    public override string ToString() => Label;
}

public static class HotkeyHelper
{
    public const int WM_HOTKEY = 0x0312;
    public const int MUTE_HOTKEY_ID = 0xAF08;

    public const uint MOD_ALT = 0x0001;
    public const uint MOD_CONTROL = 0x0002;
    public const uint MOD_SHIFT = 0x0004;
    public const uint MOD_NOREPEAT = 0x4000;

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    public static extern bool UnregisterHotKey(IntPtr hWnd, int id);

    public static List<HotkeyOption> GetPresets() =>
    [
        new HotkeyOption { Label = "Ctrl + Shift + M", Modifiers = MOD_CONTROL | MOD_SHIFT | MOD_NOREPEAT, VirtualKey = (uint)Keys.M },
        new HotkeyOption { Label = "Ctrl + Alt + M",   Modifiers = MOD_CONTROL | MOD_ALT | MOD_NOREPEAT,   VirtualKey = (uint)Keys.M },
        new HotkeyOption { Label = "F9",               Modifiers = MOD_NOREPEAT,                           VirtualKey = (uint)Keys.F9 },
        new HotkeyOption { Label = "F10",              Modifiers = MOD_NOREPEAT,                           VirtualKey = (uint)Keys.F10 },
        new HotkeyOption { Label = "Pause / Break",    Modifiers = MOD_NOREPEAT,                           VirtualKey = (uint)Keys.Pause },
        new HotkeyOption { Label = "Выключено",        Modifiers = 0,                                      VirtualKey = 0 }
    ];
}
