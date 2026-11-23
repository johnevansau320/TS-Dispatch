using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Dispatch.Ai;
using Dispatch.Audio;
using Dispatch.Core.Brain;
using Dispatch.Core.Settings;
using Dispatch.Core.Tablet;
using Dispatch.Input;
using Dispatch.Speech;

namespace Dispatch.Ui;

/// <summary>
/// Modal settings: edits a copy of the settings; <see cref="Result"/> holds the edited copy after Save.
/// The API key is only ever written (DPAPI) and never shown again.
/// </summary>
public sealed class SettingsWindow : Window
{
    readonly AppSettings _s;
    readonly RawWheelInput? _input;
    readonly Grid _form = new() { Margin = new Thickness(18, 14, 18, 8) };
    int _row;

    public AppSettings? Result { get; private set; }

    // Controls
    readonly TextBox _driver;
    readonly PersonaControls _ats, _ets2;
    readonly ComboBox _level;
    readonly TextBlock _levelNote = Note("");
    readonly CheckBox _cbOn;
    readonly ComboBox _cbLevel;
    readonly Slider _cbVolume;
    readonly TextBlock _cbVolumeText = Theme.Label("", 13);
    string _binding;
    readonly TextBlock _pttText = Theme.Label("", 13);
    readonly Button _pttSet = Theme.Button("Set button");
    bool _capturing;
    readonly ComboBox _mic;
    readonly CheckBox _radio;
    readonly TextBox _host;
    readonly ComboBox _units;
    readonly ComboBox _model;
    readonly TextBlock _keyStatus = Theme.Label("", 13);
    readonly Button _keyReplace = Theme.Button("Replace");
    readonly Button _keyRemove = Theme.Button("Remove key");
    bool _removeKey;                    // Save clears the stored key
    readonly PasswordBox _keyBox = Theme.PasswordBox();
    readonly Button _keyTest = Theme.Button("Test");
    readonly TextBlock _keyResult = Theme.Label("", 13);
    readonly TextBlock _speechStatus = Theme.Label("", 13);
    readonly Button _speechDownload = Theme.Button("Download speech model (about 150 MB)");
    readonly ProgressBar _speechBar = new() { Height = 6, Minimum = 0, Maximum = 100, Visibility = Visibility.Collapsed, Margin = new Thickness(0, 6, 0, 0), Background = Theme.BarTrack, Foreground = Theme.Amber, BorderThickness = new Thickness(0) };
    CancellationTokenSource? _download;
    readonly CheckBox _updates;
    readonly CheckBox _tabletOn;
    readonly TextBox _tabletPort;
    readonly TextBlock _tabletNote = Note("");

    static readonly (string Text, string Value)[] Manners =
    {
        ("Friendly", "friendly"), ("Gruff", "gruff"), ("By the book", "by-the-book"),
    };

    static readonly (string Text, string Value)[] Levels =
    {
        ("Quiet", nameof(ChatLevel.Quiet)), ("Normal", nameof(ChatLevel.Normal)), ("Busy", nameof(ChatLevel.Busy)),
    };

    static readonly Dictionary<string, string> LevelNotes = new()
    {
        [nameof(ChatLevel.Quiet)] = "Only the essentials: new job, loaded, deadline, damage, low fuel, nearly there, delivered.",
        [nameof(ChatLevel.Normal)] = "Also fines, refuelling, ferries and trains, long stops, check-ins and rest reminders.",
        [nameof(ChatLevel.Busy)] = "Everything, plus background chatter from other drivers in the fleet.",
    };

    sealed record PersonaControls(TextBox Name, TextBox Region, ComboBox Manner, ComboBox Voice);

    static readonly (string Text, string Value)[] CbLevels =
    {
        ("Quiet - now and then", nameof(ChatLevel.Quiet)), ("Normal - every few minutes", nameof(ChatLevel.Normal)),
        ("Busy - lots of chatter", nameof(ChatLevel.Busy)),
    };

    public SettingsWindow(AppSettings current, RawWheelInput? input, string? tabletProblem = null, string? cbProblem = null)
    {
        _s = current.Clone();
        _input = input;
        _binding = _s.PttBinding ?? "";

        Title = "Dispatch settings";
        Width = 600;
        Height = 680;
        MinWidth = 520;
        MinHeight = 400;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Theme.Background;
        FontFamily = Theme.Font;
        Foreground = Theme.Text;
        SourceInitialized += (_, _) => Theme.DarkTitleBar(this);

        _form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(170) });
        _form.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        // Driver
        Section("Driver");
        _driver = Theme.TextBox(_s.DriverName);
        Row("Your name", _driver, "Dispatch calls you by this name.");

        // Dispatchers
        Section("ATS dispatcher");
        _ats = PersonaRows(_s.AtsDispatcher);
        Section("ETS2 dispatcher");
        _ets2 = PersonaRows(_s.Ets2Dispatcher);

        // Radio
        Section("Radio");
        _level = Combo(Levels, _s.Level.ToString());
        _level.SelectionChanged += (_, _) => _levelNote.Text = LevelNotes.GetValueOrDefault(Value(_level), "");
        _levelNote.Text = LevelNotes.GetValueOrDefault(Value(_level), "");
        Row("Chat level", Stack(_level, _levelNote));

        _pttText.Text = Describe(_binding);
        _pttText.VerticalAlignment = VerticalAlignment.Center;
        _pttSet.Margin = new Thickness(12, 0, 0, 0);
        _pttSet.Click += async (_, _) => await CaptureAsync();
        var pttLine = new DockPanel();
        DockPanel.SetDock(_pttSet, Dock.Right);
        pttLine.Children.Add(_pttSet);
        pttLine.Children.Add(_pttText);
        Row("Push to talk", pttLine,
            "Press \"Set button\", then the wheel button (or key) within 10 seconds. The GPS app uses its own button, so pick a different one.");

        var mics = new List<(string, string)> { ("Default microphone", "") };
        foreach (var m in MicRecorder.DeviceNames()) mics.Add((m, m));
        if (!string.IsNullOrEmpty(_s.Microphone) && !mics.Any(m => m.Item2 == _s.Microphone)) mics.Add((_s.Microphone + " (not found)", _s.Microphone));
        _mic = Combo(mics, _s.Microphone ?? "");
        Row("Microphone", _mic);

        _radio = Check("Radio effect (band-limited sound and squelch clicks)", _s.RadioEffect);
        Row("", _radio);

        // CB radio
        Section("CB radio");
        _cbOn = Check("CB radio on (other drivers chatting; say \"Radio...\" or \"Breaker...\" to join in)", _s.CbEnabled);
        Row("", _cbOn);
        _cbLevel = Combo(CbLevels, _s.CbLevel.ToString());
        Row("CB chatter", _cbLevel);
        _cbVolume = new Slider
        {
            Minimum = 0, Maximum = 100, Value = _s.CbVolume, TickFrequency = 5, IsSnapToTickEnabled = true,
            Width = 220, VerticalAlignment = VerticalAlignment.Center,
        };
        _cbVolumeText.Text = $"{_s.CbVolume} %";
        _cbVolumeText.Margin = new Thickness(10, 0, 0, 0);
        _cbVolumeText.VerticalAlignment = VerticalAlignment.Center;
        _cbVolume.ValueChanged += (_, _) => _cbVolumeText.Text = $"{(int)_cbVolume.Value} %";
        var vol = new StackPanel { Orientation = Orientation.Horizontal };
        vol.Children.Add(_cbVolume);
        vol.Children.Add(_cbVolumeText);
        Row("CB volume", vol, cbProblem != null ? "CB: " + cbProblem : "Only the CB voices; the dispatcher keeps full volume.");

        // Game
        Section("Game");
        _host = Theme.TextBox(_s.TelemetryHost);
        Row("Telemetry host", _host, "The TruckSim GPS Telemetry Server, usually 127.0.0.1:31377.");
        _units = Combo(new[] { ("Follow the game (miles in ATS, km in ETS2)", "game"), ("Metric (km)", "metric"), ("Imperial (miles)", "imperial") }, _s.Units);
        Row("Units", _units);

        // AI
        Section("AI");
        _model = Combo(new[] { ("Haiku 5.5 — default, cheapest", "claude-haiku-5-5"), ("Opus 5.5 — most natural, higher cost", "claude-opus-5-5") }, _s.Model);
        Row("Claude model", _model);

        _keyReplace.Margin = new Thickness(12, 0, 0, 0);
        _keyReplace.Click += (_, _) => ShowKeyBox(true);
        _keyRemove.Margin = new Thickness(8, 0, 0, 0);
        _keyRemove.Click += (_, _) => { _removeKey = true; _keyBox.Clear(); ShowKeyBox(true); };
        var keyLine = new DockPanel();
        DockPanel.SetDock(_keyRemove, Dock.Right);
        DockPanel.SetDock(_keyReplace, Dock.Right);
        keyLine.Children.Add(_keyRemove);
        keyLine.Children.Add(_keyReplace);
        _keyStatus.VerticalAlignment = VerticalAlignment.Center;
        keyLine.Children.Add(_keyStatus);
        _keyBox.Margin = new Thickness(0, 6, 0, 0);
        _keyTest.Click += async (_, _) => await TestKeyAsync();
        _keyResult.Margin = new Thickness(12, 0, 0, 0);
        _keyResult.VerticalAlignment = VerticalAlignment.Center;
        var testLine = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
        testLine.Children.Add(_keyTest);
        testLine.Children.Add(_keyResult);
        Row("Anthropic API key", Stack(keyLine, _keyBox, testLine),
            "Stored encrypted for your Windows account and never shown again. Only text (your words, job facts, your name) is sent to Anthropic.");
        ShowKeyBox(string.IsNullOrEmpty(_s.ApiKeyProtected) || StoredKey() == null);

        // Speech
        Section("Speech to text");
        _speechDownload.HorizontalAlignment = HorizontalAlignment.Left;
        _speechDownload.Click += async (_, _) => await DownloadAsync();
        _speechStatus.VerticalAlignment = VerticalAlignment.Center;
        Row("Speech model", Stack(_speechStatus, _speechDownload, _speechBar),
            "Whisper runs on this PC; your voice never leaves it and is not stored.");
        ShowSpeechState();

        // Tablet
        Section("Tablet");
        _tabletOn = Check("Share this window with the Dispatch tablet app", _s.TabletServer);
        Row("", _tabletOn);
        _tabletPort = Theme.TextBox(_s.TabletPort.ToString(CultureInfo.InvariantCulture));
        _tabletPort.Width = 90;
        _tabletPort.HorizontalAlignment = HorizontalAlignment.Left;
        _tabletPort.TextChanged += (_, _) => ShowTabletNote(tabletProblem);
        Row("Port", _tabletPort);
        Row("", _tabletNote);
        ShowTabletNote(tabletProblem);

        // Updates
        Section("Updates");
        _updates = Check("Check for updates once a day (only looks on GitHub; nothing is downloaded)", _s.CheckUpdates);
        Row("", _updates);
        var version = Note(MainWindow.AppTitle + " " + UpdateCheck.CurrentText);
        Row("", version);

        // Buttons
        var save = Theme.Button("Save");
        save.MinWidth = 90;
        save.Click += (_, _) => Save();
        var cancel = Theme.Button("Cancel");
        cancel.MinWidth = 90;
        cancel.IsCancel = true;
        cancel.Margin = new Thickness(10, 0, 0, 0);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(18, 10, 18, 14) };
        buttons.Children.Add(save);
        buttons.Children.Add(cancel);
        DockPanel.SetDock(buttons, Dock.Bottom);
        var bottomLine = new Border { Height = 1, Background = Theme.Border };
        DockPanel.SetDock(bottomLine, Dock.Bottom);

        var root = new DockPanel();
        root.Children.Add(buttons);
        root.Children.Add(bottomLine);
        root.Children.Add(new ScrollViewer { Content = _form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        Content = root;

        PreviewKeyDown += (_, e) => { if (_capturing) e.Handled = true; };   // the capture reads keys itself
        Loaded += async (_, _) => await LoadVoicesAsync();
        Closed += (_, _) => { try { _download?.Cancel(); } catch (ObjectDisposedException) { } };
    }

    // ------------------------------------------------------------------ form helpers

    void Section(string title)
    {
        var t = Theme.Label(title.ToUpperInvariant(), 11, Theme.Amber, bold: true);
        t.Margin = new Thickness(0, _row == 0 ? 0 : 16, 0, 6);
        _form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(t, _row++);
        Grid.SetColumnSpan(t, 2);
        _form.Children.Add(t);
    }

    void Row(string label, UIElement control, string? note = null)
    {
        _form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var l = Theme.Label(label, 13, Theme.Dim);
        l.Margin = new Thickness(0, 5, 12, 0);
        l.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetRow(l, _row);
        var body = note == null ? control : Stack(control, Note(note));
        if (body is FrameworkElement fe) fe.Margin = new Thickness(0, 2, 0, 6);
        Grid.SetRow(body, _row);
        Grid.SetColumn(body, 1);
        _form.Children.Add(l);
        _form.Children.Add(body);
        _row++;
    }

    static StackPanel Stack(params UIElement[] items)
    {
        var p = new StackPanel();
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    static TextBlock Note(string text)
    {
        var t = Theme.Label(text, 11.5, Theme.Dim);
        t.TextWrapping = TextWrapping.Wrap;
        t.TextTrimming = TextTrimming.None;
        t.Margin = new Thickness(0, 3, 0, 0);
        return t;
    }

    static CheckBox Check(string text, bool on) => new()
    {
        Content = new TextBlock { Text = text, TextWrapping = TextWrapping.Wrap, Foreground = Theme.Text, FontSize = 13 },
        IsChecked = on, Foreground = Theme.Text, VerticalContentAlignment = VerticalAlignment.Center,
    };

    static ComboBox Combo(IEnumerable<(string Text, string Value)> items, string selected)
    {
        var c = new ComboBox { FontSize = 13, MinWidth = 220, HorizontalAlignment = HorizontalAlignment.Stretch };
        Fill(c, items, selected);
        return c;
    }

    static void Fill(ComboBox c, IEnumerable<(string Text, string Value)> items, string selected)
    {
        c.Items.Clear();
        foreach (var (text, value) in items)
        {
            var item = new ComboBoxItem { Content = text, Tag = value };
            c.Items.Add(item);
            if (value == selected) c.SelectedItem = item;
        }
        if (c.SelectedItem == null && c.Items.Count > 0) c.SelectedIndex = 0;
    }

    static string Value(ComboBox c) => (c.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    PersonaControls PersonaRows(PersonaSettings p)
    {
        var name = Theme.TextBox(p.Name);
        Row("Name", name);
        var region = Theme.TextBox(p.Region);
        Row("Region / depot", region);
        var manner = Combo(Manners, p.Manner);
        Row("Manner", manner);
        var voice = Combo(VoiceItems(Array.Empty<string>(), p.Voice), p.Voice ?? "");
        Row("Voice", voice);
        return new PersonaControls(name, region, manner, voice);
    }

    static List<(string, string)> VoiceItems(IReadOnlyList<string> voices, string? current)
    {
        var list = new List<(string, string)> { ("Default Windows voice", "") };
        foreach (var v in voices) list.Add((v, v));
        if (!string.IsNullOrEmpty(current) && !voices.Contains(current)) list.Add((current, current));
        return list;
    }

    async Task LoadVoicesAsync()
    {
        IReadOnlyList<string> voices;
        try { voices = await Task.Run(RadioSpeaker.Voices); }
        catch (Exception) { return; }
        foreach (var c in new[] { _ats.Voice, _ets2.Voice })
        {
            var current = Value(c);
            Fill(c, VoiceItems(voices, current), current);
        }
    }

    static string Describe(string binding) =>
        PttBinding.Parse(binding)?.Describe() ?? "Not set";

    // ------------------------------------------------------------------ push to talk

    async Task CaptureAsync()
    {
        if (_input == null)
        {
            _pttText.Text = "Buttons cannot be read right now";
            return;
        }
        _capturing = true;
        _pttSet.IsEnabled = false;
        _pttText.Text = "Press the button now…";
        _pttText.Foreground = Theme.Amber;
        try
        {
            var b = await _input.CaptureAsync(TimeSpan.FromSeconds(10));
            if (b != null) _binding = b.Serialize();
        }
        catch (Exception) { }
        finally
        {
            _capturing = false;
            _pttSet.IsEnabled = true;
            _pttText.Text = Describe(_binding);
            _pttText.Foreground = Theme.Text;
        }
    }

    // ------------------------------------------------------------------ API key

    /// <summary>The stored key decrypted, or null (none, removed, or not readable on this PC / Windows account).</summary>
    string? StoredKey() =>
        _removeKey || string.IsNullOrEmpty(_s.ApiKeyProtected) ? null : ApiKeyStore.Unprotect(_s.ApiKeyProtected);

    void ShowKeyBox(bool show)
    {
        bool stored = !_removeKey && !string.IsNullOrEmpty(_s.ApiKeyProtected);
        bool readable = stored && StoredKey() != null;
        (_keyStatus.Text, _keyStatus.Foreground) =
            _removeKey ? ("Key will be removed when you save: dispatch then uses built-in lines", Theme.Amber)
            : readable ? ("Key saved", Theme.Green)
            : stored ? ("Saved key can't be read on this PC: enter it again", Theme.Amber)
            : ("No key: dispatch uses built-in lines", Theme.Dim);
        _keyStatus.TextWrapping = TextWrapping.Wrap;
        _keyReplace.Visibility = readable && !show ? Visibility.Visible : Visibility.Collapsed;
        _keyRemove.Visibility = stored ? Visibility.Visible : Visibility.Collapsed;
        _keyBox.Visibility = show || !readable ? Visibility.Visible : Visibility.Collapsed;
        if (show && stored) _keyBox.Focus();
    }

    async Task TestKeyAsync()
    {
        var typed = _keyBox.Password.Trim();
        var key = typed.Length > 0 ? typed : StoredKey();
        if (string.IsNullOrWhiteSpace(key))
        {
            _keyResult.Text = "Enter a key first";
            _keyResult.Foreground = Theme.Amber;
            return;
        }
        _keyTest.IsEnabled = false;
        _keyResult.Text = "Testing…";
        _keyResult.Foreground = Theme.Dim;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var model = new AnthropicChatModel(key, Value(_model));
            await model.CompleteAsync("You are checking a radio link. Reply with the single word OK.",
                new[] { new ChatTurn("user", "Radio check.") }, cts.Token);
            _keyResult.Text = "OK";
            _keyResult.Foreground = Theme.Green;
        }
        catch (OperationCanceledException)
        {
            _keyResult.Text = "No answer within 15 s";
            _keyResult.Foreground = Theme.Red;
        }
        catch (Exception ex)
        {
            // Only the error type: messages could echo request details.
            _keyResult.Text = "Failed: " + ex.GetType().Name;
            _keyResult.Foreground = Theme.Red;
        }
        finally { _keyTest.IsEnabled = true; }
    }

    // ------------------------------------------------------------------ tablet

    bool TryTabletPort(out int port) =>
        int.TryParse(_tabletPort.Text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out port) && port is >= 1024 and <= 65535;

    void ShowTabletNote(string? problem)
    {
        bool ok = TryTabletPort(out var port);
        _tabletPort.BorderBrush = ok ? Theme.Border : Theme.Red;
        var text = new System.Text.StringBuilder();
        if (!ok) text.AppendLine("Enter a port from 1024 to 65535.");
        else
        {
            var addresses = TabletServer.LocalAddresses();
            if (addresses.Count > 0)
                text.AppendLine("On the tablet enter: " + string.Join(", ", addresses.Select(a => port == 31379 ? a : a + ":" + port)));
        }
        if (!string.IsNullOrEmpty(problem)) text.AppendLine(problem);
        text.Append("Windows may ask to allow Dispatch through the firewall: choose Allow on private networks.");
        _tabletNote.Text = text.ToString();
        _tabletNote.Foreground = ok ? Theme.Dim : Theme.Red;
    }

    // ------------------------------------------------------------------ speech model

    void ShowSpeechState()
    {
        bool present = ModelDownloader.Present;
        _speechStatus.Text = present ? "Installed" : "Not downloaded yet: push to talk needs it";
        _speechStatus.Foreground = present ? Theme.Green : Theme.Dim;
        _speechDownload.Visibility = present ? Visibility.Collapsed : Visibility.Visible;
        _speechDownload.Margin = new Thickness(0, 6, 0, 0);
    }

    async Task DownloadAsync()
    {
        var folder = Path.GetDirectoryName(ModelDownloader.ModelPath);
        var ok = MessageBox.Show(this,
            "Download the speech model now?\n\n" +
            "File: ggml-base.en.bin (Whisper base, English)\n" +
            "From: Hugging Face (huggingface.co)\n" +
            "Size: about 150 MB\n\n" +
            "It is saved in " + folder + " and turns your words into text on this PC only.",
            "Download speech model", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (ok != MessageBoxResult.Yes) return;

        _download = new CancellationTokenSource();
        _speechDownload.IsEnabled = false;
        _speechBar.Value = 0;
        _speechBar.Visibility = Visibility.Visible;
        _speechStatus.Text = "Downloading… keep this window open";
        _speechStatus.Foreground = Theme.Amber;
        try
        {
            await ModelDownloader.DownloadAsync(new Progress<double>(p => _speechBar.Value = p * 100), _download.Token);
            _speechBar.Visibility = Visibility.Collapsed;
            ShowSpeechState();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            _speechBar.Visibility = Visibility.Collapsed;
            _speechStatus.Text = "Download failed: " + ex.Message;
            _speechStatus.Foreground = Theme.Red;
            _speechStatus.TextWrapping = TextWrapping.Wrap;
            _speechDownload.IsEnabled = true;
        }
    }

    // ------------------------------------------------------------------ save

    void Save()
    {
        if (!TryTabletPort(out var tabletPort))
        {
            _tabletPort.Focus();
            return;
        }
        _s.DriverName = _driver.Text.Trim();
        Apply(_s.AtsDispatcher, _ats);
        Apply(_s.Ets2Dispatcher, _ets2);
        _s.Level = Enum.TryParse<ChatLevel>(Value(_level), out var lv) ? lv : ChatLevel.Normal;
        _s.PttBinding = _binding;
        _s.Microphone = Value(_mic);
        _s.RadioEffect = _radio.IsChecked == true;
        _s.CbEnabled = _cbOn.IsChecked == true;
        _s.CbLevel = Enum.TryParse<ChatLevel>(Value(_cbLevel), out var cbl) ? cbl : ChatLevel.Normal;
        _s.CbVolume = (int)Math.Round(_cbVolume.Value);
        _s.TelemetryHost = string.IsNullOrWhiteSpace(_host.Text) ? new AppSettings().TelemetryHost : _host.Text.Trim();
        _s.Units = Value(_units);
        _s.Model = Value(_model);
        _s.CheckUpdates = _updates.IsChecked == true;
        _s.TabletServer = _tabletOn.IsChecked == true;
        _s.TabletPort = tabletPort;
        var key = _keyBox.Password.Trim();
        if (key.Length > 0) _s.ApiKeyProtected = ApiKeyStore.Protect(key);
        else if (_removeKey) _s.ApiKeyProtected = "";   // the session then runs with built-in lines
        _keyBox.Clear();
        Result = _s;
        DialogResult = true;
    }

    static void Apply(PersonaSettings p, PersonaControls c)
    {
        p.Name = c.Name.Text.Trim();
        p.Region = c.Region.Text.Trim();
        p.Manner = Value(c.Manner);
        p.Voice = Value(c.Voice);
    }
}
