using System.Text.Json;

namespace Medix.Modules.Identity.Contracts;

public sealed record BranchSettings(
    int NearExpiryDays = 60,
    decimal PriceRounding = 0.25m,
    bool AllowNegativeStock = false,
    decimal MaxCashierDiscountPercent = 10m,
    string? ReceiptHeader = null,
    string? ReceiptFooter = null)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    public static BranchSettings Default { get; } = new();

    public static BranchSettings Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Default;
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<BranchSettings>(json, JsonOptions);
            if (parsed is null)
            {
                return Default;
            }

            return parsed with
            {
                NearExpiryDays = parsed.NearExpiryDays > 0 ? parsed.NearExpiryDays : 60,
                PriceRounding = parsed.PriceRounding > 0m ? parsed.PriceRounding : 0.25m,
                MaxCashierDiscountPercent = Math.Clamp(parsed.MaxCashierDiscountPercent, 0m, 100m),
            };
        }
        catch (JsonException)
        {
            return Default;
        }
    }
}

public sealed record BranchSummary(
    Guid Id,
    string Code,
    string Name,
    bool IsMain,
    bool IsActive,
    BranchSettings Settings,
    string? Address = null,
    string? Phone = null);

/// <summary>Public read contract for tenant branches.</summary>
public interface IBranchDirectory
{
    Task<BranchSummary?> FindByIdAsync(Guid branchId, CancellationToken cancellationToken);
    Task<BranchSummary?> ResolveBranchAsync(Guid? requestedBranchId, CancellationToken cancellationToken);
    Task<IReadOnlyList<BranchSummary>> ListActiveAsync(CancellationToken cancellationToken);
}
