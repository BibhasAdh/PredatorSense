using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using PredatorSense.App.Services;
using PredatorSense.Core;
using PredatorSense.Core.Hardware;
using PredatorSense.Core.Profiles;

namespace PredatorSense.App;

public partial class MainWindow : Window
{
    private readonly FanService _service;
    private readonly ProfileStore _store;
    private readonly DispatcherTimer _conflictTimer;
    private AppSettings _draft = new();
    private bool _loading;
    private string? _conflict;
    private string? _quickChecked;

    public MainWindow(FanService service, ProfileStore store, bool fake)
    {
        _service = service;
        _store = store;
        InitializeComponent();
        FakeBadge.Visibility = fake ? Visibility.Visible : Visibility.Collapsed;

        LoadDraft();
        BuildQuickProfiles();
        InitSettingsTab();

        _conflictTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(10) };
        _conflictTimer.Tick += async (_, _) => await CheckConflictAsync();
        _conflictTimer.Start();
        _ = CheckConflictAsync();

        if (_service.LastStatus is { } s) OnStatus(s);
    }

    // ------------------------------------------------------------------ status

    public void OnStatus(FanStatus s)
    {
        if (s.Reading is { } r)
        {
            CpuTempText.Text = $"{r.CpuTemp:0}°C";
            GpuTempText.Text = r.GpuTemp > 0 ? $"{r.GpuTemp:0}°C" : "idle";
            CpuRpmText.Text = $"{r.CpuRpm:N0}";
            GpuRpmText.Text = $"{r.GpuRpm:N0}";
            SystemTempText.Text = $"System sensor {r.SystemTemp:0}°C";
            History.Add(r.CpuTemp, r.GpuTemp);
            CpuEditor.CurrentTemp = r.CpuTemp;
            GpuEditor.CurrentTemp = r.GpuTemp;
        }
        CpuDutyText.Text = DutyText(s, s.CpuDuty);
        GpuDutyText.Text = DutyText(s, s.GpuDuty);

        HeaderProfile.Text = s.ActiveProfile;
        HeaderReason.Text = s.ActiveReason;
        StatusDot.Fill = (Brush)FindResource(s.FailSafeEngaged ? "Danger" : s.LastError != null ? "Warn" : "Accent");

        FailSafeBanner.Visibility = s.FailSafeEngaged ? Visibility.Visible : Visibility.Collapsed;
        FailSafeText.Text = $"Fans forced to MAX: {s.FailSafeReason}. Normal control resumes automatically once readings are healthy and below 85 °C.";

        UpdateConflictBanner(s.LastError);
        UpdateTurbo(s);

        var baseName = _service.BaseProfileName;
        if (baseName != _quickChecked) SyncQuickProfiles(baseName);
    }

    private void UpdateTurbo(FanStatus s)
    {
        TurboToggle.IsEnabled = s.TurboAvailable;
        _syncingTurbo = true;
        TurboToggle.IsChecked = _service.TurboEnabled;
        _syncingTurbo = false;
        TurboToggleText.Text = s.TurboActive == true ? "TURBO 56 W  ON" : "TURBO 56 W";
        TurboStatusText.Text =
            !s.TurboAvailable ? "Install NoteBook FanControl (ec-probe) to enable turbo." :
            s.TurboError != null ? $"Turbo error: {s.TurboError}" :
            s.FailSafeEngaged && s.TurboActive != true ? "CPU limit: 45 W (turbo blocked by fail-safe)" :
            s.TurboActive == true ? (_service.TurboEnabled ? "CPU limit: 56 W · fans at Max" : $"CPU limit: 56 W · from profile {s.ActiveProfile}") :
            s.TurboActive == false ? "CPU limit: 45 W (normal)" : "CPU limit: checking…";
    }

    private bool _syncingTurbo;

    private void TurboToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!_syncingTurbo) _service.SetTurboEnabled(TurboToggle.IsChecked == true);
    }

    private static string DutyText(FanStatus s, int duty) =>
        s.FailSafeEngaged ? "rpm · MAX (fail-safe)" :
        s.TurboWanted ? "rpm · Max (turbo)" :
        s.ActiveMode switch
        {
            ProfileMode.Auto => "rpm · Auto (EC)",
            ProfileMode.Max => "rpm · Max",
            _ => duty >= 0 ? $"rpm · {duty}% duty" : "rpm",
        };

    private async Task CheckConflictAsync()
    {
        _conflict = await Task.Run(ConflictDetector.FindConflict);
        UpdateConflictBanner(_service.LastStatus?.LastError);
    }

    private void UpdateConflictBanner(string? error)
    {
        string? text = _conflict != null
            ? $"Acer software is running ({_conflict}). It may override these fan settings; close or uninstall PredatorSense."
            : error != null ? $"Hardware error: {error} (retrying)" : null;
        ConflictBanner.Visibility = text != null ? Visibility.Visible : Visibility.Collapsed;
        ConflictText.Text = text ?? "";
    }

    // ------------------------------------------------------------------ quick profiles

    private void BuildQuickProfiles()
    {
        QuickProfiles.Children.Clear();
        foreach (var p in _service.Settings.Profiles)
        {
            var name = p.Name;
            var rb = new RadioButton
            {
                Style = (Style)FindResource("Segment"),
                GroupName = "Quick",
                Tag = name,
                Content = p.Mode switch
                {
                    ProfileMode.Auto => $"{name} · Auto",
                    ProfileMode.Max => $"{name} · Max",
                    _ => name,
                },
            };
            rb.Checked += (_, _) =>
            {
                if (_loading) return;
                _service.SelectProfile(name);
                _quickChecked = name;
            };
            QuickProfiles.Children.Add(rb);
        }
        SyncQuickProfiles(_service.BaseProfileName);
    }

    private void SyncQuickProfiles(string name)
    {
        _loading = true;
        foreach (RadioButton rb in QuickProfiles.Children)
            rb.IsChecked = (string)rb.Tag == name;
        _loading = false;
        _quickChecked = name;
    }

    // ------------------------------------------------------------------ draft handling

    private void LoadDraft()
    {
        var curveSel = (CurveProfileList.SelectedItem as Profile)?.Name;
        var profSel = (ProfileList.SelectedItem as Profile)?.Name;
        _draft = _service.Settings;
        RefreshLists(curveSel, profSel);
        SetDirty(false);
    }

    private void RefreshLists(string? curveSel, string? profSel)
    {
        _loading = true;
        CurveProfileList.ItemsSource = null;
        CurveProfileList.ItemsSource = _draft.Profiles;
        CurveProfileList.SelectedItem = _draft.Find(curveSel) ?? _draft.Profiles.FirstOrDefault(p => p.Mode == ProfileMode.Curve) ?? _draft.Profiles[0];
        ProfileList.ItemsSource = null;
        ProfileList.ItemsSource = _draft.Profiles;
        ProfileList.SelectedItem = _draft.Find(profSel) ?? _draft.Profiles[0];
        _loading = false;
        ShowCurveProfile();
        ShowProfile();
    }

    private void SetDirty(bool dirty) => SaveBar.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        var names = _draft.Profiles.Select(p => p.Name.Trim()).ToList();
        if (names.Any(string.IsNullOrEmpty))
        {
            MessageBox.Show(this, "Every profile needs a name.", "PredatorSense");
            return;
        }
        if (names.Distinct(StringComparer.OrdinalIgnoreCase).Count() != names.Count)
        {
            MessageBox.Show(this, "Profile names must be unique.", "PredatorSense");
            return;
        }
        foreach (var p in _draft.Profiles) p.Name = p.Name.Trim();

        // Settings-tab values live in the service; take only profiles from the draft.
        var s = _service.Settings;
        s.Profiles = _draft.Clone().Profiles;
        s.DefaultProfile = _draft.DefaultProfile.Trim();
        s.LastProfile = _draft.LastProfile?.Trim();
        s = ProfileStore.Sanitize(s);
        if (!Persist(s)) return;
        LoadDraft();
        BuildQuickProfiles();
    }

    private bool Persist(AppSettings s)
    {
        _service.UpdateSettings(s);
        try
        {
            // Save what the service resolved (e.g. the current manual profile), not the raw draft.
            _store.Save(_service.Settings);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Settings are applied but could not be saved: {ex.Message}", "PredatorSense", MessageBoxButton.OK, MessageBoxImage.Warning);
            return false;
        }
        return true;
    }

    private void Revert_Click(object sender, RoutedEventArgs e) => LoadDraft();

    // ------------------------------------------------------------------ fan curves tab

    private Profile? CurveProfile => CurveProfileList.SelectedItem as Profile;

    private void CurveProfileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) ShowCurveProfile();
    }

    private void ShowCurveProfile()
    {
        if (CurveProfile is not { } p) return;
        _loading = true;
        ModeAuto.IsChecked = p.Mode == ProfileMode.Auto;
        ModeCurve.IsChecked = p.Mode == ProfileMode.Curve;
        ModeMax.IsChecked = p.Mode == ProfileMode.Max;
        CpuEditor.Curve = p.CpuCurve;
        GpuEditor.Curve = p.GpuCurve;
        CpuEditor.InvalidateVisual();
        GpuEditor.InvalidateVisual();
        var curve = p.Mode == ProfileMode.Curve;
        CurveArea.IsEnabled = curve;
        CurveArea.Opacity = curve ? 1 : 0.35;
        CurveButtons.IsEnabled = curve;
        ModeHint.Text = p.Mode switch
        {
            ProfileMode.Auto => "The laptop's embedded controller drives the fans (stock behaviour). Curves below are ignored.",
            ProfileMode.Max => "Both fans run at full speed. Curves below are ignored.",
            _ => "PredatorSense drives the fans from these curves every second.",
        };
        _loading = false;
    }

    private void Mode_Checked(object sender, RoutedEventArgs e)
    {
        if (_loading || CurveProfile is not { } p) return;
        p.Mode = sender == ModeAuto ? ProfileMode.Auto : sender == ModeMax ? ProfileMode.Max : ProfileMode.Curve;
        ShowCurveProfile();
        ShowProfile();
        SetDirty(true);
    }

    private void Editor_CurveEdited(object? sender, EventArgs e) => SetDirty(true);

    private void ApplyPreset(Core.Curves.FanCurve cpu, Core.Curves.FanCurve gpu)
    {
        if (CurveProfile is not { } p) return;
        p.CpuCurve = cpu;
        p.GpuCurve = gpu;
        ShowCurveProfile();
        SetDirty(true);
    }

    private void PresetSilent_Click(object sender, RoutedEventArgs e) => ApplyPreset(Defaults.SilentCpu(), Defaults.SilentGpu());
    private void PresetBalanced_Click(object sender, RoutedEventArgs e) => ApplyPreset(Defaults.BalancedCpu(), Defaults.BalancedGpu());
    private void PresetGaming_Click(object sender, RoutedEventArgs e) => ApplyPreset(Defaults.GamingCpu(), Defaults.GamingGpu());

    private void CopyCpuToGpu_Click(object sender, RoutedEventArgs e)
    {
        if (CurveProfile is { } p) ApplyPreset(p.CpuCurve, p.CpuCurve.Clone());
    }

    // ------------------------------------------------------------------ profiles tab

    private Profile? SelectedProfile => ProfileList.SelectedItem as Profile;

    private void ProfileList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_loading) ShowProfile();
    }

    private void ShowProfile()
    {
        if (SelectedProfile is not { } p) return;
        _loading = true;
        ProfileName.Text = p.Name;
        ProfilePriority.Text = p.Priority.ToString();
        ProfileModeText.Text = $"Fan mode: {(p.Mode == ProfileMode.Curve ? "Custom curve" : p.Mode.ToString())}  (change it in the Fan Curves tab)";
        ProfileTurbo.IsChecked = p.Turbo;
        ProfileTurbo.IsEnabled = _service.TurboAvailable;
        ExeList.ItemsSource = null;
        ExeList.ItemsSource = p.Executables;
        var isDefault = string.Equals(_draft.DefaultProfile, p.Name, StringComparison.OrdinalIgnoreCase);
        DefaultMark.Visibility = isDefault ? Visibility.Visible : Visibility.Collapsed;
        MakeDefaultButton.Visibility = isDefault ? Visibility.Collapsed : Visibility.Visible;
        _loading = false;
    }

    private void ProfileName_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || SelectedProfile is not { } p) return;
        if (string.Equals(_draft.DefaultProfile, p.Name, StringComparison.OrdinalIgnoreCase))
            _draft.DefaultProfile = ProfileName.Text;
        if (string.Equals(_draft.LastProfile, p.Name, StringComparison.OrdinalIgnoreCase))
            _draft.LastProfile = ProfileName.Text;
        p.Name = ProfileName.Text;
        _loading = true;
        ProfileList.Items.Refresh();
        CurveProfileList.Items.Refresh();
        _loading = false;
        SetDirty(true);
    }

    private void ProfileTurbo_Click(object sender, RoutedEventArgs e)
    {
        if (_loading || SelectedProfile is not { } p) return;
        p.Turbo = ProfileTurbo.IsChecked == true;
        SetDirty(true);
    }

    private void ProfilePriority_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_loading || SelectedProfile is not { } p) return;
        if (int.TryParse(ProfilePriority.Text, out var prio))
        {
            p.Priority = prio;
            SetDirty(true);
        }
    }

    private string UniqueName(string baseName)
    {
        var name = baseName;
        for (int i = 2; _draft.Find(name) != null; i++) name = $"{baseName} {i}";
        return name;
    }

    private void NewProfile_Click(object sender, RoutedEventArgs e)
    {
        var p = new Profile { Name = UniqueName("New profile"), Mode = ProfileMode.Curve };
        _draft.Profiles.Add(p);
        RefreshLists(p.Name, p.Name);
        SetDirty(true);
        ProfileName.Focus();
        ProfileName.SelectAll();
    }

    private void DuplicateProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } src) return;
        var p = src.Clone();
        p.Name = UniqueName($"{src.Name} copy");
        p.Executables.Clear();
        _draft.Profiles.Add(p);
        RefreshLists(p.Name, p.Name);
        SetDirty(true);
    }

    private void DeleteProfile_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } p || _draft.Profiles.Count <= 1) return;
        if (MessageBox.Show(this, $"Delete profile \"{p.Name}\"?", "PredatorSense", MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        _draft.Profiles.Remove(p);
        if (_draft.Find(_draft.DefaultProfile) is null) _draft.DefaultProfile = _draft.Profiles[0].Name;
        RefreshLists(null, null);
        SetDirty(true);
    }

    private void MakeDefault_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } p) return;
        _draft.DefaultProfile = p.Name;
        ShowProfile();
        SetDirty(true);
    }

    private void AddExe(string exeFileName)
    {
        if (SelectedProfile is not { } p) return;
        var norm = GameWatcher.NormalizeExe(exeFileName);
        if (norm.Length == 0) return;
        var display = norm + ".exe";
        if (p.Executables.Any(x => GameWatcher.NormalizeExe(x).Equals(norm, StringComparison.OrdinalIgnoreCase))) return;

        var other = _draft.Profiles.FirstOrDefault(o => o != p &&
            o.Executables.Any(x => GameWatcher.NormalizeExe(x).Equals(norm, StringComparison.OrdinalIgnoreCase)));
        if (other != null &&
            MessageBox.Show(this, $"{display} is already assigned to \"{other.Name}\". Move it here?", "PredatorSense",
                MessageBoxButton.YesNo) != MessageBoxResult.Yes) return;
        other?.Executables.RemoveAll(x => GameWatcher.NormalizeExe(x).Equals(norm, StringComparison.OrdinalIgnoreCase));

        p.Executables.Add(display);
        ShowProfile();
        SetDirty(true);
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "Programs (*.exe)|*.exe", Title = "Choose the game's executable" };
        if (dlg.ShowDialog(this) == true) AddExe(Path.GetFileName(dlg.FileName));
    }

    private void PickProcess_Click(object sender, RoutedEventArgs e)
    {
        var picker = new ProcessPickerWindow { Owner = this };
        if (picker.ShowDialog() == true && picker.SelectedProcess is { } name) AddExe(name);
    }

    private void RemoveExe_Click(object sender, RoutedEventArgs e)
    {
        if (SelectedProfile is not { } p || ExeList.SelectedItem is not string exe) return;
        p.Executables.Remove(exe);
        ShowProfile();
        SetDirty(true);
    }

    // ------------------------------------------------------------------ settings tab

    private void InitSettingsTab()
    {
        _loading = true;
        try { StartWithWindows.IsChecked = StartupTask.IsEnabled(); }
        catch { StartWithWindows.IsChecked = false; }
        var s = _service.Settings;
        GameSwitching.IsChecked = s.GameSwitchingEnabled;
        PollSlider.Value = s.PollIntervalMs;
        PollText.Text = $"{s.PollIntervalMs} ms";
        _loading = false;
        ShowEcProbePath();
    }

    private void ShowEcProbePath()
    {
        var path = EcProbePowerController.Locate(_service.Settings.EcProbePath);
        EcProbePathText.Text = path != null ? $"ec-probe: {path}" : "ec-probe not found. Install NoteBook FanControl (winget install Hirschmann.NotebookFanControl).";
    }

    private void BrowseEcProbe_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Filter = "ec-probe.exe|ec-probe.exe|Programs (*.exe)|*.exe", Title = "Locate NBFC's ec-probe.exe" };
        if (dlg.ShowDialog(this) != true) return;
        var s = _service.Settings;
        s.EcProbePath = dlg.FileName;
        if (!Persist(s)) return;
        ShowEcProbePath();
        MessageBox.Show(this, "Saved. Restart PredatorSense (tray → Exit, then open it again) to use this ec-probe.", "PredatorSense");
    }

    private async void TestEcProbe_Click(object sender, RoutedEventArgs e)
    {
        if (EcProbePowerController.Locate(_service.Settings.EcProbePath) is not { } path)
        {
            EcProbeTestText.Text = "ec-probe not found.";
            return;
        }
        EcProbeTestText.Text = "Reading…";
        try
        {
            var v = await Task.Run(() => new EcProbePowerController(path).ReadRegister(EcRegisters.PowerModeRegister));
            EcProbeTestText.Text = $"EC 0x83 = 0x{v:X2} → " + v switch
            {
                EcRegisters.NormalValue => "45 W (normal)",
                EcRegisters.TurboValue => "56 W (turbo)",
                _ => "UNKNOWN value: turbo will refuse to write",
            };
        }
        catch (Exception ex)
        {
            EcProbeTestText.Text = $"Test failed: {ex.Message}";
        }
    }

    private void StartWithWindows_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            if (StartWithWindows.IsChecked == true) StartupTask.Enable();
            else StartupTask.Disable();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "PredatorSense", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        StartWithWindows.IsChecked = StartupTask.IsEnabled();
    }

    private void GameSwitching_Click(object sender, RoutedEventArgs e)
    {
        var s = _service.Settings;
        s.GameSwitchingEnabled = GameSwitching.IsChecked == true;
        Persist(s);
    }

    private void PollSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (PollText is null) return;
        PollText.Text = $"{(int)e.NewValue} ms";
        if (_loading) return;
        var s = _service.Settings;
        s.PollIntervalMs = (int)e.NewValue;
        Persist(s);
    }

    private void OpenDataFolder_Click(object sender, RoutedEventArgs e)
    {
        Directory.CreateDirectory(App.DataDir);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{App.DataDir}\"") { UseShellExecute = true });
    }
}
