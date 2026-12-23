using System.Text.Json;

namespace Medix.Modules.Identity.Contracts;

/// <param name="ReturnDays">Days after the sale a return needs no manager; 0 = no limit.</param>
/// <param name="LoyaltyEarnPer">Pounds spent for one point; 0 = no loyalty points.</param>
/// <param name="LoyaltyPointValue">Pounds one point is worth when redeemed; 0 = points cannot be redeemed.</param>
/// <param name="LoyaltyMinRedeem">Fewest points that can be redeemed at once.</param>
/// <param name="DeliveryFee">Fee suggested for a new delivery order.</param>
public sealed record BranchSettings(
    int NearExpiryDays = 60,
    decimal PriceRounding = 0.25m,
    bool AllowNegativeStock = false,
    decimal MaxCashierDiscountPercent = 10m,
    string? ReceiptHeader = null,
    string? ReceiptFooter = null,
    int ReturnDays = 0,
    decimal LoyaltyEarnPer = 0m,
    decimal LoyaltyPointValue = 0m,
    int LoyaltyMinRedeem = 0,
    decimal DeliveryFee = 0m)
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
    };

    private static readonly JsonSerializerOptions WriteOptions = new(JsonSerializerDefaults.Web)
    {
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The settings as JSON on top of <paramref name="current"/>, keeping any key this version does not know.</summary>
    public string MergeInto(string? current)
    {
        System.Text.Json.Nodes.JsonObject target;
        try
        {
            target = System.Text.Json.Nodes.JsonNode.Parse(string.IsNullOrWhiteSpace(current) ? "{}" : current)
                as System.Text.Json.Nodes.JsonObject ?? [];
        }
        catch (JsonException)
        {
            target = [];
        }

        foreach (var (key, value) in JsonSerializer.SerializeToNode(this, WriteOptions)!.AsObject())
        {
            foreach (string other in target.Select(p => p.Key).Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                target.Remove(other);
            }

            target[key] = value?.DeepClone();
        }

        return target.ToJsonString(WriteOptions);
    }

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
                ReturnDays = Math.Max(0, parsed.ReturnDays),
                LoyaltyEarnPer = Math.Max(0m, parsed.LoyaltyEarnPer),
                LoyaltyPointValue = Math.Max(0m, parsed.LoyaltyPointValue),
                LoyaltyMinRedeem = Math.Max(0, parsed.LoyaltyMinRedeem),
                DeliveryFee = Math.Max(0m, parsed.DeliveryFee),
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
