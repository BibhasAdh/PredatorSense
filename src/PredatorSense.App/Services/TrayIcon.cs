using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using PredatorSense.Core;
using PredatorSense.Core.Profiles;
using WinForms = System.Windows.Forms;

namespace PredatorSense.App.Services;

/// <summary>Notification-area icon with quick profile switching.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly WinForms.NotifyIcon _icon;
    private readonly Func<FanService> _service;
    private readonly Action _show;
    private readonly Action _exit;
    private readonly Icon _normal = MakeIcon(Color.FromArgb(0, 200, 255));
    private readonly Icon _alert = MakeIcon(Color.FromArgb(255, 70, 70));
    private string? _lastReason;
    private bool _alerting;

    public TrayIcon(Func<FanService> service, Action show, Action exit)
    {
        _service = service;
        _show = show;
        _exit = exit;
        _icon = new WinForms.NotifyIcon
        {
            Icon = _normal,
            Text = "PredatorSense",
            Visible = true,
            ContextMenuStrip = new WinForms.ContextMenuStrip(),
        };
        _icon.ContextMenuStrip.Opening += (_, _) => BuildMenu();
        _icon.DoubleClick += (_, _) => _show();
        BuildMenu();
    }

    private void BuildMenu()
    {
        var menu = _icon.ContextMenuStrip!;
        menu.Items.Clear();
        menu.Items.Add("Open PredatorSense", null, (_, _) => _show());
        menu.Items.Add(new WinForms.ToolStripSeparator());

        var svc = _service();
        var current = svc.BaseProfileName;
        foreach (var p in svc.Settings.Profiles)
        {
            var name = p.Name;
            var label = p.Mode switch
            {
                ProfileMode.Auto => $"{name}  (Auto)",
                ProfileMode.Max => $"{name}  (Max)",
                _ => name,
            };
            var item = new WinForms.ToolStripMenuItem(label) { Checked = name == current };
            item.Click += (_, _) => _service().SelectProfile(name);
            menu.Items.Add(item);
        }
        menu.Items.Add(new WinForms.ToolStripSeparator());
        var turbo = new WinForms.ToolStripMenuItem(svc.TurboAvailable ? "Turbo: 56 W CPU (fans Max)" : "Turbo: 56 W CPU (install NBFC)")
        {
            Checked = svc.TurboEnabled,
            Enabled = svc.TurboAvailable,
        };
        turbo.Click += (_, _) => _service().SetTurboEnabled(!_service().TurboEnabled);
        menu.Items.Add(turbo);
        menu.Items.Add(new WinForms.ToolStripSeparator());
        menu.Items.Add("Exit (fans Auto, CPU 45 W)", null, (_, _) => _exit());
    }

    /// <summary>Call on the UI thread.</summary>
    public void Update(FanStatus s)
    {
        var temps = s.Reading is { } r ? $"CPU {r.CpuTemp:0}°C  GPU {r.GpuTemp:0}°C" : "sensors unavailable";
        var text = $"{s.ActiveProfile}{(s.TurboActive == true ? " · TURBO" : "")} · {temps}";
        _icon.Text = text.Length > 63 ? text[..63] : text;

        if (s.FailSafeEngaged != _alerting)
        {
            _alerting = s.FailSafeEngaged;
            _icon.Icon = _alerting ? _alert : _normal;
            if (_alerting)
                _icon.ShowBalloonTip(5000, "Fans forced to MAX", s.FailSafeReason ?? "Fail-safe engaged", WinForms.ToolTipIcon.Warning);
        }

        if (_lastReason != null && s.ActiveReason != _lastReason && s.ActiveReason.StartsWith("Game:"))
            _icon.ShowBalloonTip(3000, $"Profile: {s.ActiveProfile}", $"{s.ActiveReason[6..]} detected", WinForms.ToolTipIcon.Info);
        _lastReason = s.ActiveReason;
    }

    private static Icon MakeIcon(Color accent)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);
            using var bg = new SolidBrush(Color.FromArgb(20, 22, 28));
            g.FillEllipse(bg, 1, 1, 30, 30);
            using var pen = new Pen(accent, 2.5f);
            g.DrawEllipse(pen, 2, 2, 28, 28);
            using var blade = new SolidBrush(accent);
            for (int i = 0; i < 3; i++)
            {
                var state = g.Save();
                g.TranslateTransform(16, 16);
                g.RotateTransform(i * 120);
                g.FillPie(blade, -11, -11, 22, 22, 0, 50);
                g.Restore(state);
            }
            g.FillEllipse(bg, 12, 12, 8, 8);
        }
        var h = bmp.GetHicon();
        try { return (Icon)Icon.FromHandle(h).Clone(); }
        finally { DestroyIcon(h); }
    }

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _normal.Dispose();
        _alert.Dispose();
    }
}
