using System.Text.Json;

namespace Medix.PrintAgent;

public sealed class AgentConfig
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    public string ServerUrl { get; set; } = "http://localhost:5080";
    public string TenantCode { get; set; } = "";
    public string UserName { get; set; } = "";
    public string Password { get; set; } = "";
    public string TerminalName { get; set; } = Environment.MachineName;
    public string? DefaultPrinter { get; set; }
    public string? BranchId { get; set; }

    public static string ConfigPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Medix", "print-agent.json");

    public static AgentConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                return JsonSerializer.Deserialize<AgentConfig>(json) ?? new AgentConfig();
            }
        }
        catch
        {
            // Fall back to default config if the file is unreadable.
        }

        return new AgentConfig();
    }

    public void Save()
    {
        string? dir = Path.GetDirectoryName(ConfigPath);
        if (!string.IsNullOrEmpty(dir))
        {
            Directory.CreateDirectory(dir);
        }

        File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, JsonOptions));
    }
}
