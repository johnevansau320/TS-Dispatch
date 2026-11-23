using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using Dispatch.Ai;
using Dispatch.Audio;
using Dispatch.Input;
using Dispatch.Ui;
using Dispatch.Core.Brain;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Settings;
using Dispatch.Core.Telemetry;

namespace Dispatch;

public static class Program
{
    [DllImport("kernel32.dll")] static extern bool AttachConsole(int pid);
    [DllImport("kernel32.dll")] static extern bool AllocConsole();
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr h, int cmd);
    [DllImport("user32.dll")] static extern bool IsIconic(IntPtr h);

    /// <summary>One dispatcher per Windows session: two copies would both talk, both take the push-to-talk button
    /// and fight over the tablet port.</summary>
    const string InstanceName = @"Local\TS-Dispatch-Instance";

    /// <summary>Brings the copy that is already running to the front.</summary>
    static void ShowOtherCopy()
    {
        try
        {
            int me = Environment.ProcessId;
            foreach (var p in System.Diagnostics.Process.GetProcessesByName(System.Diagnostics.Process.GetCurrentProcess().ProcessName))
            {
                if (p.Id == me || p.MainWindowHandle == IntPtr.Zero) continue;
                if (IsIconic(p.MainWindowHandle)) ShowWindow(p.MainWindowHandle, 9 /* SW_RESTORE */);
                SetForegroundWindow(p.MainWindowHandle);
                return;
            }
        }
        catch (Exception) { }
    }

    [STAThread]
    public static int Main(string[] args)
    {
        string? say = null, speak = null, snapshot = null, size = null, eventName = null;
        bool pttTest = false, demo = false;
        for (int i = 0; i < args.Length; i++)
        {
            if (args[i] == "--config" && i + 1 < args.Length)
                AppSettings.PathOverride = args[++i];
            else if (args[i] == "--say" && i + 1 < args.Length)
                say = args[++i];
            else if (args[i] == "--speak" && i + 1 < args.Length)
                speak = args[++i];
            else if (args[i] == "--ptt-test")
                pttTest = true;
            else if (args[i] == "--demo")
                demo = true;
            else if (args[i] == "--snapshot" && i + 1 < args.Length)
                snapshot = args[++i];
            else if (args[i] == "--size" && i + 1 < args.Length)
                size = args[++i];
            else if (args[i] == "--event" && i + 1 < args.Length)
                eventName = args[++i];
        }

        if (say != null) return Say(say);
        if (speak != null) return Speak(speak);
        if (pttTest) return PttTest();

        if (snapshot != null) return Snapshot(snapshot, size);

        EventKind? inject = null;
        if (eventName != null)
        {
            if (!Enum.TryParse<EventKind>(eventName, true, out var k) || !Enum.IsDefined(k))
            {
                if (!AttachConsole(-1)) AllocConsole();
                Console.WriteLine("Unknown event kind. Use one of: " + string.Join(", ", Enum.GetNames<EventKind>()));
                return 2;
            }
            inject = k;
        }

        using var instance = new Mutex(true, InstanceName, out bool firstCopy);
        if (!firstCopy)
        {
            ShowOtherCopy();
            return 0;
        }

        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        MainWindow? window = null;
        // A problem shows in the window, not as a crash.
        app.DispatcherUnhandledException += (_, e) =>
        {
            e.Handled = true;
            try { window?.ReportError(e.Exception); } catch (Exception) { }
        };
        TaskScheduler.UnobservedTaskException += (_, e) =>
        {
            e.SetObserved();
            var w = window;
            try { w?.Dispatcher.BeginInvoke(() => w.ReportError(e.Exception)); } catch (Exception) { }
        };
        try { window = new MainWindow(AppSettings.Load(), live: true, demo, inject); }
        catch (Exception ex)
        {
            MessageBox.Show("TS Dispatch could not start: " + ex.Message, MainWindow.AppTitle,
                MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
        return app.Run(window);
    }

    /// <summary>--snapshot out.png [--size WxH]: the window with demo data rendered to a PNG (default 900x420);
    /// no audio, network or wheel. Exit code 0 when written.</summary>
    static int Snapshot(string path, string? size)
    {
        int w = 900, h = 420;
        if (size != null)
        {
            var p = size.ToLowerInvariant().Split('x');
            if (p.Length != 2 || !int.TryParse(p[0], out w) || !int.TryParse(p[1], out h) || w < 200 || h < 150 || w > 8000 || h > 8000)
            {
                if (!AttachConsole(-1)) AllocConsole();
                Console.WriteLine("--size must look like 900x420");
                return 2;
            }
        }
        try
        {
            var window = new MainWindow(AppSettings.Load(), live: false, demo: true, inject: null);
            window.SaveSnapshot(path, w, h);
            return 0;
        }
        catch (Exception ex)
        {
            if (!AttachConsole(-1)) AllocConsole();
            Console.WriteLine("Snapshot failed: " + ex.Message);
            return 1;
        }
    }

    /// <summary>--say "text": one driver line through the brain, printed with token counts.</summary>
    static int Say(string text)
    {
        if (!AttachConsole(-1)) AllocConsole();
        var settings = AppSettings.Load();
        var key = string.IsNullOrEmpty(settings.ApiKeyProtected) ? null : ApiKeyStore.Unprotect(settings.ApiKeyProtected);
        if (string.IsNullOrWhiteSpace(key))
        {
            Console.WriteLine("No API key set");
            return 1;
        }

        var dir = Path.Combine(Path.GetTempPath(), "TS-Dispatch-say-" + Guid.NewGuid().ToString("N"));
        try
        {
            var inner = new AnthropicChatModel(key, settings.Model);
            var probe = new CountingModel(inner);
            var brain = new DispatcherBrain(probe, new RadioLog(Path.Combine(dir, "radio.jsonl")),
                new JobHistory(Path.Combine(dir, "jobs.json")), new CostMeter(), TimeSpan.FromSeconds(30), new Random());
            var persona = Persona.For(settings, "ATS");
            var reply = brain.ReplyToDriverAsync(text, TelemetrySnapshot.Offline, persona, settings.DriverName, "mi")
                .GetAwaiter().GetResult();
            Console.WriteLine(reply);
            Console.WriteLine($"tokens in: {probe.InputTokens}, out: {probe.OutputTokens}");
            if (brain.Problem != null) Console.WriteLine(brain.Problem);
            return 0;
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch (Exception) { }
        }
    }

    /// <summary>--speak "text": the ATS dispatcher's voice and the radio setting, waits until done.</summary>
    static int Speak(string text)
    {
        if (!AttachConsole(-1)) AllocConsole();
        var settings = AppSettings.Load();
        var speaker = new RadioSpeaker(settings.RadioEffect);
        speaker.SpeakAsync(text, settings.AtsDispatcher.Voice, CancellationToken.None).GetAwaiter().GetResult();
        if (speaker.Problem != null) Console.WriteLine(speaker.Problem);
        return 0;
    }

    /// <summary>
    /// --ptt-test: a small window captures one wheel button or key (30 s), shows it, then lists its down / up changes for 15 s
    /// (also on the console). Exit code 0 when something was bound, 1 when nothing was pressed or Esc cancelled.
    /// </summary>
    static int PttTest()
    {
        if (!AttachConsole(-1)) AllocConsole();
        var app = new Application { ShutdownMode = ShutdownMode.OnMainWindowClose };
        var text = new TextBlock { Foreground = new SolidColorBrush(Color.FromRgb(0xE0, 0xE0, 0xE0)), FontSize = 14, Margin = new Thickness(12), TextWrapping = TextWrapping.Wrap };
        var window = new Window
        {
            Title = "Dispatch push-to-talk test", Width = 460, Height = 320, Topmost = true,
            WindowStartupLocation = WindowStartupLocation.CenterScreen,
            Background = new SolidColorBrush(Color.FromRgb(0x1E, 0x1E, 0x1E)),
            Content = new ScrollViewer { Content = text, VerticalScrollBarVisibility = ScrollBarVisibility.Auto },
        };
        int exit = 1;
        void Line(string s)
        {
            text.Text += (text.Text.Length > 0 ? Environment.NewLine : "") + s;
            Console.WriteLine(s);
        }

        RawWheelInput? input = null;
        window.SourceInitialized += async (_, _) =>
        {
            try
            {
                input = new RawWheelInput(new WindowInteropHelper(window).Handle);
                if (input.Problem != null) Line(input.Problem);
                Line("Press a wheel button or key to bind (Esc cancels)…");
                var binding = await input.CaptureAsync(TimeSpan.FromSeconds(30));
                if (binding == null)
                {
                    Line("Nothing bound (timed out or Esc).");
                    await Task.Delay(1500);
                }
                else
                {
                    exit = 0;
                    Line($"Bound: {binding.Describe()}  ({binding.Serialize()})");
                    Line("Press it a few times; watching for 15 s…");
                    var start = DateTime.Now;
                    input.PttChanged += down => Line($"{(DateTime.Now - start).TotalSeconds,6:0.00} s  {(down ? "down" : "up")}");
                    input.Binding = binding;
                    await Task.Delay(TimeSpan.FromSeconds(15));
                    Line("Done.");
                }
            }
            catch (Exception ex)
            {
                Line("Error: " + ex.Message);
                exit = 2;
            }
            window.Close();
        };
        window.Closed += (_, _) => input?.Dispose();
        app.Run(window);
        return exit;
    }

    sealed class CountingModel : IChatModel
    {
        readonly IChatModel _inner;
        public long InputTokens, OutputTokens;
        public CountingModel(IChatModel inner) => _inner = inner;
        public async Task<ModelReply> CompleteAsync(string system, IReadOnlyList<ChatTurn> turns, CancellationToken ct)
        {
            var r = await _inner.CompleteAsync(system, turns, ct);
            InputTokens += r.InputTokens; OutputTokens += r.OutputTokens;
            return r;
        }
    }
}
