using System.Security.Cryptography;
using System.Text;
using Emberglass.CustomPrefabs;
using Emberglass.CustomPrefabs.StoneReload;
using Xunit;

namespace Emberglass.Network.Tests;

public sealed class StoneMigrationTests : IDisposable
{
    private const string Play = "stone-consumer-v1";
    private const string Upgrade = ManagedPrefabConfig.ConsumerMigration;
    private const string Remove = ManagedPrefabConfig.ConsumerRemoval;
    private static readonly RecipeClaim Recipe = new("io.zfolmt.stone-consumer", StoneIdentity.Profile,
        "emberglass.stone.server-check", 1, StoneIdentity.SourceGuid, StoneIdentity.AssetName);
    private readonly string root = Directory.CreateDirectory(Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"))).FullName;
    private string Record => Path.Combine(root, "Emberglass.StoneConsumer.declaration");
    private string Backup => Record + ".pre-migration";
    private static byte[] Fixture(string version) => File.ReadAllBytes(Path.Combine(
        AppContext.BaseDirectory, version + ".declaration"));
    public StoneMigrationTests() => File.WriteAllBytes(Record, Fixture("0.4.0"));
    public void Dispose() => Directory.Delete(root, true);
    private void Check(string profile, bool registered, RecipeClaim? claim) =>
        StoneIdentity.CheckDeclaration(profile, Recipe, registered, claim, Record);

    [Fact]
    public void ExactLegacyUpgradeIsDurableAndBothOperationsReadTheSameRecord()
    {
        var config = ManagedPrefabConfig.Parse(Encoding.UTF8.GetBytes(
            $"[ManagedPrefabs]\nProfile = {Upgrade}\nTargetConsumer = {Recipe.Consumer}"));
        Assert.Equal(Upgrade, config.Profile);
        Assert.Null(config.RemovalInput);
        Assert.Throws<InvalidOperationException>(() => ManagedPrefabProvider.Require(config.Profile).ArmClient());
        Assert.Throws<InvalidDataException>(() => Check(Play, true, Recipe));
        Assert.Throws<InvalidDataException>(() => Check(Remove, false, null));
        Check(Upgrade, true, Recipe);
        Assert.Equal(Fixture("0.5.0"), File.ReadAllBytes(Record));
        Assert.Equal(Fixture("0.4.0"), File.ReadAllBytes(Backup));
        var timestamp = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(Backup, timestamp);
        File.SetLastWriteTimeUtc(Record, timestamp);
        Check(Upgrade, true, Recipe);
        Check(Play, true, Recipe);
        Check(Remove, false, null);
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(Backup));
        Assert.Equal(timestamp, File.GetLastWriteTimeUtc(Record));
        Assert.Throws<InvalidDataException>(() => Check(Remove, true, Recipe));
        Assert.Throws<InvalidDataException>(() => Check(Play, false, null));
        Assert.Equal(Fixture("0.5.0"), File.ReadAllBytes(Record));
        File.Copy(Backup, Record, true);
        Assert.Equal(Fixture("0.4.0"), File.ReadAllBytes(Record));
        Assert.Equal(File.ReadAllBytes(Record), File.ReadAllBytes(Backup));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(5)]
    [InlineData(6)]
    [InlineData(8)]
    [InlineData(9)]
    [InlineData(10)]
    public void MismatchedRecordRefusesWithoutMutation(int field)
    {
        var fields = Encoding.UTF8.GetString(Fixture("0.4.0")).Split('\n');
        fields[field] = (fields[field][0] == '0' ? "1" : "0") + fields[field][1..];
        if (field < 10)
            fields[10] = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join("\n", fields.Take(10)) + "\n")));
        byte[] bad = Encoding.UTF8.GetBytes(string.Join("\n", fields));
        File.WriteAllBytes(Record, bad);
        Assert.Throws<InvalidDataException>(() => Check(Upgrade, true, Recipe));
        Assert.Equal(bad, File.ReadAllBytes(Record));
        Assert.Single(Directory.GetFileSystemEntries(root));
    }

    [Fact]
    public void UnexpectedConsumerAndInterruptedUpgradeFailClosed()
    {
        Assert.Throws<InvalidDataException>(() => Check(Upgrade, false, null));
        Assert.Throws<InvalidDataException>(() => Check(Upgrade, true, null));
        Assert.Throws<InvalidDataException>(() => Check(Upgrade, true, Recipe with { Revision = 2 }));
        Assert.Single(Directory.GetFileSystemEntries(root));
        File.WriteAllBytes(Record + ".pending", Fixture("0.5.0"));
        foreach (var mode in new[] {Upgrade, Play, Remove})
            Assert.Throws<InvalidDataException>(() => Check(mode, mode != Remove, mode == Remove ? null : Recipe));
        Assert.False(File.Exists(Backup));
        File.Delete(Record + ".pending");
        File.WriteAllBytes(Backup, Fixture("0.4.0"));
        Assert.Throws<InvalidDataException>(() => Check(Upgrade, true, Recipe));
        Assert.Equal(Fixture("0.4.0"), File.ReadAllBytes(Record));
        File.WriteAllBytes(Record, Fixture("0.5.0"));
        File.WriteAllText(Backup, "damaged");
        foreach (var mode in new[] {Upgrade, Play, Remove})
            Assert.Throws<InvalidDataException>(() => Check(mode, mode != Remove, mode == Remove ? null : Recipe));
        Assert.Equal("damaged", File.ReadAllText(Backup));
    }
}
