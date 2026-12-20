namespace Medix.PrintAgent;

public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly NotifyIcon _tray;
    private readonly ToolStripMenuItem _statusItem;
    private readonly PrintHubClient _client = new();
    private readonly AgentConfig _config = AgentConfig.Load();
    private readonly SynchronizationContext? _uiContext;

    public TrayApplicationContext()
    {
        _uiContext = SynchronizationContext.Current;
        _statusItem = new ToolStripMenuItem("Status: Starting...") { Enabled = false };
        var settingsItem = new ToolStripMenuItem("Settings...", null, (_, _) => OpenSettings());
        var reconnectItem = new ToolStripMenuItem("Reconnect", null, async (_, _) => await ReconnectAsync());
        var testPrintItem = new ToolStripMenuItem("Test Print", null, (_, _) => TestPrint());
        var drawerItem = new ToolStripMenuItem("Open Cash Drawer", null, (_, _) => OpenDrawer());
        var exitItem = new ToolStripMenuItem("Exit", null, async (_, _) => await ExitAsync());

        var menu = new ContextMenuStrip();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(settingsItem);
        menu.Items.Add(reconnectItem);
        menu.Items.Add(testPrintItem);
        menu.Items.Add(drawerItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(exitItem);

        _tray = new NotifyIcon
        {
            Icon = SystemIcons.Application,
            Text = "Medix Print Agent",
            ContextMenuStrip = menu,
            Visible = true,
        };

        _client.StatusChanged += status => PostToUi(() => _statusItem.Text = $"Status: {status}");
        _client.ErrorOccurred += msg => PostToUi(() => _tray.ShowBalloonTip(4000, "Medix Print Agent", msg, ToolTipIcon.Warning));

        _ = ReconnectAsync();
    }

    private void PostToUi(Action action)
    {
        if (_uiContext is not null)
        {
            _uiContext.Post(_ => action(), null);
        }
        else
        {
            action();
        }
    }

    private async Task ReconnectAsync()
    {
        try
        {
            await _client.ConnectAsync(_config);
        }
        catch (Exception ex)
        {
            _statusItem.Text = $"Status: Error";
            _tray.ShowBalloonTip(4000, "Medix Print Agent", ex.Message, ToolTipIcon.Error);
        }
    }

    private void OpenSettings()
    {
        using var form = new SettingsForm(_config);
        if (form.ShowDialog() == DialogResult.OK)
        {
            _ = ReconnectAsync();
        }
    }

    private void TestPrint()
    {
        try
        {
            ReceiptRenderer.Print(ReceiptRenderer.CreateSampleReceipt(_config.TerminalName), _config.DefaultPrinter);
        }
        catch (Exception ex)
        {
            _tray.ShowBalloonTip(4000, "Medix Print Agent", ex.Message, ToolTipIcon.Error);
        }
    }

    private void OpenDrawer()
    {
        if (string.IsNullOrWhiteSpace(_config.DefaultPrinter) || !RawPrinterHelper.OpenCashDrawer(_config.DefaultPrinter))
        {
            _tray.ShowBalloonTip(4000, "Medix Print Agent", "Cash drawer command failed.", ToolTipIcon.Warning);
        }
    }

    private async Task ExitAsync()
    {
        _tray.Visible = false;
        await _client.DisposeAsync();
        _tray.Dispose();
        ExitThread();
    }
}
