using System.Diagnostics;
using System.Reflection;
using System.Text;
using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Emberglass.Network;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class SecondAuthorTests
{
    static string Fixture => Path.Combine(AppContext.BaseDirectory, "stock-fixture");
    static void LoadLayouts(string side)
    {
        foreach (var name in new[] { "Stunlock.Core", "ProjectM.Shared" })
            Assembly.LoadFrom(Path.Combine(Fixture, side, name + ".dll"));
    }
    static void Write<T>(string path, T packet) where T : class =>
        File.WriteAllBytes(path, Serialization.GetPacker(typeof(T))(packet));
    static T Read<T>(string path) =>
        (T)Serialization.GetUnpacker(typeof(T))(File.ReadAllBytes(path));

    [Fact]
    public void SecondAuthorRoundTrip()
    {
        if (StockFixtureProcess.RunInServer(nameof(SecondAuthorRoundTrip))) return;
        LoadLayouts("server");
        var author = Assembly.LoadFrom(Path.Combine(Fixture, "server", "HarvestAuthor.dll"));
        var api = author.GetType("HarvestAuthor.RecipeEdits", true)!;
        var declare = api.GetMethod("Declare")!;
        try
        {
            var recipe = (PrefabRecipe)declare.Invoke(null, null)!;
            Assert.Same(recipe, declare.Invoke(null,null));
            var original = recipe.StockPlan!;
            var changed = original.Rows.Select(r => r with { Bytes = r.Bytes.ToArray() }).ToArray();
            changed[0].Bytes[0] ^= 1;
            Assert.Throws<InvalidOperationException>(() => PrefabOffers.Declare("example.harvest",
                "Harvest_Ordered", -1531666018, 2, stock: StockRootPlan.Decode(StockRootPlan.Encode(changed))));
            Assert.Equal(0, (int)api.GetField("Notices")!.GetValue(null)!);
            api.GetMethod("Observe")!.Invoke(null,new object[]{recipe});
            var offers = new List<CustomPrefabMirrorRecipePacket>();
            PrefabOffers.Connected(17, offers.Add);
            PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            Assert.Empty(offers);
            recipe.ExpectedClientDigest = original.Readback(r => r.Bytes.ToArray());
            PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            var offer = Assert.Single(offers);
            Assert.Equal(original.PayloadDigest, offer.StockDigest);
            var exchange = Directory.CreateDirectory(Path.Combine(Fixture, Guid.NewGuid().ToString("N"))).FullName;
            Write(Path.Combine(exchange,"offer.json"), offer);
            var start = new ProcessStartInfo("dotnet") { UseShellExecute = false };
            start.Environment[StockFixtureProcess.Role] = "client";
            start.ArgumentList.Add("vstest");
            start.ArgumentList.Add(typeof(SecondAuthorTests).Assembly.Location);
            start.ArgumentList.Add("--Tests:CoreOnlyClientReadsClone");
            start.Environment["HARVEST_EXCHANGE"] = exchange;
            using var child = Process.Start(start)!;
            Assert.True(child.WaitForExit(60000));
            Assert.Equal(0, child.ExitCode);
            var reversed = Read<CustomPrefabMirrorAckPacket>(Path.Combine(exchange,"reverse.json"));
            Assert.False(reversed.Succeeded);
            Assert.Null(reversed.RootDigest);
            Assert.Equal(0, (int)api.GetField("Notices")!.GetValue(null)!);
            var good = Read<CustomPrefabMirrorAckPacket>(Path.Combine(exchange,"match.json"));
            Assert.False(PrefabOffers.Acknowledge(18, good));
            Assert.True(PrefabOffers.Acknowledge(17, good));
            Assert.False(PrefabOffers.Acknowledge(17, good));
            Assert.Equal(1, (int)api.GetField("Notices")!.GetValue(null)!);
            Assert.True(recipe.IsReady(17));
        }
        finally { PrefabOffers.Reset(); }
    }

    [Fact]
    public void CoreOnlyClientReadsClone()
    {
        var exchange = Environment.GetEnvironmentVariable("HARVEST_EXCHANGE");
        if (exchange == null) return; // Invoked in the client process by SecondAuthorRoundTrip.
        LoadLayouts("client");
        var offer = Read<CustomPrefabMirrorRecipePacket>(Path.Combine(exchange,"offer.json"));
        Assert.True(CustomPrefabMirrorCoordinator.TryCreateRegistration(offer,out _,out _));
        Assert.True(offer.TryReadStock(out var plan));
        var age = Assert.Single(plan.Rows, r => !r.Buffer);
        var amounts = Assert.Single(plan.Rows, r => r.Buffer);
        Assert.Equal("ProjectM.Age", age.Name);
        Assert.Equal("ProjectM.RecipeRequirementBuffer", amounts.Name);
        var cloneAge = BitConverter.ToSingle(age.Bytes);
        var cloneAmounts = Enumerable.Range(0, amounts.Count)
            .Select(i => (Guid:BitConverter.ToInt32(amounts.Bytes, i*8), Amount:BitConverter.ToInt32(amounts.Bytes,i*8+4))).ToArray();
        Assert.Equal(9.5f,cloneAge);
        Assert.Equal(new[]{2,6},cloneAmounts.Select(x => x.Amount));
        foreach (bool reverse in new[]{ true,false })
        {
            var stored = reverse ? cloneAmounts.Reverse() : cloneAmounts;
            var digest = plan.Readback(row => row.Buffer
                ? stored.SelectMany(x => BitConverter.GetBytes(x.Guid).Concat(BitConverter.GetBytes(x.Amount))).ToArray()
                : BitConverter.GetBytes(cloneAge));
            Assert.Equal(reverse ? null : offer.StockDigest, digest);
            var ack = new CustomPrefabMirrorAckPacket(offer.ProviderId,offer.GeneratedPrefabGuid,digest!=null,"readback")
                { OfferId=offer.OfferId, Revision=offer.Revision, RootDigest=digest };
            Write(Path.Combine(exchange,reverse ? "reverse.json" : "match.json"),ack);
        }
        var valid = offer.BuffRootV1;
        var lines = Encoding.UTF8.GetString(valid).Split('\n');
        foreach (var bad in new[]{ "", lines[0] + "\n" + lines[0], string.Join("\n",lines.Append(lines[0])),
            lines[0].Replace("|0|4|1|","|9|4|1|"), lines[0].Replace("|4|1|","|4|2|"),
            lines[0].Replace("|4|1|","|8|1|"), lines[0][..^2], lines[0][..^2]+"ZZ",
            lines[0].Replace("Single","Int32"), lines[0].Replace("ProjectM.Age","ProjectM.Missing"),
            lines[1].Replace("|8|2|","|8|33|") })
        {
            offer.BuffRootV1 = Encoding.UTF8.GetBytes(bad);
            offer.StockDigest = StockRootPlan.Digest(offer.BuffRootV1);
            Assert.False(offer.TryReadStock(out _),bad);
        }
        offer.BuffRootV1 = valid;
        Assert.False(offer.TryReadStock(out _)); // mismatched digest
        Assert.DoesNotContain(AppDomain.CurrentDomain.GetAssemblies(), a => a.GetName().Name is "HarvestAuthor" or "StockAuthor");
    }
}
