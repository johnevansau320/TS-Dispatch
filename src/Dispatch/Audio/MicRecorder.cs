using Dispatch.Core.Session;
using NAudio.Wave;

namespace Dispatch.Audio;

/// <summary>Records 16 kHz 16-bit mono from a named microphone ("" = the Windows default). Never throws; sets Problem instead.</summary>
public sealed class MicRecorder : IRecorder, IDisposable
{
    /// <summary>WaveIn device number of the Windows default microphone (WAVE_MAPPER).</summary>
    public const int DefaultDevice = -1;
    static readonly TimeSpan StopWait = TimeSpan.FromMilliseconds(500);

    readonly object _lock = new();
    readonly List<float> _buffer = new();
    readonly bool _usable;
    readonly int _device = DefaultDevice;
    WaveInEvent? _wave;
    string? _problem;

    public MicRecorder(string deviceName)
    {
        try
        {
            int count = WaveInEvent.DeviceCount;
            if (count <= 0) { _problem = "No microphone"; return; }
            if (string.IsNullOrWhiteSpace(deviceName)) { _device = DefaultDevice; _usable = true; return; }
            for (int i = 0; i < count; i++)
            {
                var name = WaveInEvent.GetCapabilities(i).ProductName;
                // ProductName is truncated to 31 chars by the driver, so accept a prefix match either way.
                if (name.Equals(deviceName, StringComparison.OrdinalIgnoreCase)
                    || deviceName.StartsWith(name, StringComparison.OrdinalIgnoreCase)) { _device = i; _usable = true; return; }
            }
            _problem = "Microphone not found";
        }
        catch (Exception)
        {
            _problem = "No microphone";
        }
    }

    public string? Problem { get { lock (_lock) return _problem; } }

    /// <summary>The device number used (-1 = the Windows default microphone).</summary>
    public int DeviceNumber => _device;

    /// <summary>The microphones Windows offers (names as the driver reports them; empty when none or on error).</summary>
    public static IReadOnlyList<string> DeviceNames()
    {
        var list = new List<string>();
        try
        {
            for (int i = 0; i < WaveInEvent.DeviceCount; i++) list.Add(WaveInEvent.GetCapabilities(i).ProductName);
        }
        catch (Exception) { }
        return list;
    }

    public void Start()
    {
        if (!_usable) return;
        StopCapture();                      // a capture left running (missed release) ends first
        lock (_lock) _buffer.Clear();
        WaveInEvent? w = null;
        try
        {
            // Built without a SynchronizationContext, so RecordingStopped is raised on NAudio's own thread and
            // StopCapture can wait for it even when called on the UI thread.
            var ctx = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try { w = new WaveInEvent { DeviceNumber = _device, WaveFormat = new WaveFormat(16000, 16, 1), BufferMilliseconds = 50 }; }
            finally { SynchronizationContext.SetSynchronizationContext(ctx); }
            w.DataAvailable += OnData;
            w.StartRecording();
            lock (_lock) { _wave = w; _problem = null; }   // a working start clears an earlier failure
        }
        catch (Exception)
        {
            if (w != null)
            {
                w.DataAvailable -= OnData;
                try { w.Dispose(); } catch (Exception) { }
            }
            lock (_lock) _problem = "Microphone could not be opened";
        }
    }

    void OnData(object? s, WaveInEventArgs e)
    {
        lock (_lock)
            for (int i = 0; i + 1 < e.BytesRecorded; i += 2)
                _buffer.Add(BitConverter.ToInt16(e.Buffer, i) / 32768f);
    }

    /// <summary>Stops recording and waits (up to 500 ms) for NAudio to hand over the last buffers, still collecting them,
    /// so the end of the last word is kept. NAudio is never called while holding the lock.</summary>
    void StopCapture()
    {
        WaveInEvent? w;
        lock (_lock) { w = _wave; _wave = null; }
        if (w == null) return;
        var stopped = new ManualResetEventSlim(false);
        EventHandler<StoppedEventArgs> onStopped = (_, _) => stopped.Set();
        w.RecordingStopped += onStopped;
        try
        {
            w.StopRecording();
            stopped.Wait(StopWait);
        }
        catch (Exception) { }
        finally
        {
            w.DataAvailable -= OnData;
            w.RecordingStopped -= onStopped;
            try { w.Dispose(); } catch (Exception) { }
            stopped.Dispose();
        }
    }

    public float[] Stop()
    {
        StopCapture();
        lock (_lock)
        {
            var result = _buffer.ToArray();
            _buffer.Clear();
            return result;
        }
    }

    public void Dispose() => StopCapture();
}
