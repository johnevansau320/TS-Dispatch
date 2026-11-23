using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Dispatch.Input;

/// <summary>
/// The push-to-talk button: a keyboard (or mouse side) key, or any button number on a game controller seen through raw input.
/// Serialized as <c>key:&lt;vk&gt;</c> or <c>hid:&lt;button&gt;:&lt;VVVV&gt;:&lt;PPPP&gt;:&lt;name&gt;</c>.
/// For a key, <see cref="Button"/> is the virtual-key code and the device fields are empty.
/// </summary>
public sealed record PttBinding(string Kind /* "key" | "hid" */, int Button /* 1-based */, string DeviceId /* "VVVV:PPPP" */, string DeviceName)
{
    public const string KeyKind = "key";
    public const string HidKind = "hid";
    public const string GenericDeviceName = "Game controller";

    public static PttBinding Key(int vk) => new(KeyKind, vk, "", "");

    public static PttBinding? Parse(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return null;
        var p = s.Split(':', 5);
        if (p[0] == KeyKind)
        {
            if (p.Length != 2 || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int vk) || vk < 1 || vk > 255) return null;
            return Key(vk);
        }
        if (p[0] == HidKind)
        {
            if (p.Length != 5) return null;
            if (!int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out int btn) || btn < 1 || btn > 65535) return null;
            if (!IsHex4(p[2]) || !IsHex4(p[3])) return null;
            return new PttBinding(HidKind, btn, (p[2] + ":" + p[3]).ToUpperInvariant(), p[4].Trim());
        }
        return null;
    }

    static bool IsHex4(string s) => s.Length == 4 && s.All(Uri.IsHexDigit);

    public string Serialize() => Kind == KeyKind ? $"key:{Button}" : $"hid:{Button}:{DeviceId}:{DeviceName}";

    /// <summary>What the binding is called on screen: "MOZA R12 Base button 41", "F9".</summary>
    public string Describe() => Kind == KeyKind
        ? KeyNames.Name(Button)
        : $"{(string.IsNullOrWhiteSpace(DeviceName) ? GenericDeviceName : DeviceName)} button {Button}";
}

/// <summary>Key names as the keyboard layout calls them (copied from the GPS app's PushToTalk).</summary>
public static class KeyNames
{
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetKeyNameText(int lParam, StringBuilder s, int size);
    [DllImport("user32.dll")] static extern uint MapVirtualKey(uint code, uint mapType);

    public static string Name(int vk)
    {
        switch (vk)
        {
            case 0x04: return "Middle mouse button";
            case 0x05: return "Mouse button 4";
            case 0x06: return "Mouse button 5";
            case >= 0x7C and <= 0x87: return "F" + (vk - 0x6F);   // F13 - F24 (macro keys) have no name in Windows
        }
        uint sc = MapVirtualKey((uint)vk, 0);
        bool ext = vk is (>= 0x21 and <= 0x2E) or 0x6F or 0x90 or 0xA3 or 0xA5 or 0x5B or 0x5C;   // Page Up..Delete, arrows, keypad /, Num Lock, right Ctrl / Alt, Windows keys
        var s = new StringBuilder(64);
        if (sc != 0 && GetKeyNameText((int)(sc << 16) | (ext ? 1 << 24 : 0), s, s.Capacity) > 0) return s.ToString();
        return "Key " + vk;
    }
}
