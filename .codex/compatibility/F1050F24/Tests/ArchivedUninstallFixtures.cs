using System.Security.Cryptography;
using Emberglass.CustomPrefabs;
using Emberglass.CustomPrefabs.StoneReload;
using Xunit;

namespace Emberglass.Network.Tests;

public sealed class ArchivedUninstallFixtures
{
    [Fact]
    public void VerifyRetainedEnrollment()
    {
        string record = Path.Combine(AppContext.BaseDirectory, "0.5.0.declaration");
        var expected = new RecipeClaim("io.zfolmt.stone-consumer", StoneIdentity.Profile, "emberglass.stone.server-check", 1, StoneIdentity.SourceGuid, StoneIdentity.AssetName);
        RetainedConsumer.Decide(expected, false, null, record, StoneIdentity.EnrolledRemovalDeclaration(expected));
        Assert.Throws<InvalidDataException>(() => RetainedConsumer.Decide(expected, true, expected, record));
    }

}
