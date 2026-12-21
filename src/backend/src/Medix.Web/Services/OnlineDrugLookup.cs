using System.Text.Json;
using Microsoft.Extensions.Caching.Memory;

namespace Medix.Web.Services;

public sealed record OnlineDrugLookupResult(
    bool Found,
    bool OnlineAvailable,
    string? MatchedName,
    IReadOnlyList<string> ActiveIngredients,
    string? Message);

public interface IOnlineDrugLookup
{
    Task<OnlineDrugLookupResult> LookupAsync(string query, CancellationToken cancellationToken);
}

/// <summary>
/// Optional online active-ingredient resolver using the free public NLM RxNav API.
/// Only called server-side when requested and gracefully falls back offline.
/// </summary>
public sealed class RxNavOnlineDrugLookup(IHttpClientFactory httpFactory, IMemoryCache cache) : IOnlineDrugLookup
{
    public const string ClientName = "RxNav";

    public async Task<OnlineDrugLookupResult> LookupAsync(string query, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(query))
        {
            return new(false, true, null, [], null);
        }

        string normalizedQuery = query.Trim().ToLowerInvariant();
        string cacheKey = $"rxnav:in:{normalizedQuery}";
        if (cache.TryGetValue(cacheKey, out OnlineDrugLookupResult? cached) && cached is not null)
        {
            return cached;
        }

        try
        {
            var client = httpFactory.CreateClient(ClientName);
            string encoded = Uri.EscapeDataString(query.Trim());

            using var rxcuiResp = await client.GetAsync($"rxcui.json?name={encoded}&search=2", cancellationToken);
            if (!rxcuiResp.IsSuccessStatusCode)
            {
                return new(false, false, null, [], "تعذر الاتصال بمصدر البحث الأونلاين حاليًا.");
            }

            string? rxcui = null;
            using (var doc = JsonDocument.Parse(await rxcuiResp.Content.ReadAsStringAsync(cancellationToken)))
            {
                if (doc.RootElement.TryGetProperty("idGroup", out var idGroup)
                    && idGroup.TryGetProperty("rxnormId", out var ids)
                    && ids.ValueKind == JsonValueKind.Array
                    && ids.GetArrayLength() > 0)
                {
                    rxcui = ids[0].GetString();
                }
            }

            if (string.IsNullOrWhiteSpace(rxcui))
            {
                var notFound = new OnlineDrugLookupResult(false, true, null, [], "لم يتم العثور على الدواء في قاعدة RxNav الأونلاين.");
                cache.Set(cacheKey, notFound, TimeSpan.FromHours(6));
                return notFound;
            }

            using var relResp = await client.GetAsync($"rxcui/{Uri.EscapeDataString(rxcui)}/related.json?tty=IN", cancellationToken);
            if (!relResp.IsSuccessStatusCode)
            {
                return new(false, false, null, [], "تعذر استرجاع المادة الفعالة من البحث الأونلاين.");
            }

            var ingredients = new List<string>();
            using (var relDoc = JsonDocument.Parse(await relResp.Content.ReadAsStringAsync(cancellationToken)))
            {
                if (relDoc.RootElement.TryGetProperty("relatedGroup", out var rg)
                    && rg.TryGetProperty("conceptGroup", out var groups)
                    && groups.ValueKind == JsonValueKind.Array)
                {
                    foreach (var group in groups.EnumerateArray())
                    {
                        if (!group.TryGetProperty("conceptProperties", out var props)
                            || props.ValueKind != JsonValueKind.Array)
                        {
                            continue;
                        }

                        foreach (var prop in props.EnumerateArray())
                        {
                            if (prop.TryGetProperty("name", out var nameProp)
                                && !string.IsNullOrWhiteSpace(nameProp.GetString()))
                            {
                                ingredients.Add(nameProp.GetString()!.Trim());
                            }
                        }
                    }
                }
            }

            var distinct = ingredients.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            if (distinct.Count == 0)
            {
                return new(false, true, query.Trim(), [], "لم يتم العثور على مادة فعالة مطابقة أونلاين.");
            }

            var result = new OnlineDrugLookupResult(
                true,
                true,
                query.Trim(),
                distinct,
                "نتيجة من بحث أونلاين (RxNav) — تُراجع بواسطة الصيدلي قبل الصرف.");
            cache.Set(cacheKey, result, TimeSpan.FromHours(24));
            return result;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or JsonException)
        {
            return new(false, false, null, [], "وضع أوفلاين: تعذر الوصول إلى البحث الأونلاين حاليًا.");
        }
    }
}
