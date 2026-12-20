using System.Data.SqlTypes;
using Medix.SharedKernel;

namespace Medix.UnitTests;

public class NewIdTests
{
    [Fact]
    public void Ids_from_later_milliseconds_sort_after_earlier_ones_in_SQL_Server_order()
    {
        var start = new DateTimeOffset(2026, 12, 19, 10, 0, 0, TimeSpan.Zero);
        var ids = Enumerable.Range(0, 500).Select(i => NewId.Next(start.AddMilliseconds(i))).ToList();

        // SqlGuid compares exactly like SQL Server's uniqueidentifier (bytes 10..15 first).
        var sqlSorted = ids.OrderBy(id => new SqlGuid(id)).ToList();

        Assert.Equal(ids, sqlSorted);
    }

    [Fact]
    public void Ids_are_unique()
    {
        var now = DateTimeOffset.UtcNow;
        var ids = Enumerable.Range(0, 100_000).Select(_ => NewId.Next(now)).ToHashSet();

        Assert.Equal(100_000, ids.Count);
    }
}
