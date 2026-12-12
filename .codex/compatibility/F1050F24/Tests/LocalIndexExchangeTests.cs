using Emberglass.Network;
using Xunit;

namespace Emberglass.Network.Tests;

public class LocalIndexExchangeTests
{
    [Fact]
    public void StockSessionAndBothLocalIndexDirectionsMustMatch()
    {
        var server = new LocalIndexProof(Guid.NewGuid(), -904, 61, 123, -904, 500);
        Assert.True(server.Valid);
        Assert.True(server.Matches(server.Session, 61, -904));
        Assert.False(server.Matches(Guid.Empty, 61, -904));
        Assert.False(server.Matches(Guid.NewGuid(), 61, -904));
        Assert.False(server.Matches(server.Session, 60, -904));
        Assert.False(server.Matches(server.Session, 61, -905));
        Assert.False((server with { ReverseGuid = -905 }).Valid);
        Assert.False((server with { Index = 123 }).Valid);
        Assert.False((server with { Session = Guid.Empty }).Valid);
    }

    [Fact]
    public void SignedIndexBindsTheChallengePinAndPayload()
    {
        var challenge = System.Security.Cryptography.RandomNumberGenerator.GetBytes(64);
        var proof = new LocalIndexProof(Guid.NewGuid(), -904, 61, 123, -904, 500);
        SignaturesP256.CreateKey(out var pin, out var key);
        var reply = LocalIndexExchange.Encode(challenge, proof, key);
        Assert.Equal(proof, LocalIndexExchange.Decode(challenge, reply, pin));

        var stale = challenge.ToArray();
        stale[0] ^= 1;
        Assert.Throws<InvalidDataException>(() => LocalIndexExchange.Decode(stale, reply, pin));
        SignaturesP256.CreateKey(out var otherPin, out _);
        Assert.Throws<InvalidDataException>(() => LocalIndexExchange.Decode(challenge, reply, otherPin));
        reply[84] ^= 1;
        Assert.Throws<InvalidDataException>(() => LocalIndexExchange.Decode(challenge, reply, pin));
    }
}
