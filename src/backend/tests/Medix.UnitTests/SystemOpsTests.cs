using Medix.Infrastructure.Excel;
using Medix.Modules.Customers.Features;
using Medix.Modules.Purchasing.Features;
using Medix.SharedKernel;
using MiniExcelLibs;

namespace Medix.UnitTests;

public sealed class SystemOpsTests
{
    [Theory]
    [InlineData("medix-edge-1.0.1.zip", ".zip", true)]
    [InlineData("UPDATE.ZIP", ".zip", true)]
    [InlineData("", ".zip", false)]
    [InlineData(null, ".zip", false)]
    [InlineData("../secret.zip", ".zip", false)]
    [InlineData("..\\secret.zip", ".zip", false)]
    [InlineData("sub/medix.zip", ".zip", false)]
    [InlineData("C:\\temp\\medix.zip", ".zip", false)]
    [InlineData("medix.exe", ".zip", false)]
    [InlineData("appsettings.json", ".zip", false)]
    public void SafeFilePathHelper_BlocksPathTraversalAndWrongExtensions(string? fileName, string ext, bool expected)
    {
        Assert.Equal(expected, SafeFilePathHelper.IsSafeSingleFileName(fileName, ext));
    }

    [Fact]
    public void CustomerAndSupplierTemplates_GenerateValidReadableXlsx()
    {
        byte[] custBytes = CustomerTemplateGenerator.BuildXlsx();
        Assert.NotEmpty(custBytes);
        using (var ms = new MemoryStream(custBytes))
        {
            var rows = ExcelRowReader.ReadRows(ms, ExcelType.XLSX);
            Assert.Single(rows);
            Assert.NotNull(ExcelRowReader.GetString(rows[0], "code"));
            Assert.NotNull(ExcelRowReader.GetString(rows[0], "name"));
        }

        byte[] supBytes = SupplierTemplateGenerator.BuildXlsx();
        Assert.NotEmpty(supBytes);
        using (var ms = new MemoryStream(supBytes))
        {
            var rows = ExcelRowReader.ReadRows(ms, ExcelType.XLSX);
            Assert.Single(rows);
            Assert.NotNull(ExcelRowReader.GetString(rows[0], "name"));
        }
    }
}
