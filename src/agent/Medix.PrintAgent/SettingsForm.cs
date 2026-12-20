using System.Drawing.Printing;

namespace Medix.PrintAgent;

public sealed class SettingsForm : Form
{
    private readonly TextBox _serverUrl = new() { Dock = DockStyle.Fill };
    private readonly TextBox _tenantCode = new() { Dock = DockStyle.Fill };
    private readonly TextBox _userName = new() { Dock = DockStyle.Fill };
    private readonly TextBox _password = new() { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
    private readonly TextBox _terminalName = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _printer = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList };
    private readonly AgentConfig _config;

    public AgentConfig Config => _config;

    public SettingsForm(AgentConfig config)
    {
        _config = config;
        Text = "Medix Print Agent — Settings";
        Width = 440;
        Height = 320;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;

        _serverUrl.Text = config.ServerUrl;
        _tenantCode.Text = config.TenantCode;
        _userName.Text = config.UserName;
        _password.Text = config.Password;
        _terminalName.Text = config.TerminalName;

        foreach (string p in PrinterSettings.InstalledPrinters)
        {
            _printer.Items.Add(p);
        }

        if (!string.IsNullOrWhiteSpace(config.DefaultPrinter) && _printer.Items.Contains(config.DefaultPrinter))
        {
            _printer.SelectedItem = config.DefaultPrinter;
        }
        else if (_printer.Items.Count > 0)
        {
            _printer.SelectedIndex = 0;
        }

        var table = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 7,
            Padding = new Padding(12),
        };
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 130));
        table.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        void AddRow(int row, string label, Control control)
        {
            table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            table.Controls.Add(new Label { Text = label, AutoSize = true, Anchor = AnchorStyles.Left, Padding = new Padding(0, 5, 0, 5) }, 0, row);
            table.Controls.Add(control, 1, row);
        }

        AddRow(0, "Edge Server URL", _serverUrl);
        AddRow(1, "Pharmacy Code", _tenantCode);
        AddRow(2, "Username", _userName);
        AddRow(3, "Password", _password);
        AddRow(4, "Terminal Name", _terminalName);
        AddRow(5, "Default Printer", _printer);

        var buttons = new FlowLayoutPanel { FlowDirection = FlowDirection.RightToLeft, Dock = DockStyle.Fill, AutoSize = true };
        var saveBtn = new Button { Text = "Save & Connect", AutoSize = true, DialogResult = DialogResult.OK };
        var testBtn = new Button { Text = "Test Print", AutoSize = true };
        var cancelBtn = new Button { Text = "Cancel", AutoSize = true, DialogResult = DialogResult.Cancel };

        testBtn.Click += (_, _) =>
        {
            try
            {
                string? printer = _printer.SelectedItem?.ToString();
                ReceiptRenderer.Print(ReceiptRenderer.CreateSampleReceipt(_terminalName.Text), printer);
                MessageBox.Show("Test receipt sent.", "Medix Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Test print failed: {ex.Message}", "Medix Print Agent", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        };

        saveBtn.Click += (_, _) =>
        {
            _config.ServerUrl = _serverUrl.Text.Trim();
            _config.TenantCode = _tenantCode.Text.Trim();
            _config.UserName = _userName.Text.Trim();
            _config.Password = _password.Text;
            _config.TerminalName = _terminalName.Text.Trim();
            _config.DefaultPrinter = _printer.SelectedItem?.ToString();
            _config.Save();
        };

        buttons.Controls.Add(saveBtn);
        buttons.Controls.Add(testBtn);
        buttons.Controls.Add(cancelBtn);

        table.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        table.Controls.Add(buttons, 1, 6);

        AcceptButton = saveBtn;
        CancelButton = cancelBtn;
        Controls.Add(table);
    }
}
