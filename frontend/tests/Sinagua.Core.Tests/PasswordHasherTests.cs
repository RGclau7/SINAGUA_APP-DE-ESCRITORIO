using Sinagua.Core.Auth;

namespace Sinagua.Core.Tests;

public class PasswordHasherTests
{
    [Fact]
    public void Hash_is_salted_and_verifiable()
    {
        var a = PasswordHasher.Hash("secreta");
        var b = PasswordHasher.Hash("secreta");

        Assert.NotEqual(a, b);
        Assert.True(PasswordHasher.Verify("secreta", a));
        Assert.False(PasswordHasher.Verify("otra", a));
        Assert.False(PasswordHasher.Verify("secreta", "no-es-un-hash"));
    }
}
