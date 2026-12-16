using System.Windows;
using Cue.Core.Settings;
using Forms = System.Windows.Forms;

namespace Cue.App;

/// <summary>The notification-area icon: Cue keeps running there so shortcuts work with the window closed.</summary>
public sealed class Tray : IDisposable
{
    private readonly Forms.NotifyIcon _icon;
    private readonly Controller _controller;
    private readonly Forms.ToolStripMenuItem _startItem;
    private readonly Forms.ToolStripMenuItem _hiddenItem;

    public Tray(Controller controller, Action open, Action quit)
    {
        _controller = controller;
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/cue.ico")).Stream;
        _icon = new Forms.NotifyIcon
        {
            Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize),
            Text = "Cue",
            Visible = true,
        };

        _startItem = new Forms.ToolStripMenuItem("Start", null, (_, _) => controller.StartOrPause());
        _hiddenItem = new Forms.ToolStripMenuItem("Hide from recordings", null, (_, _) => controller.Run(HotkeyActions.ToggleHidden));
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add(new Forms.ToolStripMenuItem("Open Cue", null, (_, _) => open()) { Font = new System.Drawing.Font(menu.Font, System.Drawing.FontStyle.Bold) });
        menu.Items.Add(_startItem);
        menu.Items.Add(new Forms.ToolStripMenuItem("Stop", null, (_, _) => controller.Stop()));
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(_hiddenItem);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add(new Forms.ToolStripMenuItem("Quit", null, (_, _) => quit()));
        menu.Opening += (_, _) => Refresh();
        _icon.ContextMenuStrip = menu;
        _icon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) open(); };
    }

    private void Refresh()
    {
        _startItem.Text = _controller.State switch
        {
            CueState.Listening => "Pause",
            CueState.Paused => "Resume",
            _ => "Start",
        };
        _hiddenItem.Checked = _controller.Settings.HideFromRecordings;
    }

    public void Notify(string title, string text) => _icon.ShowBalloonTip(4000, title, text, Forms.ToolTipIcon.None);

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
    }
}
