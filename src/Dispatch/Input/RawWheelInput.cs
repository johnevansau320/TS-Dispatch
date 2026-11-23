using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Interop;
using System.Windows.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace Dispatch.Input;

/// <summary>
/// Push to talk from any game-controller button (raw input, so buttons above 32 on a MOZA base are seen) or a keyboard key.
/// Buttons are only watched, never blocked: the game still sees them, so pick one the game does not use.
/// Create, use and dispose on the thread that owns <c>hwnd</c> (the WPF UI thread); <see cref="PttChanged"/> is raised on that thread.
/// </summary>
public sealed class RawWheelInput : IDisposable
{
    readonly IntPtr _hwnd;
    readonly HwndSource _source;
    readonly Dispatcher _dispatcher;
    readonly DispatcherTimer _keyTimer;
    readonly Dictionary<IntPtr, Device> _devices = new();
    IntPtr _buffer;
    int _bufferSize;
    PttBinding? _binding;
    bool _down;
    bool _disposed;

    // capture in progress
    TaskCompletionSource<PttBinding?>? _capture;
    DispatcherTimer? _captureTimeout;
    readonly bool[] _heldKeys = new bool[256];

    /// <summary>Raised when the bound button goes down (true) or up (false).</summary>
    public event Action<bool>? PttChanged;

    /// <summary>Set when raw input could not be registered (keys still work).</summary>
    public string? Problem { get; private set; }

    public RawWheelInput(IntPtr hwnd)
    {
        _hwnd = hwnd;
        _source = HwndSource.FromHwnd(hwnd) ?? throw new ArgumentException("Not a WPF window handle", nameof(hwnd));
        _dispatcher = _source.Dispatcher;
        _source.AddHook(Hook);
        _keyTimer = new DispatcherTimer(DispatcherPriority.Input, _dispatcher) { Interval = TimeSpan.FromMilliseconds(25) };
        _keyTimer.Tick += (_, _) => PollKeys();

        var rid = new RAWINPUTDEVICE[]
        {
            new() { usUsagePage = 0x01, usUsage = 0x04, dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, hwndTarget = hwnd },
            new() { usUsagePage = 0x01, usUsage = 0x05, dwFlags = RIDEV_INPUTSINK | RIDEV_DEVNOTIFY, hwndTarget = hwnd },
        };
        if (!RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>()))
            Problem = "Game controllers could not be watched (error " + Marshal.GetLastWin32Error() + ")";
    }

    public PttBinding? Binding
    {
        get => _binding;
        set
        {
            _binding = value;
            UpdateKeyTimer();
            if (_binding?.Kind == PttBinding.HidKind) UpdateHidDown();
            else if (_down) SetDown(false);
        }
    }

    /// <summary>
    /// Waits for the next controller button or key to be pressed and returns it as a binding, or null on Esc or timeout.
    /// Buttons and keys already held when the capture starts must be let go first. The left and right mouse buttons and
    /// plain Shift / Ctrl / Alt / Windows are not offered.
    /// </summary>
    public Task<PttBinding?> CaptureAsync(TimeSpan timeout)
    {
        _dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        EndCapture(null);
        var tcs = new TaskCompletionSource<PttBinding?>(TaskCreationOptions.RunContinuationsAsynchronously);
        _capture = tcs;
        for (int vk = 1; vk < 256; vk++) _heldKeys[vk] = (GetAsyncKeyState(vk) & 0x8000) != 0;
        _captureTimeout = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = timeout };
        _captureTimeout.Tick += (_, _) => EndCapture(null);
        _captureTimeout.Start();
        UpdateKeyTimer();
        return tcs.Task;
    }

    void EndCapture(PttBinding? result)
    {
        var tcs = _capture;
        _capture = null;
        _captureTimeout?.Stop();
        _captureTimeout = null;
        UpdateKeyTimer();
        tcs?.TrySetResult(result);
    }

    void UpdateKeyTimer()
    {
        bool need = !_disposed && (_capture != null || _binding?.Kind == PttBinding.KeyKind);
        if (need && !_keyTimer.IsEnabled) _keyTimer.Start();
        else if (!need && _keyTimer.IsEnabled) _keyTimer.Stop();
    }

    void SetDown(bool down)
    {
        if (down == _down) return;
        _down = down;
        try { PttChanged?.Invoke(down); } catch (Exception) { /* a listener's problem must not stop input */ }
    }

    // ------------------------------------------------------------------------------------------ keys

    static bool SkipKey(int vk) => vk is 0x01 or 0x02 or 0x10 or 0x11 or 0x12 or 0x5B or 0x5C or 0xA0 or 0xA1 or 0xA2 or 0xA4 or 0xFF;

    void PollKeys()
    {
        if (_capture != null)
        {
            for (int vk = 1; vk < 256; vk++)
            {
                bool on = (GetAsyncKeyState(vk) & 0x8000) != 0;
                if (!on) { _heldKeys[vk] = false; continue; }
                if (_heldKeys[vk] || SkipKey(vk)) continue;
                EndCapture(vk == 0x1B ? null : PttBinding.Key(vk));   // Esc cancels
                return;
            }
        }
        if (_binding is { Kind: PttBinding.KeyKind } b)
            SetDown((GetAsyncKeyState(b.Button) & 0x8000) != 0);
    }

    // ------------------------------------------------------------------------------------------ raw input

    IntPtr Hook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_INPUT) { try { OnInput(lParam); } catch (Exception) { /* never break the window's message loop */ } }
        else if (msg == WM_INPUT_DEVICE_CHANGE && (int)wParam == GIDC_REMOVAL)
        {
            try { RemoveDevice(lParam); } catch (Exception) { /* never break the window's message loop */ }
        }
        return IntPtr.Zero;   // not handled: WPF passes WM_INPUT on to DefWindowProc, which frees the raw input
    }

    void OnInput(IntPtr hRawInput)
    {
        if (_disposed) return;
        uint size = 0;
        int header = Marshal.SizeOf<RAWINPUTHEADER>();
        if (GetRawInputData(hRawInput, RID_INPUT, IntPtr.Zero, ref size, (uint)header) != 0 || size == 0) return;
        if (size > _bufferSize)
        {
            if (_buffer != IntPtr.Zero) Marshal.FreeHGlobal(_buffer);
            _bufferSize = (int)Math.Max(size, 256);
            _buffer = Marshal.AllocHGlobal(_bufferSize);
        }
        if (GetRawInputData(hRawInput, RID_INPUT, _buffer, ref size, (uint)header) == unchecked((uint)-1)) return;
        if (Marshal.ReadInt32(_buffer, 0) != RIM_TYPEHID) return;
        IntPtr hDevice = Marshal.ReadIntPtr(_buffer, 8);

        if (!_devices.TryGetValue(hDevice, out var dev))
        {
            dev = Device.Open(hDevice);
            _devices[hDevice] = dev;   // a device without buttons is kept too (Usable false), so it is not looked up again
        }
        if (!dev.Usable) return;

        int sizeHid = Marshal.ReadInt32(_buffer, header);
        int count = Marshal.ReadInt32(_buffer, header + 4);
        IntPtr data = _buffer + header + 8;
        bool changedAny = false;
        for (int r = 0; r < count; r++)
        {
            if (header + 8 + (long)(r + 1) * sizeHid > size) break;
            if (dev.ReadReport(data + r * sizeHid, sizeHid, out int newlyPressed)) changedAny = true;
            if (newlyPressed > 0 && _capture != null && dev.HasBaseline)
                EndCapture(new PttBinding(PttBinding.HidKind, newlyPressed, dev.Id, dev.Name));
        }
        dev.HasBaseline = true;   // the first report only shows what is already held; that is not a new press
        if (changedAny && _binding is { Kind: PttBinding.HidKind } b && b.DeviceId == dev.Id) UpdateHidDown();
    }

    void UpdateHidDown()
    {
        if (_binding is not { Kind: PttBinding.HidKind } b) return;
        bool down = false;
        foreach (var d in _devices.Values)   // two identical controllers: either one
            if (d.Usable && d.Id == b.DeviceId && d.IsPressed(b.Button)) { down = true; break; }
        SetDown(down);
    }

    void RemoveDevice(IntPtr hDevice)
    {
        if (!_devices.Remove(hDevice, out var dev)) return;
        dev.Dispose();
        UpdateHidDown();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _keyTimer.Stop();
        EndCapture(null);
        _source.RemoveHook(Hook);
        var rid = new RAWINPUTDEVICE[]
        {
            new() { usUsagePage = 0x01, usUsage = 0x04, dwFlags = RIDEV_REMOVE, hwndTarget = IntPtr.Zero },
            new() { usUsagePage = 0x01, usUsage = 0x05, dwFlags = RIDEV_REMOVE, hwndTarget = IntPtr.Zero },
        };
        RegisterRawInputDevices(rid, (uint)rid.Length, (uint)Marshal.SizeOf<RAWINPUTDEVICE>());
        foreach (var d in _devices.Values) d.Dispose();
        _devices.Clear();
        if (_buffer != IntPtr.Zero) { Marshal.FreeHGlobal(_buffer); _buffer = IntPtr.Zero; _bufferSize = 0; }
    }

    /// <summary>One controller: its preparsed HID data, button ranges per report id, and which buttons are held.</summary>
    sealed class Device : IDisposable
    {
        public string Id = "";
        public string Name = PttBinding.GenericDeviceName;
        public bool Usable;
        public bool HasBaseline;
        IntPtr _preparsed;
        bool _reportIds;
        (byte ReportId, int Min, int Max)[] _ranges = [];
        bool[] _pressed = [];   // index = button number
        bool[] _next = [];
        ushort[] _usages = [];

        public bool IsPressed(int button) => button > 0 && button < _pressed.Length && _pressed[button];

        public static Device Open(IntPtr hDevice)
        {
            var d = new Device();
            try { d.Init(hDevice); } catch (Exception) { d.Usable = false; }
            return d;
        }

        void Init(IntPtr hDevice)
        {
            // vendor and product
            var info = new byte[32];
            BinaryPrimitives.WriteInt32LittleEndian(info, 32);
            uint sz = 32;
            if ((int)GetRawInputDeviceInfo(hDevice, RIDI_DEVICEINFO, info, ref sz) <= 0) return;
            if (BinaryPrimitives.ReadInt32LittleEndian(info.AsSpan(4)) != RIM_TYPEHID) return;
            ushort vid = (ushort)BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(8));
            ushort pid = (ushort)BinaryPrimitives.ReadUInt32LittleEndian(info.AsSpan(12));
            Id = $"{vid:X4}:{pid:X4}";

            // preparsed data
            sz = 0;
            GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, IntPtr.Zero, ref sz);
            if (sz == 0) return;
            _preparsed = Marshal.AllocHGlobal((int)sz);
            if ((int)GetRawInputDeviceInfo(hDevice, RIDI_PREPARSEDDATA, _preparsed, ref sz) <= 0) return;

            var caps = new byte[64];
            if (HidP_GetCaps(_preparsed, caps) != HIDP_STATUS_SUCCESS) return;
            ushort nButtonCaps = BinaryPrimitives.ReadUInt16LittleEndian(caps.AsSpan(46));
            if (nButtonCaps == 0) return;
            var bcaps = new byte[72 * nButtonCaps];
            ushort n = nButtonCaps;
            if (HidP_GetButtonCaps(HidP_Input, bcaps, ref n, _preparsed) != HIDP_STATUS_SUCCESS) return;

            var ranges = new List<(byte, int, int)>();
            int max = 0;
            for (int i = 0; i < n; i++)
            {
                var c = bcaps.AsSpan(72 * i, 72);
                if (BinaryPrimitives.ReadUInt16LittleEndian(c) != UsagePageButton) continue;
                byte reportId = c[2];
                bool isRange = c[12] != 0;
                int lo = BinaryPrimitives.ReadUInt16LittleEndian(c.Slice(56));
                int hi = isRange ? BinaryPrimitives.ReadUInt16LittleEndian(c.Slice(58)) : lo;
                if (hi < lo || lo < 1) continue;
                if (reportId != 0) _reportIds = true;
                ranges.Add((reportId, lo, hi));
                max = Math.Max(max, hi);
            }
            if (ranges.Count == 0) return;
            _ranges = ranges.ToArray();
            _pressed = new bool[max + 1];
            _next = new bool[max + 1];
            uint listLen = HidP_MaxUsageListLength(HidP_Input, UsagePageButton, _preparsed);
            _usages = new ushort[Math.Max(listLen, (uint)max)];
            Name = NameOf(hDevice, vid, pid);
            Usable = true;
        }

        /// <summary>Reads one input report; true when the held buttons changed. <paramref name="newlyPressed"/> is the lowest button that went down, or 0.</summary>
        public bool ReadReport(IntPtr report, int length, out int newlyPressed)
        {
            newlyPressed = 0;
            uint len = (uint)_usages.Length;
            if (HidP_GetUsages(HidP_Input, UsagePageButton, 0, _usages, ref len, _preparsed, report, (uint)length) != HIDP_STATUS_SUCCESS)
                return false;   // e.g. a report with another id that carries no buttons
            byte id = _reportIds ? Marshal.ReadByte(report) : (byte)0;
            Array.Copy(_pressed, _next, _pressed.Length);
            foreach (var (rid, lo, hi) in _ranges)
                if (rid == id) Array.Clear(_next, lo, hi - lo + 1);
            for (int i = 0; i < len; i++)
            {
                int u = _usages[i];
                if (u > 0 && u < _next.Length) _next[u] = true;
            }
            bool changed = false;
            for (int u = 1; u < _next.Length; u++)
            {
                if (_next[u] == _pressed[u]) continue;
                changed = true;
                if (_next[u] && newlyPressed == 0) newlyPressed = u;
            }
            (_pressed, _next) = (_next, _pressed);
            return changed;
        }

        public void Dispose()
        {
            Usable = false;
            if (_preparsed != IntPtr.Zero) { Marshal.FreeHGlobal(_preparsed); _preparsed = IntPtr.Zero; }
        }

        /// <summary>The name the "Set up USB game controllers" panel shows (registry OEMName), else the HID product string.</summary>
        static string NameOf(IntPtr hDevice, ushort vid, ushort pid)
        {
            string key = $@"System\CurrentControlSet\Control\MediaProperties\PrivateProperties\Joystick\OEM\VID_{vid:X4}&PID_{pid:X4}";
            foreach (var root in new[] { Registry.CurrentUser, Registry.LocalMachine })
            {
                try { if (root.OpenSubKey(key)?.GetValue("OEMName") is string n && n.Trim().Length > 0) return n.Trim(); }
                catch (Exception) { /* not readable */ }
            }
            try
            {
                uint chars = 0;
                GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, IntPtr.Zero, ref chars);
                if (chars > 0)
                {
                    var path = new StringBuilder((int)chars + 1);
                    uint cap = (uint)path.Capacity;
                    if ((int)GetRawInputDeviceInfo(hDevice, RIDI_DEVICENAME, path, ref cap) > 0)
                    {
                        using var h = CreateFile(path.ToString(), 0, FILE_SHARE_READ | FILE_SHARE_WRITE, IntPtr.Zero, OPEN_EXISTING, 0, IntPtr.Zero);
                        if (!h.IsInvalid)
                        {
                            var buf = new byte[254];   // 126 wide chars is the HID string limit
                            if (HidD_GetProductString(h, buf, (uint)buf.Length))
                            {
                                string s = Encoding.Unicode.GetString(buf).TrimEnd('\0').Trim();
                                int z = s.IndexOf('\0');
                                if (z >= 0) s = s[..z].Trim();
                                if (s.Length > 0) return s;
                            }
                        }
                    }
                }
            }
            catch (Exception) { /* no product string */ }
            return PttBinding.GenericDeviceName;
        }
    }

    // ------------------------------------------------------------------------------------------ Win32

    const int WM_INPUT = 0x00FF, WM_INPUT_DEVICE_CHANGE = 0x00FE, GIDC_REMOVAL = 2;
    const uint RIDEV_REMOVE = 0x00000001, RIDEV_INPUTSINK = 0x00000100, RIDEV_DEVNOTIFY = 0x00002000;
    const uint RID_INPUT = 0x10000003;
    const uint RIDI_PREPARSEDDATA = 0x20000005, RIDI_DEVICENAME = 0x20000007, RIDI_DEVICEINFO = 0x2000000b;
    const int RIM_TYPEHID = 2;
    const int HidP_Input = 0;
    const ushort UsagePageButton = 0x09;
    const int HIDP_STATUS_SUCCESS = 0x00110000;
    const uint FILE_SHARE_READ = 1, FILE_SHARE_WRITE = 2, OPEN_EXISTING = 3;

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTDEVICE { public ushort usUsagePage, usUsage; public uint dwFlags; public IntPtr hwndTarget; }

    [StructLayout(LayoutKind.Sequential)]
    struct RAWINPUTHEADER { public uint dwType, dwSize; public IntPtr hDevice, wParam; }

    [DllImport("user32.dll", SetLastError = true)]
    static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] devices, uint count, uint size);
    [DllImport("user32.dll")]
    static extern uint GetRawInputData(IntPtr hRawInput, uint command, IntPtr data, ref uint size, uint sizeHeader);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, IntPtr data, ref uint size);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW")]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, byte[] data, ref uint size);
    [DllImport("user32.dll", EntryPoint = "GetRawInputDeviceInfoW", CharSet = CharSet.Unicode)]
    static extern uint GetRawInputDeviceInfo(IntPtr hDevice, uint command, StringBuilder data, ref uint size);
    [DllImport("user32.dll")]
    static extern short GetAsyncKeyState(int vk);

    [DllImport("hid.dll")] static extern int HidP_GetCaps(IntPtr preparsed, byte[] caps);
    [DllImport("hid.dll")] static extern int HidP_GetButtonCaps(int reportType, byte[] caps, ref ushort length, IntPtr preparsed);
    [DllImport("hid.dll")] static extern uint HidP_MaxUsageListLength(int reportType, ushort usagePage, IntPtr preparsed);
    [DllImport("hid.dll")]
    static extern int HidP_GetUsages(int reportType, ushort usagePage, ushort linkCollection, ushort[] usages, ref uint length, IntPtr preparsed, IntPtr report, uint reportLength);
    [DllImport("hid.dll")] static extern bool HidD_GetProductString(SafeFileHandle device, byte[] buffer, uint length);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
    static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);
}
