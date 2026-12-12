using Emberglass.CustomPrefabs;
using Emberglass.Network;
using Xunit;
namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class StockOfferTests
{
    [Fact]
    public void RegisteredCloneReadbackControlsExactOffer()
    {
        if (StockFixtureProcess.RunInServer(nameof(RegisteredCloneReadbackControlsExactOffer))) return;
        CheckOffer(false);
        CheckOffer(true);
    }

    static void CheckOffer(bool reverse)
    {
        try
        {
            foreach (var assembly in new[]{"Stunlock.Core","ProjectM.Shared"}) System.Reflection.Assembly.LoadFrom(Path.Combine(Path.Combine(AppContext.BaseDirectory, "stock-fixture"), "server", assembly + ".dll"));
            var author = System.Reflection.Assembly.LoadFrom(Path.Combine(AppContext.BaseDirectory, "stock-fixture", "server", "StockAuthor.dll"));
            var configure = author.GetType("StockAuthor.RecipeEdits", true)!.GetMethod("Configure")!
                .CreateDelegate<Action<Emberglass.API.Shared.StockRootBuilder>>();
            var recipe = Emberglass.API.Shared.PrefabRecipe.DeclareStockRoot("example.stockroot", "Example_StockRootOrdered", -1531666018, 1, configure);
            var plan = recipe.StockPlan!;
            var values = plan.Rows;
            int notices = 0;
            recipe.ClientReady += _ => notices++;
            var offers = new List<CustomPrefabMirrorRecipePacket>();
            PrefabOffers.Connected(17, offers.Add);
            PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            Assert.Empty(offers);
            recipe.ExpectedClientDigest = plan.Readback(r => r.Bytes.ToArray());
            PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            var wire = Serialization.GetPacker(typeof(CustomPrefabMirrorRecipePacket))(Assert.Single(offers));
            var offer = (CustomPrefabMirrorRecipePacket)Serialization.GetUnpacker(typeof(CustomPrefabMirrorRecipePacket))(wire);
            Assert.Equal(4, offer.RootFormat);
            Assert.True(offer.TryReadStock(out var client));
            Assert.False(offer.TryReadRoot(out _, out _));
            var stored = client.Rows.ToDictionary(r => r.Name, r => r.Bytes.ToArray());
            if (reverse)
            {
                var rows = stored[values[1].Name];
                stored[values[1].Name] = rows[8..].Concat(rows[..8]).ToArray();
            }
            var digest = client.Readback(r => stored[r.Name]);
            var ack = new CustomPrefabMirrorAckPacket(offer.ProviderId, offer.GeneratedPrefabGuid, digest != null, "readback")
                { Revision = offer.Revision, OfferId = offer.OfferId, RootDigest = digest };
            var packed = Serialization.GetPacker(typeof(CustomPrefabMirrorAckPacket))(ack);
            var received = (CustomPrefabMirrorAckPacket)Serialization.GetUnpacker(typeof(CustomPrefabMirrorAckPacket))(packed);
            Assert.False(PrefabOffers.Acknowledge(18, received));
            Assert.Equal(!reverse, PrefabOffers.Acknowledge(17, received));
            Assert.False(PrefabOffers.Acknowledge(17, received));
            Assert.Equal(!reverse, recipe.IsReady(17));
            Assert.Equal(reverse ? 0 : 1, notices);
            offer.BuffRootV1[^1] ^= 1;
            Assert.False(offer.TryReadStock(out _));
        }
        finally { PrefabOffers.Reset(); }
    }
}
