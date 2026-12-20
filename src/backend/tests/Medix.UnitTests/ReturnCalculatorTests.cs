using Medix.Modules.Sales.Domain;

namespace Medix.UnitTests;

public sealed class ReturnCalculatorTests
{
    [Fact]
    public void Calculates_remaining_returnable_qty_safely()
    {
        Assert.Equal(10, ReturnCalculator.CalculateReturnableBase(10, 0));
        Assert.Equal(6, ReturnCalculator.CalculateReturnableBase(10, 4));
        Assert.Equal(0, ReturnCalculator.CalculateReturnableBase(10, 12));
    }

    [Fact]
    public void Validates_requested_return_qty()
    {
        Assert.True(ReturnCalculator.ValidateReturnQty(10, 4, 6).IsSuccess);

        var over = ReturnCalculator.ValidateReturnQty(10, 4, 7);
        Assert.False(over.IsSuccess);
        Assert.Equal("sales.return_qty_exceeded", over.Error!.Code);

        var zero = ReturnCalculator.ValidateReturnQty(10, 0, 0);
        Assert.False(zero.IsSuccess);
        Assert.Equal("sales.invalid_return_qty", zero.Error!.Code);
    }
}
