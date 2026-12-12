using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class PrefabOfferTests
{
    [Theory]
    [InlineData(false, false, false, false, "Absent")]
    [InlineData(true, false, true, false, "Conflict")]
    [InlineData(false, true, false, true, "Conflict")]
    [InlineData(true, true, false, true, "Conflict")]
    [InlineData(true, true, true, false, "Conflict")]
    [InlineData(true, true, true, true, "Exact")]
    public void CloneReadbackRequiresBothMatches(bool hasAsset, bool hasEntity, bool sameAsset, bool sameEntity, string expected)
        => Assert.Equal(expected, CustomPrefabRegistrar.ClassifyMapping(hasAsset, hasEntity, sameAsset, sameEntity).ToString());

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReconnectRequiresNewOffer(bool serverFirst)
    {
        try
        {
            var recipe = PrefabRecipe.Declare("example.test", "Clone", -491593410, 1);
            int id = recipe.GeneratedPrefabGuid;
            Assert.Same(recipe, PrefabRecipe.Declare("example.test", "Clone", -491593410, 1));
            Assert.Throws<InvalidOperationException>(() => PrefabRecipe.Declare("example.test", "Clone", -491593410, 2));
            PrefabOffers.CloseDeclarations();
            Assert.Throws<InvalidOperationException>(() => PrefabRecipe.Declare("example.other", "Clone", 1234, 1));
            var offers = new List<CustomPrefabMirrorRecipePacket>();
            var notifications = new List<ulong>();
            recipe.ClientReady += notifications.Add;
            if (serverFirst) PrefabOffers.ServerRegistered(id);
            PrefabOffers.Connected(42, offers.Add);
            if (!serverFirst)
            {
                Assert.Empty(offers);
                PrefabOffers.ServerRegistered(id);
            }
            var first = Assert.Single(offers);
            var ack = new CustomPrefabMirrorAckPacket(first.ProviderId, id, true, "registered")
            { OfferId = first.OfferId, Revision = first.Revision };
            Assert.True(PrefabOffers.Acknowledge(42, ack));
            Assert.False(PrefabOffers.Acknowledge(42, ack));
            Assert.True(recipe.IsReady(42));
            Assert.Single(notifications);
            PrefabOffers.Disconnected(42);
            Assert.False(recipe.IsReady(42));
            PrefabOffers.Connected(42, offers.Add);
            Assert.Equal(2, offers.Count);
            Assert.NotEqual(first.OfferId, offers[1].OfferId);
            PrefabOffers.Acknowledge(42, ack);
            ack.OfferId = offers[1].OfferId;
            ack.Revision++;
            PrefabOffers.Acknowledge(42, ack);
            ack.Revision--;
            PrefabOffers.Acknowledge(99, ack);
            Assert.False(recipe.IsReady(42));
            Assert.Single(notifications);
            PrefabOffers.Acknowledge(42, ack);
            Assert.True(recipe.IsReady(42));
            Assert.Equal(new ulong[] { 42, 42 }, notifications);
            PrefabOffers.Disconnected(42);
            PrefabOffers.Connected(42, offers.Add);
            ack.OfferId = offers[2].OfferId;
            ack.Succeeded = false;
            PrefabOffers.Acknowledge(42, ack);
            ack.Succeeded = true;
            PrefabOffers.Acknowledge(42, ack);
            Assert.False(recipe.IsReady(42));
            Assert.Equal(2, notifications.Count);
        }
        finally { PrefabOffers.Reset(); }
    }
}
