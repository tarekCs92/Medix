using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

namespace Medix.PrintAgent;

public sealed class PrintHubClient : IAsyncDisposable
{
    private readonly HttpClient _http = new();
    private HubConnection? _connection;
    private AgentConfig _config = new();

    public event Action<string>? StatusChanged;
    public event Action<string>? ErrorOccurred;

    public bool IsConnected => _connection?.State == HubConnectionState.Connected;

    public async Task ConnectAsync(AgentConfig config, CancellationToken ct = default)
    {
        _config = config;
        await DisconnectAsync();

        string baseUrl = config.ServerUrl.TrimEnd('/');
        if (string.IsNullOrWhiteSpace(baseUrl)
            || string.IsNullOrWhiteSpace(config.TenantCode)
            || string.IsNullOrWhiteSpace(config.UserName)
            || string.IsNullOrWhiteSpace(config.Password))
        {
            StatusChanged?.Invoke("Incomplete settings");
            return;
        }

        StatusChanged?.Invoke("Signing in...");
        string token = await AcquireTokenAsync(baseUrl, config, ct);

        _connection = new HubConnectionBuilder()
            .WithUrl($"{baseUrl}/hubs/print", options =>
            {
                options.AccessTokenProvider = () => Task.FromResult<string?>(token);
            })
            .WithAutomaticReconnect()
            .Build();

        _connection.On<PrintReceiptJob>("PrintReceipt", job =>
        {
            try
            {
                string? printer = string.IsNullOrWhiteSpace(job.PrinterName) ? _config.DefaultPrinter : job.PrinterName;
                ReceiptRenderer.Print(job.Receipt, printer);
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"Print failed: {ex.Message}");
            }
        });

        _connection.On<PrintLabelsJob>("PrintLabels", job =>
        {
            try
            {
                LabelRenderer.Print(job, string.IsNullOrWhiteSpace(job.PrinterName) ? _config.DefaultPrinter : job.PrinterName);
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"Label print failed: {ex.Message}");
            }
        });

        _connection.On<OpenDrawerJob>("OpenDrawer", job =>
        {
            try
            {
                string? printer = string.IsNullOrWhiteSpace(job.PrinterName) ? _config.DefaultPrinter : job.PrinterName;
                if (string.IsNullOrWhiteSpace(printer) || !RawPrinterHelper.OpenCashDrawer(printer))
                {
                    ErrorOccurred?.Invoke("Cash drawer command failed.");
                }
            }
            catch (Exception ex)
            {
                ErrorOccurred?.Invoke($"Drawer failed: {ex.Message}");
            }
        });

        _connection.Reconnecting += _ =>
        {
            StatusChanged?.Invoke("Reconnecting...");
            return Task.CompletedTask;
        };

        _connection.Reconnected += async _ =>
        {
            await RegisterAsync();
            StatusChanged?.Invoke("Connected");
        };

        _connection.Closed += _ =>
        {
            StatusChanged?.Invoke("Disconnected");
            return Task.CompletedTask;
        };

        await _connection.StartAsync(ct);
        await RegisterAsync(ct);
        StatusChanged?.Invoke("Connected");
    }

    private async Task RegisterAsync(CancellationToken ct = default)
    {
        if (_connection is null)
        {
            return;
        }

        Guid? branchId = Guid.TryParse(_config.BranchId, out var parsed) ? parsed : null;
        string[] printers = System.Drawing.Printing.PrinterSettings.InstalledPrinters
            .Cast<string>()
            .ToArray();

        await _connection.InvokeAsync("RegisterTerminal", _config.TerminalName, branchId, printers, ct);
    }

    private async Task<string> AcquireTokenAsync(string baseUrl, AgentConfig config, CancellationToken ct)
    {
        var response = await _http.PostAsJsonAsync(
            $"{baseUrl}/api/identity/login",
            new { tenantCode = config.TenantCode, userName = config.UserName, password = config.Password },
            ct);

        response.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync(ct));
        if (doc.RootElement.TryGetProperty("accessToken", out var tokenProp)
            && !string.IsNullOrWhiteSpace(tokenProp.GetString()))
        {
            return tokenProp.GetString()!;
        }

        throw new InvalidOperationException("Login response did not contain accessToken.");
    }

    public async Task DisconnectAsync()
    {
        if (_connection is not null)
        {
            await _connection.DisposeAsync();
            _connection = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        await DisconnectAsync();
        _http.Dispose();
    }
}
