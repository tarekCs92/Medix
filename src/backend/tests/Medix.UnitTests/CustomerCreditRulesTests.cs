using Medix.Modules.Customers.Domain;

namespace Medix.UnitTests;

public sealed class CustomerCreditRulesTests
{
    [Fact]
    public void Allows_credit_within_limit_or_when_limit_is_null()
    {
        Assert.True(CustomerCreditRules.CanChargeCredit(true, true, 500m, 200m, 300m).IsSuccess);
        Assert.True(CustomerCreditRules.CanChargeCredit(true, true, null, 9999m, 500m).IsSuccess);
    }

    [Fact]
    public void Rejects_inactive_customer_or_disabled_credit()
    {
        var inactive = CustomerCreditRules.CanChargeCredit(false, true, 500m, 0m, 50m);
        Assert.False(inactive.IsSuccess);
        Assert.Equal("customers.inactive", inactive.Error!.Code);

        var disabled = CustomerCreditRules.CanChargeCredit(true, false, 500m, 0m, 50m);
        Assert.False(disabled.IsSuccess);
        Assert.Equal("customers.credit_not_allowed", disabled.Error!.Code);
    }

    [Fact]
    public void Rejects_charge_exceeding_credit_limit()
    {
        var res = CustomerCreditRules.CanChargeCredit(true, true, 500m, 400m, 150m);
        Assert.False(res.IsSuccess);
        Assert.Equal("customers.credit_limit_exceeded", res.Error!.Code);
    }
}
