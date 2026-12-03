using System.ComponentModel.DataAnnotations;
using SmartHire.Application.Common;
using SmartHire.Domain.Common;
using Xunit;

namespace SmartHire.UnitTests;

public sealed class ContractPrimitivesTests
{
    [Fact]
    public void MoneyPreservesIntegralMinorUnits()
    {
        var money = new Money(12_345_678_901_234, "KZT");

        Assert.Equal(12_345_678_901_234, money.MinorUnits);
        Assert.Equal("KZT", money.Currency);
    }

    [Theory]
    [InlineData("kzt")]
    [InlineData("KZ")]
    [InlineData("12A")]
    public void MoneyRejectsMalformedCurrency(string currency)
    {
        Assert.Throws<ArgumentException>(nameof(currency), () => new Money(100, currency));
    }

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, 100, true)]
    [InlineData(0, 20, false)]
    [InlineData(1, 101, false)]
    public void PagingEnforcesContractBounds(int page, int pageSize, bool valid)
    {
        var request = new PageRequest { Page = page, PageSize = pageSize };

        Assert.Equal(valid, Validator.TryValidateObject(request, new ValidationContext(request), null, true));
    }
}
