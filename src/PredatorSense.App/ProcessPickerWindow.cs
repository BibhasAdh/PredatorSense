using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;

namespace PredatorSense.App;

/// <summary>Lets the user pick a running process (e.g. a game that is open right now).</summary>
public sealed class ProcessPickerWindow : Window
{
    private readonly List<(string Name, string Title)> _all;
    private readonly ListBox _list = new();
    private readonly TextBox _filter = new() { Margin = new Thickness(0, 0, 0, 8) };

    public string? SelectedProcess { get; private set; }

    public ProcessPickerWindow()
    {
        Title = "Pick a running game";
        Width = 460;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = (System.Windows.Media.Brush)Application.Current.FindResource("Bg");
        ResizeMode = ResizeMode.CanResize;

        _all = LoadProcesses();

        var ok = new Button { Content = "Add", IsDefault = true, Style = (Style)Application.Current.FindResource("PrimaryButton") };
        var cancel = new Button { Content = "Cancel", IsCancel = true };
        ok.Click += (_, _) => Accept();
        _list.MouseDoubleClick += (_, _) => Accept();
        _filter.TextChanged += (_, _) => Refresh();

        var hint = new TextBlock
        {
            Text = "Start the game first. Windowed apps are listed first.",
            Style = (Style)Application.Current.FindResource("Muted"),
            Margin = new Thickness(0, 0, 0, 8),
        };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 10, 0, 0) };
        buttons.Children.Add(cancel);
        buttons.Children.Add(ok);

        var root = new DockPanel { Margin = new Thickness(14) };
        DockPanel.SetDock(hint, Dock.Top);
        DockPanel.SetDock(_filter, Dock.Top);
        DockPanel.SetDock(buttons, Dock.Bottom);
        root.Children.Add(hint);
        root.Children.Add(_filter);
        root.Children.Add(buttons);
        root.Children.Add(_list);
        Content = root;

        Refresh();
        Loaded += (_, _) => _filter.Focus();
    }

    private static List<(string, string)> LoadProcesses()
    {
        var byName = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.SessionId == 0) continue; // services
                var title = p.MainWindowTitle;
                if (!byName.TryGetValue(p.ProcessName, out var existing) || (existing.Length == 0 && title.Length > 0))
                    byName[p.ProcessName] = title;
            }
            catch { }
            finally { p.Dispose(); }
        }
        return byName.Select(kv => (kv.Key, kv.Value))
            .OrderBy(x => x.Value.Length == 0)
            .ThenBy(x => x.Key, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private void Refresh()
    {
        var f = _filter.Text.Trim();
        _list.Items.Clear();
        foreach (var (name, title) in _all)
        {
            if (f.Length > 0 && !name.Contains(f, StringComparison.OrdinalIgnoreCase) && !title.Contains(f, StringComparison.OrdinalIgnoreCase))
                continue;
            _list.Items.Add(new ListBoxItem
            {
                Tag = name,
                Content = title.Length > 0 ? $"{name}.exe  —  {title}" : $"{name}.exe",
            });
        }
        if (_list.Items.Count > 0) _list.SelectedIndex = 0;
    }

    private void Accept()
    {
        if (_list.SelectedItem is ListBoxItem { Tag: string name })
        {
            SelectedProcess = name + ".exe";
            DialogResult = true;
        }
    }
}
