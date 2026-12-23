namespace Medix.SharedKernel;

/// <summary>Turns a quantity in the smallest unit into pharmacy wording: "5 علبة + 2 شريط".</summary>
public static class PackQuantity
{
    public static string Format(int qtyBase, IEnumerable<(string Name, int Factor)> units)
    {
        var ordered = units.Where(u => u.Factor > 0).OrderByDescending(u => u.Factor).ToList();
        if (qtyBase == 0 || ordered.Count == 0)
        {
            return qtyBase.ToString();
        }

        long left = Math.Abs((long)qtyBase);
        var parts = new List<string>();
        foreach (var (name, factor) in ordered)
        {
            long count = left / factor;
            if (count > 0)
            {
                parts.Add($"{count} {name}");
                left -= count * factor;
            }
        }

        if (left > 0)
        {
            parts.Add(left.ToString());
        }

        string text = string.Join(" + ", parts);
        return qtyBase < 0 ? $"-({text})" : text;
    }
}
