using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Threading;
using Dispatch.Core.Brain;
using Dispatch.Core.Demo;
using Dispatch.Core.Events;
using Dispatch.Core.Memory;
using Dispatch.Core.Session;
using Dispatch.Core.Settings;
using Dispatch.Core.Tablet;
using Dispatch.Core.Telemetry;
using Dispatch.Input;

namespace Dispatch.Ui;

public enum PttState { Idle, Talking, Speaking }

/// <summary>Everything the window shows apart from the radio log.</summary>
public sealed record ViewState(TelemetrySnapshot Snap, string Units, string Connection, bool Connected, bool Unreachable,
    PttState Ptt, string HoldText, string? Problem, decimal CostUsd);

/// <summary>
/// Layout B: top line (driver, dispatcher, connection, Settings), load card on the left (CB radio picture at its foot),
/// radio log on the right (newest line at the top),
/// push-to-talk strip at the bottom. Owns the session graph (<see cref="SessionHost"/>) and the one <see cref="RawWheelInput"/>.
/// </summary>
public sealed class MainWindow : Window
{
    public const string AppTitle = "TS Dispatch";
    const int MaxLogEntries = 400;
    static readonly TimeSpan ErrorShownFor = TimeSpan.FromMinutes(2);

    AppSettings _settings;
    readonly bool _live, _demo;
    readonly EventKind? _inject;
    SharedParts? _shared;
    readonly HostSlot<SessionHost> _hosts = new();
    SessionHost? Host => _hosts.Current;
    string? _applyProblem;
    string? _error;                     // an unexpected error caught by the global handlers
    DateTime _errorAt;
    RawWheelInput? _input;
    DispatcherTimer? _tick;
    bool _closed;
    UpdateInfo? _update;

    // ---- tablet mirror ----
    TabletServer? _tablet;
    readonly List<TabletLine> _tabletLog = new();
    ViewState? _lastView;
    string? _tabletJson;
    long _tabletSeq;

    // ---- UI ----
    readonly Border _root;
    readonly TextBlock _title = Theme.Label("", 15);
    readonly TextBlock _with = Theme.Label("", 13, Theme.Dim);
    readonly Ellipse _connDot = Dot(9);
    readonly TextBlock _conn = Theme.Label("", 13);
    readonly TextBlock _updateNote = Theme.Label("", 12, Theme.Amber);
    readonly Button _settingsButton = Theme.Button("Settings", 12);

    readonly StackPanel _loadDetails = new();
    readonly TextBlock _noLoad = Theme.Label("No load", 16, Theme.Dim);
    readonly TextBlock _cargo = Theme.Label("", 17, Theme.Text, bold: true);
    readonly TextBlock _massPay = Theme.Label("", 13, Theme.Dim);
    readonly TextBlock _from = Theme.Label("", 14);
    readonly TextBlock _to = Theme.Label("", 14);
    readonly Grid _bar = new() { Height = 8, Margin = new Thickness(0, 10, 0, 0) };
    readonly ColumnDefinition _barDone = new(), _barLeft = new();
    readonly TextBlock _distance = Theme.Label("", 13);
    readonly TextBlock _due = Theme.Label("", 13);

    readonly StackPanel _log = new();
    readonly ScrollViewer _logScroll;
    bool _followNewest = true;          // the view stays on the newest line (the top) until the user scrolls down
    readonly Image _cbRadio = new() { Stretch = Stretch.Uniform, HorizontalAlignment = HorizontalAlignment.Center };
    readonly Ellipse _cbLight = Dot(11);
    readonly TextBlock _cbState = Theme.Label("", 12);
    readonly StackPanel _cbPanel = new();
    static readonly System.Windows.Media.Effects.DropShadowEffect CbGlow =
        new() { Color = ((SolidColorBrush)Theme.Green).Color, BlurRadius = 8, ShadowDepth = 0, Opacity = 0.9 };

    readonly Ellipse _pttDot = Dot(12);
    readonly TextBlock _hold = Theme.Label("", 13);
    readonly TextBlock _problem = Theme.Label("", 12, Theme.Amber);
    readonly TextBlock _cost = Theme.Label("", 12, Theme.Dim);

    /// <param name="live">false for --snapshot: no session, no audio, no network, no wheel.</param>
    public MainWindow(AppSettings settings, bool live, bool demo, EventKind? inject)
    {
        _settings = settings;
        _live = live;
        _demo = demo;
        _inject = inject;

        Title = AppTitle + (demo ? " (demo)" : "");
        try { Icon = BitmapFrame.Create(new Uri("pack://application:,,,/Assets/TSDispatch.ico")); } catch (Exception) { }
        Background = Theme.Background;
        FontFamily = Theme.Font;
        MinWidth = 700;
        MinHeight = 360;
        Width = Math.Max(MinWidth, Finite(settings.Width, 900));
        Height = Math.Max(MinHeight, Finite(settings.Height, 420));
        Place();

        _logScroll = new ScrollViewer
        {
            Content = _log, VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false,
        };
        _logScroll.ScrollChanged += OnLogScroll;
        _root = BuildUi();

        if (!live) return;
        Content = _root;
        SourceInitialized += (_, _) => { Theme.DarkTitleBar(this); Start(); };
        Closing += (_, _) => RememberBounds();
        Closed += (_, _) => Shutdown();
    }

    static double Finite(double v, double fallback) => double.IsFinite(v) && v > 0 ? v : fallback;

    void Place()
    {
        double l = _settings.Left, t = _settings.Top;
        bool visible = double.IsFinite(l) && double.IsFinite(t)
            && l + 100 > SystemParameters.VirtualScreenLeft && t + 40 > SystemParameters.VirtualScreenTop
            && l + 100 < SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth
            && t + 40 < SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight;
        if (visible) { WindowStartupLocation = WindowStartupLocation.Manual; Left = l; Top = t; }
        else WindowStartupLocation = WindowStartupLocation.CenterScreen;
    }

    static Ellipse Dot(double size) => new()
    {
        Width = size, Height = size, Fill = Theme.Off, VerticalAlignment = VerticalAlignment.Center,
    };

    // ------------------------------------------------------------------ layout

    Border BuildUi()
    {
        // Top line
        var top = new Grid { Margin = new Thickness(0, 0, 0, 10) };
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        top.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _title.VerticalAlignment = VerticalAlignment.Center;
        _with.VerticalAlignment = VerticalAlignment.Center;
        _with.Margin = new Thickness(14, 1, 12, 0);
        Grid.SetColumn(_with, 1);
        var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        _updateNote.Cursor = System.Windows.Input.Cursors.Hand;
        _updateNote.Margin = new Thickness(0, 0, 14, 0);
        _updateNote.VerticalAlignment = VerticalAlignment.Center;
        _updateNote.Visibility = Visibility.Collapsed;
        _updateNote.MouseLeftButtonUp += (_, _) => { if (_update != null) OpenPage(_update.PageUrl); };
        _connDot.Margin = new Thickness(0, 1, 7, 0);
        _conn.VerticalAlignment = VerticalAlignment.Center;
        _settingsButton.Margin = new Thickness(14, 0, 0, 0);
        _settingsButton.Click += (_, _) => OpenSettings();
        right.Children.Add(_updateNote);
        right.Children.Add(_connDot);
        right.Children.Add(_conn);
        right.Children.Add(_settingsButton);
        Grid.SetColumn(right, 2);
        top.Children.Add(_title);
        top.Children.Add(_with);
        top.Children.Add(right);
        DockPanel.SetDock(top, Dock.Top);

        // Bottom strip
        var strip = new Grid { Margin = new Thickness(0, 10, 0, 0) };
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        strip.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        _pttDot.Margin = new Thickness(2, 0, 9, 0);
        _hold.VerticalAlignment = VerticalAlignment.Center;
        _problem.VerticalAlignment = VerticalAlignment.Center;
        _problem.Margin = new Thickness(16, 1, 12, 0);
        _cost.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(_hold, 1);
        Grid.SetColumn(_problem, 2);
        Grid.SetColumn(_cost, 3);
        strip.Children.Add(_pttDot);
        strip.Children.Add(_hold);
        strip.Children.Add(_problem);
        strip.Children.Add(_cost);
        DockPanel.SetDock(strip, Dock.Bottom);

        // Load card
        var cardHeader = Theme.Label("CURRENT LOAD", 11, Theme.Amber, bold: true);
        cardHeader.Margin = new Thickness(0, 0, 0, 8);
        _massPay.Margin = new Thickness(0, 2, 0, 8);
        var arrow = Theme.Label("↓", 13, Theme.Faint);
        arrow.Margin = new Thickness(2, 1, 0, 1);
        _bar.ColumnDefinitions.Add(_barDone);
        _bar.ColumnDefinitions.Add(_barLeft);
        var track = new Border { Background = Theme.BarTrack, CornerRadius = new CornerRadius(4) };
        Grid.SetColumnSpan(track, 2);
        var done = new Border { Background = Theme.Amber, CornerRadius = new CornerRadius(4) };
        _bar.Children.Add(track);
        _bar.Children.Add(done);
        _distance.Margin = new Thickness(0, 6, 0, 0);
        _due.Margin = new Thickness(0, 2, 0, 0);
        foreach (var e in new UIElement[] { _cargo, _massPay, _from, arrow, _to, _bar, _distance, _due }) _loadDetails.Children.Add(e);
        _noLoad.Margin = new Thickness(0, 6, 0, 0);
        try { _cbRadio.Source = new BitmapImage(new Uri("pack://application:,,,/Assets/cb-radio.png")); } catch (Exception) { }
        // the radio picture takes only the room the load leaves (shrinking, or gone, in a short window); the light always shows
        _cbRadio.Margin = new Thickness(0, 8, 0, 0);
        _cbRadio.MaxHeight = 105;
        _cbRadio.MaxWidth = 150;
        _cbRadio.VerticalAlignment = VerticalAlignment.Bottom;
        RenderOptions.SetBitmapScalingMode(_cbRadio, BitmapScalingMode.HighQuality);
        // the CB chatter indicator: a lit green light when the chatter is on in Settings, a dark one when it is off
        _cbLight.Margin = new Thickness(0, 1, 7, 0);
        _cbState.VerticalAlignment = VerticalAlignment.Center;
        _cbPanel.Orientation = Orientation.Horizontal;
        _cbPanel.HorizontalAlignment = HorizontalAlignment.Center;
        _cbPanel.Margin = new Thickness(0, 6, 0, 0);
        _cbPanel.Children.Add(_cbLight);
        _cbPanel.Children.Add(_cbState);
        var load = new StackPanel();
        load.Children.Add(cardHeader);
        load.Children.Add(_noLoad);
        load.Children.Add(_loadDetails);
        var cardBody = new Grid();
        cardBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        cardBody.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        cardBody.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        Grid.SetRow(_cbRadio, 1);
        Grid.SetRow(_cbPanel, 2);
        cardBody.Children.Add(load);
        cardBody.Children.Add(_cbRadio);
        cardBody.Children.Add(_cbPanel);
        var card = new Border
        {
            Width = 240, Background = Theme.Panel, BorderBrush = Theme.Border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 12, 14, 12), Child = cardBody,
            VerticalAlignment = VerticalAlignment.Stretch,
        };

        // Radio log
        var radioHeader = Theme.Label("RADIO", 11, Theme.Amber, bold: true);
        radioHeader.Margin = new Thickness(0, 0, 0, 6);
        DockPanel.SetDock(radioHeader, Dock.Top);
        var radioDock = new DockPanel();
        radioDock.Children.Add(radioHeader);
        radioDock.Children.Add(_logScroll);
        var radio = new Border
        {
            Background = Theme.Panel, BorderBrush = Theme.Border, BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 12, 6, 10), Child = radioDock,
            Margin = new Thickness(12, 0, 0, 0),
        };

        var middle = new Grid();
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        middle.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        Grid.SetColumn(radio, 1);
        middle.Children.Add(card);
        middle.Children.Add(radio);

        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(top);
        dock.Children.Add(strip);
        dock.Children.Add(middle);
        TextOptions.SetTextFormattingMode(dock, TextFormattingMode.Display);
        return new Border { Background = Theme.Background, Padding = new Thickness(14, 12, 14, 10), Child = dock };
    }

    // ------------------------------------------------------------------ rendering

    public void Render(ViewState v)
    {
        var persona = Persona.For(_settings, v.Snap.Game);
        var driver = (_settings.DriverName ?? "").Trim();
        _title.Inlines.Clear();
        _title.Inlines.Add(new Run("DISPATCH") { Foreground = Theme.Amber, FontWeight = FontWeights.Bold });
        if (driver.Length > 0) _title.Inlines.Add(new Run(" · " + driver) { Foreground = Theme.Text, FontWeight = FontWeights.SemiBold });
        _with.Text = "with " + persona.Name + (persona.Region.Length > 0 ? ", " + persona.Region : "");
        _with.ToolTip = _with.Text;

        _conn.Text = v.Connection;
        _connDot.Fill = v.Connected ? Theme.Green : v.Unreachable ? Theme.Red : Theme.Off;

        RenderLoad(v.Snap, v.Units);
        bool cb = _settings.CbEnabled;
        _cbRadio.Opacity = cb ? 1.0 : 0.45;
        _cbLight.Fill = cb ? Theme.Green : Theme.Off;
        _cbLight.Effect = cb ? CbGlow : null;
        _cbState.Text = cb ? "CB chatter on" : "CB chatter off";
        _cbState.Foreground = cb ? Theme.Text : Theme.Dim;
        _cbPanel.ToolTip = _cbRadio.ToolTip = cb ? "CB chatter is on" : "CB chatter is off (turn it on in Settings)";

        _pttDot.Fill = v.Ptt switch { PttState.Talking => Theme.Green, PttState.Speaking => Theme.Amber, _ => Theme.Off };
        _hold.Text = v.HoldText;
        _problem.Text = v.Problem ?? "";
        _problem.ToolTip = v.Problem;
        _cost.Text = "AI today ≈ $" + v.CostUsd.ToString("0.00", CultureInfo.InvariantCulture);

        _updateNote.Visibility = _update != null ? Visibility.Visible : Visibility.Collapsed;
        if (_update != null)
        {
            _updateNote.Text = "Update " + _update.Latest.ToString(3) + " available";
            _updateNote.ToolTip = "Open the release page on GitHub (nothing is downloaded automatically)";
        }
    }

    void RenderLoad(TelemetrySnapshot s, string units)
    {
        var j = s.Job;
        var card = LoadCard.From(s, units);
        _noLoad.Visibility = card == null ? Visibility.Visible : Visibility.Collapsed;
        _loadDetails.Visibility = card == null ? Visibility.Collapsed : Visibility.Visible;
        if (card == null || j == null) return;

        _cargo.Text = card.Cargo;
        _cargo.ToolTip = _cargo.Text;
        _massPay.Text = card.MassPay;
        _from.Text = card.FromCity;
        _from.ToolTip = string.IsNullOrWhiteSpace(j.FromCompany) ? null : j.FromCompany;
        _to.Text = card.To;
        _to.ToolTip = string.IsNullOrWhiteSpace(j.ToCompany) ? null : j.ToCompany;

        if (card.Progress is double p)
        {
            _barDone.Width = new GridLength(p, GridUnitType.Star);
            _barLeft.Width = new GridLength(1 - p, GridUnitType.Star);
            _bar.Children[1].Visibility = p > 0 ? Visibility.Visible : Visibility.Collapsed;
            _bar.Visibility = Visibility.Visible;
        }
        else _bar.Visibility = Visibility.Collapsed;

        if (card.DistanceLeft.Length > 0)
        {
            _distance.Text = card.DistanceLeft;
            _distance.Visibility = Visibility.Visible;
        }
        else _distance.Visibility = Visibility.Collapsed;

        _due.Inlines.Clear();
        if (card.Due.Length > 0)
        {
            _due.Inlines.Add(new Run(card.Due) { Foreground = Theme.Dim });
            if (card.DueState.Length > 0)
            {
                var brush = card.DueState switch { "late" => Theme.Red, "tight" => Theme.Amber, _ => Theme.Text };
                _due.Inlines.Add(new Run(" · ") { Foreground = Theme.Dim });
                _due.Inlines.Add(new Run(card.DueState) { Foreground = brush, FontWeight = FontWeights.SemiBold });
            }
            _due.Visibility = Visibility.Visible;
        }
        else _due.Visibility = Visibility.Collapsed;
    }

    public static string Mass(float kg, string units) => LoadCard.Mass(kg, units);

    public static string Distance(float km, string units) => LoadCard.Distance(km, units);

    public static string Clock(float gameMin) => LoadCard.Clock(gameMin);

    // ------------------------------------------------------------------ radio log

    void AddLine(RadioLine l)
    {
        var text = l.Text;
        string cbHandle = "CB";
        if (l.Speaker == "cb")
        {
            int i = text.IndexOf(": ", StringComparison.Ordinal);
            if (i > 0) { cbHandle = text[..i]; text = text[(i + 2)..]; }
        }
        var (name, brush, textBrush) = l.Speaker switch
        {
            "driver" => ("You", Theme.Green, Theme.Text),
            "cb-driver" => ("You (CB)", Theme.Green, Theme.Text),
            "cb" => (cbHandle, Theme.Cb, Theme.Dim),
            "chatter" => ("Chatter", Theme.Faint, Theme.Dim),
            _ => (Persona.For(_settings, Host?.Session.Last.Game ?? "").Name, Theme.Amber, Theme.Text),
        };
        var time = l.Time.Kind == DateTimeKind.Local ? l.Time : DateTime.SpecifyKind(l.Time, DateTimeKind.Utc).ToLocalTime();
        var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontFamily = Theme.Font, FontSize = 13, Foreground = textBrush };
        tb.Inlines.Add(new Run(name) { Foreground = brush, FontWeight = FontWeights.SemiBold });
        tb.Inlines.Add(new Run("  " + time.ToString("HH:mm", CultureInfo.InvariantCulture) + "   ") { Foreground = Theme.Faint, FontSize = 11.5 });
        tb.Inlines.Add(new Run(text));
        _log.Children.Insert(0, new Border
        {
            BorderBrush = l.Speaker == "chatter" ? Theme.Border : brush, BorderThickness = new Thickness(3, 0, 0, 0),
            Padding = new Thickness(9, 3, 8, 3), Margin = new Thickness(0, 0, 0, 6), Child = tb,
        });
        while (_log.Children.Count > MaxLogEntries) _log.Children.RemoveAt(_log.Children.Count - 1);

        var who = l.Speaker switch { "driver" or "chatter" or "cb" => l.Speaker, "cb-driver" => "driver", _ => "dispatch" };
        _tabletLog.Add(new TabletLine(time.ToString("HH:mm", CultureInfo.InvariantCulture), who, name, text));
        if (_tabletLog.Count > TabletState.MaxLogLines) _tabletLog.RemoveRange(0, _tabletLog.Count - TabletState.MaxLogLines);
        PublishTablet();
    }

    // ------------------------------------------------------------------ tablet

    /// <summary>The tablet's view of the window (no cost, no key). Pure, so it can be tested.</summary>
    public static TabletState ToTablet(ViewState v, AppSettings s, IReadOnlyList<TabletLine> log, long seq, string version)
    {
        var persona = Persona.For(s, v.Snap.Game);
        var ptt = v.Ptt switch { PttState.Talking => "talking", PttState.Speaking => "speaking", _ => "idle" };
        return new TabletState(version, seq, (s.DriverName ?? "").Trim(), persona.Name, persona.Region, v.Connection, v.Snap.Game,
            LoadCard.From(v.Snap, v.Units), ptt, v.HoldText, v.Problem, log, s.CbEnabled);
    }

    /// <summary>Builds the body with <paramref name="seq"/>; when it differs from <paramref name="lastJson"/> the sequence goes up by one.</summary>
    public static (string Json, long Seq) Stamp(long seq, string? lastJson, Func<long, string> build)
    {
        var json = build(seq);
        if (lastJson != null && json == lastJson) return (json, seq);
        return (build(seq + 1), seq + 1);
    }

    void PublishTablet()
    {
        try
        {
            if (_tablet == null || _lastView == null) return;
            var v = _lastView;
            var log = _tabletLog.ToList();
            (_tabletJson, _tabletSeq) = Stamp(_tabletSeq, _tabletJson,
                seq => ToTablet(v, _settings, log, seq, UpdateCheck.CurrentText).ToJson());
            _tablet.Publish(_tabletJson);
        }
        catch (Exception)
        {
            // the mirror must never break the window
        }
    }

    void StartTablet()
    {
        _tablet?.Dispose();
        _tablet = null;
        if (!_settings.TabletServer) return;
        var t = new TabletServer(_settings.TabletPort);
        t.Start();          // a failure shows in the problem strip and in Settings
        _tablet = t;
        _tabletJson = null;
        PublishTablet();
    }

    /// <summary>New lines go in at the top. At the top, the view stays there; scrolled down to read older lines, the view
    /// moves with them so the new line above does not push the text being read.</summary>
    void OnLogScroll(object sender, ScrollChangedEventArgs e)
    {
        if (e.ExtentHeightChange == 0)
            _followNewest = _logScroll.VerticalOffset <= 4;   // the user scrolled
        else if (_followNewest)
            _logScroll.ScrollToTop();
        else if (e.ExtentHeightChange > 0)
            _logScroll.ScrollToVerticalOffset(_logScroll.VerticalOffset + e.ExtentHeightChange);
    }

    // ------------------------------------------------------------------ live

    /// <summary>Shows an unexpected error (from the global exception handlers) in the strip for a while. UI thread.</summary>
    public void ReportError(Exception ex)
    {
        var inner = ex is AggregateException { InnerException: { } i } ? i : ex;
        _error = "Unexpected error: " + inner.Message;
        _errorAt = DateTime.UtcNow;
        Refresh();
    }

    /// <summary>The log, job history and speech engine; null (with the reason in the strip) when they cannot be made.</summary>
    bool TryCreateShared()
    {
        if (_shared != null) return true;
        try
        {
            _shared = new SharedParts();
            foreach (var l in _shared.Log.Recent(200)) AddLine(l);
            _logScroll.ScrollToTop();
            return true;
        }
        catch (Exception ex)
        {
            _applyProblem = "Could not open the settings folder: " + ex.Message;
            return false;
        }
    }

    void Start()
    {
        TryCreateShared();

        try
        {
            _input = new RawWheelInput(new WindowInteropHelper(this).Handle) { Binding = PttBinding.Parse(_settings.PttBinding) };
            _input.PttChanged += down => Host?.Session.OnPtt(down);
        }
        catch (Exception) { _input = null; }

        try { StartHost(); }
        catch (Exception ex) { _applyProblem = "Could not start: " + ex.Message; }
        StartTablet();
        _tick = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        _tick.Start();
        Refresh();
        StartUpdateChecks();
    }

    void StartHost()
    {
        if (!TryCreateShared()) return;
        var h = new SessionHost(_settings, _shared!, _demo, _inject);
        h.Session.LineAdded += l => Dispatcher.BeginInvoke(() => { if (!_closed) AddLine(l); });
        h.Session.StateChanged += () => Dispatcher.BeginInvoke(() => { if (!_closed) Refresh(); });
        _hosts.Start(h);
    }

    void Refresh()
    {
        if (_closed) return;
        var v = LiveState();
        if (_error != null && DateTime.UtcNow - _errorAt < ErrorShownFor) v = v with { Problem = _error };
        Render(v);
        _lastView = v;
        PublishTablet();
    }

    ViewState LiveState()
    {
        var h = Host;
        var binding = PttBinding.Parse(_settings.PttBinding);
        var hold = binding != null ? $"Hold {binding.Describe()} to call dispatch" : "Set a push-to-talk button in Settings";
        decimal cost = _shared?.Cost.TodayUsd ?? 0m;
        if (h == null || _shared == null)
            return new ViewState(TelemetrySnapshot.Offline, "km", _applyProblem != null ? "Not running" : "Applying settings…",
                false, false, PttState.Idle, hold, _applyProblem, cost);

        var s = h.Session;
        var ptt = s.PttDown ? PttState.Talking : s.Speaking || h.Speaker.Speaking ? PttState.Speaking : PttState.Idle;
        // Speech to text first (its own wording says what to do), then the session's ranking (microphone, then AI).
        var problem = _shared.Transcriber.Problem ?? s.Problem ?? h.Speaker.Problem
            ?? (h.HasKey ? null : DispatcherBrain.NoKeyProblem) ?? _input?.Problem ?? _tablet?.Problem;
        var last = s.Last;
        return new ViewState(last, s.Units, h.ConnectionText, last.Connected, h.ServerUnreachable, ptt, hold, problem, cost);
    }

    void OpenSettings()
    {
        if (!_live || _closed || _hosts.Applying) return;   // one apply at a time
        var dlg = new SettingsWindow(_settings, _input, _tablet?.Problem, Host?.Cb.Problem) { Owner = this };
        if (dlg.ShowDialog() != true || dlg.Result == null || _closed || !_hosts.TryBeginApply()) return;
        _settingsButton.IsEnabled = false;
        _ = ApplySettingsAsync(dlg.Result);
    }

    /// <summary>Saves, then replaces the session graph. Runs between TryBeginApply and EndApply (Settings disabled).</summary>
    async Task ApplySettingsAsync(AppSettings next)
    {
        try { await ApplyCoreAsync(next); }
        catch (Exception ex)
        {
            _applyProblem = "Could not start with the new settings: " + ex.Message;
        }
        finally
        {
            _hosts.EndApply();
            if (!_closed) { _settingsButton.IsEnabled = true; Refresh(); }
        }
    }

    async Task ApplyCoreAsync(AppSettings next)
    {
        RememberBounds();
        next.Left = _settings.Left; next.Top = _settings.Top; next.Width = _settings.Width; next.Height = _settings.Height;
        next.LastUpdateCheckUtc = _settings.LastUpdateCheckUtc;
        try { next.Save(); }
        catch (Exception ex) { MessageBox.Show(this, "The settings could not be saved: " + ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning); }
        bool tabletChanged = _settings.TabletServer != next.TabletServer || _settings.TabletPort != next.TabletPort;
        _settings = next;
        if (tabletChanged || _tablet?.Problem != null) StartTablet();
        if (_input != null) _input.Binding = PttBinding.Parse(next.PttBinding);

        _applyProblem = null;
        var old = _hosts.Retire();
        Refresh();
        if (old != null)
        {
            await old.ShutdownAsync(TimeSpan.FromSeconds(8));
            _hosts.Retired(old);
        }
        if (_closed) return;
        StartHost();
    }

    void RememberBounds()
    {
        if (!_live) return;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, ActualWidth, ActualHeight) : RestoreBounds;
        if (r.IsEmpty || !double.IsFinite(r.Left)) return;
        _settings.Left = r.Left; _settings.Top = r.Top; _settings.Width = r.Width; _settings.Height = r.Height;
        try { _settings.Save(); } catch (Exception) { }
    }

    void Shutdown()
    {
        _closed = true;
        _tick?.Stop();
        try { _input?.Dispose(); } catch (Exception) { }
        try { _tablet?.Dispose(); } catch (Exception) { }
        // The current host and any still retiring from a settings apply.
        var all = _hosts.TakeAll();
        bool finished = true;
        if (all.Count > 0)
        {
            try
            {
                var results = Task.Run(() => Task.WhenAll(all.Select(h => h.ShutdownAsync(TimeSpan.FromSeconds(3))))).GetAwaiter().GetResult();
                finished = results.All(r => r);
            }
            catch (Exception) { finished = false; }
        }
        // A transcription still running natively must not have its engine freed under it; the process is ending anyway.
        if (finished) try { _shared?.Dispose(); } catch (Exception) { }
    }

    // ------------------------------------------------------------------ updates

    void StartUpdateChecks()
    {
        var first = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        first.Tick += async (_, _) => { first.Stop(); await AutoCheckAsync(); };
        first.Start();
        var again = new DispatcherTimer { Interval = TimeSpan.FromHours(6) };
        again.Tick += async (_, _) => await AutoCheckAsync();
        again.Start();
    }

    /// <summary>At most once a day while "Check for updates" is on.</summary>
    async Task AutoCheckAsync()
    {
        if (_closed || !_settings.CheckUpdates) return;
        long now = DateTime.UtcNow.Ticks;
        if (now - _settings.LastUpdateCheckUtc < TimeSpan.FromHours(24).Ticks)
        {
            Refresh();
            return;
        }
        try
        {
            var u = await UpdateCheck.CheckAsync();
            _settings.LastUpdateCheckUtc = now;
            try { _settings.Save(); } catch (Exception) { }
            _update = u;
            Refresh();
        }
        catch (Exception) { /* offline or GitHub busy: try again later */ }
    }

    static void OpenPage(string url)
    {
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); } catch (Exception) { /* no browser */ }
    }

    // ------------------------------------------------------------------ --snapshot

    /// <summary>Renders the window with the demo's driving moment and four sample radio lines to a PNG (no session).</summary>
    public void SaveSnapshot(string path, int width, int height)
    {
        var day = DateTime.Today;
        if (string.IsNullOrWhiteSpace(_settings.DriverName)) _settings.DriverName = "Mark";   // a loaded copy, never saved here
        var driver = _settings.DriverName.Trim();
        // Sample lines say only what the demo's facts say (job, route, on time); chatter is about a fictional driver's own load.
        AddLine(new RadioLine(day.AddHours(14).AddMinutes(32), "dispatch",
            $"{driver}, dispatch. Got you down for heavy machinery to Los Angeles. Call me when you're loaded.", null));
        AddLine(new RadioLine(day.AddHours(14).AddMinutes(33), "driver", "Copy that, hooked up and rolling out of Phoenix now.", null));
        AddLine(new RadioLine(day.AddHours(14).AddMinutes(33), "dispatch",
            $"Good stuff, {driver}. You're showing on time for the drop. Safe trip.", null));
        AddLine(new RadioLine(day.AddHours(14).AddMinutes(41), "chatter",
            "Unit 22, dispatch. Saw your pallets of drywall signed off, nice work. Call in when you want the next one.", null));

        var binding = PttBinding.Parse(_settings.PttBinding) ?? PttBinding.Parse("hid:21:346E:0006:MOZA R12 Base")!;
        var snap = DemoScript.At(DemoScript.DrivingMoment);
        var units = Core.Session.DispatchSession.ResolveUnits(_settings.Units, snap.Game);
        var problem = string.IsNullOrEmpty(_settings.ApiKeyProtected) ? DispatcherBrain.NoKeyProblem : null;
        Render(new ViewState(snap, units, "Connected to ATS", true, false, PttState.Idle,
            $"Hold {binding.Describe()} to call dispatch", problem, 0m));

        _root.Measure(new Size(width, height));
        _root.Arrange(new Rect(0, 0, width, height));
        _root.UpdateLayout();
        _logScroll.ScrollToTop();
        _root.UpdateLayout();

        var rtb = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        rtb.Render(_root);
        var enc = new PngBitmapEncoder();
        enc.Frames.Add(BitmapFrame.Create(rtb));
        var dir = System.IO.Path.GetDirectoryName(System.IO.Path.GetFullPath(path));
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        using var fs = File.Create(path);
        enc.Save(fs);
    }
}
