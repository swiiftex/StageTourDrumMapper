using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using StageTourDrumMapper.Controller;
using StageTourDrumMapper.Core;
using StageTourDrumMapper.Midi;
using StageTourDrumMapper.Ui;

namespace StageTourDrumMapper;

public partial class MainWindow : Window
{
    const string AppTitle = "Stage Tour Drum Mapper";
    static readonly Brush Green = new SolidColorBrush(Color.FromRgb(0x3D, 0xBE, 0x6B));
    static readonly Brush Red = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
    static readonly Brush Grey = new SolidColorBrush(Color.FromRgb(0x6B, 0x72, 0x80));

    readonly ProfileStore _store = new(ProfileStore.DefaultRoot);
    readonly MainViewModel _vm;
    readonly MappingEngine _engine;
    readonly FeedOutput _output = new();
    readonly KitInput _input = new();
    readonly VirtualPort _port = new();
    readonly MidiRouter _router;
    readonly VirtualController _gamePad = new();
    readonly KeyboardButtons _keys = new();
    bool? _controllerSetting; // the setting last applied, so a failed start isn't retried on every edit
    readonly DispatcherTimer _saveTimer;
    readonly DispatcherTimer _deviceTimer;
    bool _suppressProfileEvents, _suppressKitEvents, _cleanedUp;

    // Learn / "Setup all" state
    PadId? _learnPad;
    int _setupIndex = -1;
    long _learnCooldownUntil;

    public MainWindow()
    {
        InitializeComponent();

        var profile = LoadInitialProfile();
        _vm = new MainViewModel(profile);
        DataContext = _vm;

        _engine = new MappingEngine(profile);
        WarmUp(profile);
        _router = new MidiRouter(_engine, _output);
        _router.Processed += r => Dispatcher.BeginInvoke(() => OnProcessed(r));
        _input.ShortMessage += _router.Post;
        _vm.Changed += OnProfileChanged;
        _keys.Changed += b => _gamePad.SetKeys(b);

        Kit.Build(_vm.Pads);
        Kit.PadClicked += OnPadClicked;
        Kit.BackgroundClicked += () => { if (_setupIndex < 0) CancelLearn(); };

        _saveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _saveTimer.Tick += (_, _) => { _saveTimer.Stop(); SaveNow(); };
        _deviceTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _deviceTimer.Tick += (_, _) => { RefreshKitDevices(); ShowControllerStatus(); };

        RefreshProfileList();
        RefreshKitDevices();
        Select(_vm.Pad(PadId.Snare));

        Loaded += async (_, _) => { ApplyController(); await StartPortAsync(); _deviceTimer.Start(); };
        Closing += (_, _) => Cleanup();
        PreviewKeyDown += (_, e) => { if (e.Key == Key.Escape) { CancelLearn(); e.Handled = true; } };
        Application.Current.Exit += (_, _) => Cleanup(); // also covers Windows signing out / shutting down
    }

    // ---------------------------------------------------------------- profiles

    Profile LoadInitialProfile()
    {
        Profile? p = null;
        var last = _store.LastProfile;
        if (last != null) p = _store.Load(last);
        if (p == null)
        {
            var names = _store.ListNames();
            if (names.Count > 0) p = _store.Load(names[0]);
        }
        if (p == null)
        {
            p = Profile.CreateDefault("My Kit");
            _store.Save(p);
        }
        _store.LastProfile = p.Name;
        return p;
    }

    /// <summary>Runs the hit path once on a throwaway engine so the first real hit isn't slowed by JIT compilation.</summary>
    static void WarmUp(Profile profile)
    {
        var copy = profile.Clone();
        copy.Pad(PadId.Snare).Mappings.Add(new Mapping { InputNote = 38, Threshold = 1 });
        var engine = new MappingEngine(copy);
        foreach (uint msg in new uint[] { 0x642699, 0x0A2699, 0x002699, 0x002689, 0x5004B9 })
        {
            var r = engine.Process(msg, 0);
            foreach (var o in r.Outputs) { _ = o.NoteOnMessage; _ = o.NoteOffMessage; }
        }
    }

    void OnProfileChanged()
    {
        _engine.Update(_vm.Profile);
        ApplyController();
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    void SaveNow()
    {
        try { _store.Save(_vm.Profile); }
        catch (IOException ex) { Title = $"{AppTitle} — couldn't save: {ex.Message}"; }
    }

    void RefreshProfileList()
    {
        _suppressProfileEvents = true;
        ProfileCombo.ItemsSource = _store.ListNames();
        ProfileCombo.SelectedItem = _vm.Profile.Name;
        _suppressProfileEvents = false;
    }

    void SwitchTo(Profile p)
    {
        CancelLearn();
        _saveTimer.Stop();
        _vm.Load(p);
        _engine.Update(p);
        ApplyController();
        _store.LastProfile = p.Name;
        RefreshProfileList();
        RefreshKitDevices();
        if (_vm.SelectedPad != null) Select(_vm.SelectedPad);
    }

    void ProfileCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressProfileEvents || ProfileCombo.SelectedItem is not string name || name == _vm.Profile.Name) return;
        _saveTimer.Stop();
        SaveNow();
        var p = _store.Load(name);
        if (p == null)
        {
            MessageBox.Show(this, $"The profile “{name}” couldn't be read.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
            RefreshProfileList();
            return;
        }
        SwitchTo(p);
    }

    void ProfileMenuButton_Click(object sender, RoutedEventArgs e)
    {
        var menu = ProfileMenuButton.ContextMenu!;
        menu.PlacementTarget = ProfileMenuButton;
        menu.IsOpen = true;
    }

    void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = TextPrompt.Show(this, "New profile", "Name for the new profile:", "New Kit");
        if (name == null) return;
        _saveTimer.Stop();
        SaveNow();
        var p = Profile.CreateDefault(_store.UniqueName(name));
        p.InputDeviceName = _vm.Profile.InputDeviceName;
        _store.Save(p);
        SwitchTo(p);
    }

    void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        _saveTimer.Stop();
        SaveNow();
        var copy = _vm.Profile.Clone();
        copy.Name = _store.UniqueName(copy.Name + " copy");
        _store.Save(copy);
        SwitchTo(copy);
    }

    void RenameProfile_Click(object sender, RoutedEventArgs e)
    {
        var old = _vm.Profile.Name;
        var name = TextPrompt.Show(this, "Rename profile", "New name:", old);
        if (name == null || name == old) return;
        if (!string.Equals(name, old, StringComparison.OrdinalIgnoreCase) && _store.ListNames().Contains(name, StringComparer.OrdinalIgnoreCase))
        {
            MessageBox.Show(this, $"There's already a profile called “{name}”.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        _saveTimer.Stop();
        SaveNow();
        _store.Rename(old, name);
        _vm.Profile.Name = name;
        _store.LastProfile = name;
        RefreshProfileList();
    }

    void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        var name = _vm.Profile.Name;
        if (MessageBox.Show(this, $"Delete the profile “{name}”? This can't be undone.", AppTitle, MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
            return;
        _saveTimer.Stop();
        _store.Delete(name);
        var names = _store.ListNames();
        Profile? next = names.Count > 0 ? _store.Load(names[0]) : null;
        if (next == null)
        {
            next = Profile.CreateDefault("My Kit");
            next.InputDeviceName = _vm.Profile.InputDeviceName;
            _store.Save(next);
        }
        SwitchTo(next);
    }

    void ImportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Drum mapper profile (*.json)|*.json", Title = "Import profile" };
        if (dlg.ShowDialog(this) != true) return;
        try
        {
            _saveTimer.Stop();
            SaveNow();
            SwitchTo(_store.Import(dlg.FileName));
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or System.Text.Json.JsonException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "That file couldn't be imported: " + ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void ExportProfile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog { Filter = "Drum mapper profile (*.json)|*.json", FileName = _vm.Profile.Name + ".json", Title = "Export profile" };
        if (dlg.ShowDialog(this) != true) return;
        try { _store.Export(_vm.Profile, dlg.FileName); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show(this, "Couldn't export: " + ex.Message, AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    void OpenProfilesFolder_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{_store.ProfilesDirectory}\"") { UseShellExecute = true });

    // ---------------------------------------------------------------- virtual port

    async Task StartPortAsync()
    {
        PortDot.Fill = Grey;
        PortText.Text = "Starting virtual kit…";
        RetryButton.Visibility = Visibility.Collapsed;

        var status = await Task.Run(() =>
        {
            var s = _port.Start();
            if (s == PortStatus.Ready && !VirtualPort.WaitForWinMmPorts(TimeSpan.FromSeconds(3))) return PortStatus.Failed;
            return s;
        });

        if (status == PortStatus.Ready && _output.Open(VirtualPort.FeedName))
        {
            PortDot.Fill = Green;
            PortText.Text = $"Virtual kit “{VirtualPort.GameName}” is ready" + (_port.ReusedLeftover ? " (reconnected)" : "");
            PortText.ToolTip = $"Select “{VirtualPort.GameName}” as the MIDI input in Stage Tour. Ignore “{VirtualPort.FeedName}”.";
            return;
        }

        PortDot.Fill = Red;
        PortText.Text = _port.Error ?? "The virtual kit port couldn't be opened.";
        PortText.ToolTip = PortText.Text;
        RetryButton.Visibility = Visibility.Visible;
    }

    async void RetryButton_Click(object sender, RoutedEventArgs e)
    {
        _output.Close();
        _port.Stop();
        await StartPortAsync();
    }

    // ---------------------------------------------------------------- virtual controller

    /// <summary>Connects or removes the virtual controller and the keyboard buttons to match the profile.</summary>
    void ApplyController()
    {
        if (_cleanedUp) return;
        var p = _vm.Profile;
        bool changed = _controllerSetting != p.ControllerOutput;
        _controllerSetting = p.ControllerOutput;

        if (p.ControllerOutput)
        {
            if (!_gamePad.IsConnected && changed) _gamePad.Start();
        }
        else if (_gamePad.IsConnected || changed)
        {
            _router.GamePad = null;
            _gamePad.Stop();
        }
        _router.GamePad = _gamePad.IsConnected ? _gamePad : null;

        bool keys = p.ControllerOutput && p.KeyboardButtons && _gamePad.IsConnected;
        if (keys && !_keys.IsRunning) _keys.Start();
        else if (!keys && _keys.IsRunning) _keys.Stop();
        ShowControllerStatus();
    }

    void ShowControllerStatus()
    {
        var p = _vm.Profile;
        DriverButton.Visibility = Visibility.Collapsed;
        if (!p.ControllerOutput)
        {
            ControllerDot.Fill = Grey;
            ControllerText.Text = "";
            ControllerText.ToolTip = null;
            return;
        }
        if (_gamePad.IsConnected)
        {
            bool keysFailed = p.KeyboardButtons && !_keys.IsRunning;
            ControllerDot.Fill = keysFailed ? Red : Green;
            ControllerText.Text = keysFailed ? "connected, but the keyboard buttons couldn't start" : "connected";
            ControllerText.ToolTip = "In the game, set this controller to play the drums (in RB2Recomp: the launcher's Controls tab, Instrument: Drums).";
            return;
        }
        ControllerDot.Fill = Red;
        ControllerText.Text = _gamePad.Error ?? "not connected";
        ControllerText.ToolTip = ControllerText.Text + "  Untick and tick the box to try again.";
        if (_gamePad.DriverMissing) DriverButton.Visibility = Visibility.Visible;
    }

    void DriverButton_Click(object sender, RoutedEventArgs e) =>
        Process.Start(new ProcessStartInfo(VirtualController.DriverUrl) { UseShellExecute = true });

    // ---------------------------------------------------------------- kit input

    void RefreshKitDevices()
    {
        var names = WinMm.InputNames().Where(n => n.Length > 0 && !VirtualPort.IsOwnPort(n)).Distinct().ToList();

        var desired = _vm.Profile.InputDeviceName;
        if (desired == null && names.Count == 1)
        {
            desired = names[0];
            _vm.Profile.InputDeviceName = desired;
            OnProfileChanged();
        }

        if (_cleanedUp) return;
        if (_input.OpenDevice != null && (!names.Contains(_input.OpenDevice) || _input.IsBroken)) _input.Close(); // unplugged or replugged
        bool openFailed = false;
        if (desired != null && names.Contains(desired) && _input.OpenDevice != desired)
            openFailed = !_input.Open(desired);

        _suppressKitEvents = true;
        var current = KitCombo.ItemsSource as List<string>;
        if (current == null || !current.SequenceEqual(names)) KitCombo.ItemsSource = names;
        KitCombo.SelectedItem = desired != null && names.Contains(desired) ? desired : null;
        _suppressKitEvents = false;

        if (_input.OpenDevice != null) { KitStatusText.Text = "● connected"; KitStatusText.Foreground = Green; }
        else if (openFailed) { KitStatusText.Text = "couldn't open (in use by another app?)"; KitStatusText.Foreground = Red; }
        else if (desired != null) { KitStatusText.Text = "not connected"; KitStatusText.Foreground = Red; }
        else if (names.Count == 0) { KitStatusText.Text = "no MIDI kit found: plug it in"; KitStatusText.Foreground = Red; }
        else { KitStatusText.Text = "pick your kit"; KitStatusText.Foreground = (Brush)FindResource("Muted"); }
    }

    void KitCombo_DropDownOpened(object? sender, EventArgs e) => RefreshKitDevices();

    void KitCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (_suppressKitEvents || KitCombo.SelectedItem is not string name || name == _vm.Profile.InputDeviceName) return;
        _vm.Profile.InputDeviceName = name;
        OnProfileChanged();
        _input.Close();
        RefreshKitDevices();
    }

    // ---------------------------------------------------------------- hits

    void OnProcessed(ProcessResult r)
    {
        foreach (var o in r.Outputs) Kit.Flash(o.Pad, o.Velocity);

        foreach (var pad in _vm.Pads)
        foreach (var m in pad.Mappings)
        {
            if (!m.Matches(r.Note, r.Channel)) continue;
            m.LastVelocity = r.Velocity;
            m.LastPassed = r.Velocity >= m.Threshold;
        }

        string hit = $"{GmDrums.Label(r.Note)}  v{r.Velocity}";
        if (r.Outputs.Count > 0)
            _vm.AddMonitor($"{hit} → {string.Join(", ", r.Outputs.Select(o => PadInfo.DisplayName(o.Pad)))}", "sent");
        else if (r.Results.Any(x => x.Outcome == MappingOutcome.Merged))
            _vm.AddMonitor($"{hit} merged into {PadInfo.DisplayName(r.Results.First(x => x.Outcome == MappingOutcome.Merged).Pad)}", "merged");
        else if (r.Results.Any(x => x.Outcome == MappingOutcome.BelowThreshold))
            _vm.AddMonitor($"{hit} too soft for {PadInfo.DisplayName(r.Results.First().Pad)}", "below");
        else
            _vm.AddMonitor(r.PassThrough ? $"{hit} passed through" : $"{hit} not mapped", "other");
    }

    // ---------------------------------------------------------------- pads, learn, setup all

    void Select(PadViewModel pad)
    {
        _vm.SelectedPad = pad;
        Kit.SetSelected(pad.Id);
    }

    void OnPadClicked(PadId id)
    {
        Keyboard.ClearFocus();
        if (_setupIndex >= 0)
        {
            _setupIndex = Array.IndexOf(PadInfo.SetupOrder, id);
            ArmSetupStep();
            return;
        }
        if (_learnPad == id)
        {
            CancelLearn();
            return;
        }
        Select(_vm.Pad(id));
        StartLearn(id);
    }

    void StartLearn(PadId id)
    {
        _learnPad = id;
        Kit.SetLearning(id);
        _router.LearnHandler = OnLearnHit;
        ShowBanner($"Hit a drum on your kit to map it to {PadInfo.DisplayName(id)}…   (Esc to cancel)", back: false, skip: false, doneText: "Cancel");
    }

    void OnLearnHit(int note, int channel, int velocity) => Dispatcher.BeginInvoke(() => OnLearned(note, channel, velocity));

    void OnLearned(int note, int channel, int velocity)
    {
        if (_learnPad is not PadId id) return;
        long now = MidiClock.NowMs;
        if (now < _learnCooldownUntil) return; // e.g. the rim note of the same rimshot
        _learnCooldownUntil = now + 300;

        var pad = _vm.Pad(id);
        var m = pad.AddMapping(note, channel);
        m.LastVelocity = velocity;
        m.LastPassed = velocity >= m.Threshold;
        Kit.Flash(id, velocity);
        _vm.AddMonitor($"{GmDrums.Label(note)} → {pad.Name} (learned)", "learn");

        if (_setupIndex >= 0)
        {
            _setupIndex++;
            ArmSetupStep();
        }
        else CancelLearn();
    }

    void CancelLearn()
    {
        _learnPad = null;
        _setupIndex = -1;
        _router.LearnHandler = null;
        Kit.SetLearning(null);
        Banner.Visibility = Visibility.Collapsed;
    }

    void SetupAllButton_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Pads.Any(p => p.Mappings.Count > 0))
        {
            var answer = MessageBox.Show(this,
                "Clear the current mappings first?\n\nYes: start from scratch.\nNo: keep them and add to them.",
                "Setup all pads", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
            if (answer == MessageBoxResult.Cancel) return;
            if (answer == MessageBoxResult.Yes)
            {
                foreach (var p in _vm.Pads) p.ClearMappings();
                _vm.OnModelChanged();
            }
        }
        _setupIndex = 0;
        ArmSetupStep();
    }

    void ArmSetupStep()
    {
        var order = PadInfo.SetupOrder;
        if (_setupIndex < 0) _setupIndex = 0;
        if (_setupIndex >= order.Length)
        {
            CancelLearn();
            ShowBanner("All pads set up. Play a little and watch the meters, then raise any threshold that picks up ghost hits.", back: false, skip: false, doneText: "Close");
            return;
        }
        var id = order[_setupIndex];
        Select(_vm.Pad(id));
        _learnPad = id;
        Kit.SetLearning(id);
        _router.LearnHandler = OnLearnHit;
        ShowBanner($"Setup {_setupIndex + 1} of {order.Length}: hit your {PadInfo.DisplayName(id)}   (Stage Tour {PadInfo.GameLane(id)})",
            back: _setupIndex > 0, skip: true, doneText: "Stop");
    }

    void ShowBanner(string text, bool back, bool skip, string doneText)
    {
        BannerText.Text = text;
        BannerBack.Visibility = back ? Visibility.Visible : Visibility.Collapsed;
        BannerSkip.Visibility = skip ? Visibility.Visible : Visibility.Collapsed;
        BannerDone.Content = doneText;
        Banner.Visibility = Visibility.Visible;
    }

    void BannerBack_Click(object sender, RoutedEventArgs e) { _setupIndex = Math.Max(0, _setupIndex - 1); ArmSetupStep(); }
    void BannerSkip_Click(object sender, RoutedEventArgs e) { _setupIndex++; ArmSetupStep(); }
    void BannerDone_Click(object sender, RoutedEventArgs e) => CancelLearn();

    void LearnButton_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedPad is { } pad) { _setupIndex = -1; StartLearn(pad.Id); }
    }

    void AddManualButton_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedPad is not { } pad) return;
        var text = TextPrompt.Show(this, "Add kit note", $"Kit note number (0-127) to map to {pad.Name}:", "");
        if (text == null) return;
        if (!int.TryParse(text, out int note) || note is < 0 or > 127)
        {
            MessageBox.Show(this, "Enter a whole number from 0 to 127.", AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            return;
        }
        pad.AddMapping(note, 0);
    }

    void RemoveMapping_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is not MappingViewModel m) return;
        var pad = _vm.Pads.FirstOrDefault(p => p.Mappings.Contains(m));
        pad?.RemoveMapping(m);
    }

    // ---------------------------------------------------------------- shutdown

    void Cleanup()
    {
        if (_cleanedUp) return;
        _cleanedUp = true;
        _deviceTimer.Stop();
        if (_saveTimer.IsEnabled) { _saveTimer.Stop(); SaveNow(); }
        _input.ShortMessage -= _router.Post;
        _input.Dispose();   // stop new hits
        _keys.Dispose();    // stop the keyboard buttons
        _router.Dispose();  // flush pending note-offs, release controller buttons
        _gamePad.Dispose(); // remove the virtual controller
        _output.Dispose();
        _port.Dispose();    // remove the virtual kit
    }
}
