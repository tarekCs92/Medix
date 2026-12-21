namespace Medix.Modules.Sales.Domain;

/// <summary>Pure decimal math for sales and gross-profit reporting.</summary>
public static class SalesProfitCalculator
{
    public static decimal RoundMoney(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);

    public static decimal ComputeNetCogs(decimal soldCogs, decimal restockedReturnCogs) =>
        RoundMoney(soldCogs - restockedReturnCogs);

    public static decimal ComputeGrossProfit(
        decimal grossSales,
        decimal taxTotal,
        decimal salesReturns,
        decimal netCogs) =>
        RoundMoney((grossSales - taxTotal - salesReturns) - netCogs);

    public static decimal ComputeMarginPct(decimal netSalesExTax, decimal grossProfit) =>
        netSalesExTax > 0m
            ? decimal.Round((grossProfit / netSalesExTax) * 100m, 2, MidpointRounding.AwayFromZero)
            : 0m;
}
