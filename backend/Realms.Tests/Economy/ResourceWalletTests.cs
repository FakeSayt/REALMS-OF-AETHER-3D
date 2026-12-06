using Realms.Core.Economy;

namespace Realms.Tests.Economy;

public sealed class ResourceWalletTests
{
    [Fact]
    public void Add_ReturnsNewWallet_WithoutChangingOriginal()
    {
        var original = new ResourceWallet(100, 50, 25, 10, 5);

        var updated = original.Add(ResourceType.Food, 40);

        Assert.Equal(100, original.Food);
        Assert.Equal(140, updated.Food);
    }

    [Fact]
    public void Spend_DeductsRequestedAmount()
    {
        var wallet = new ResourceWallet(100, 50, 25, 10, 5);

        var updated = wallet.Spend(ResourceType.Wood, 20);

        Assert.Equal(30, updated.Wood);
    }

    [Fact]
    public void Spend_ThrowsWhenBalanceIsInsufficient()
    {
        var wallet = new ResourceWallet(10, 0, 0, 0, 0);

        Assert.Throws<InvalidOperationException>(
            () => wallet.Spend(ResourceType.Food, 11));
    }

    [Fact]
    public void Constructor_RejectsNegativeBalances()
    {
        Assert.Throws<ArgumentOutOfRangeException>(
            () => new ResourceWallet(-1, 0, 0, 0, 0));
    }

    [Fact]
    public void Add_RejectsNegativeAmount()
    {
        var wallet = new ResourceWallet(10, 0, 0, 0, 0);

        Assert.Throws<ArgumentOutOfRangeException>(
            () => wallet.Add(ResourceType.Food, -1));
    }
}
