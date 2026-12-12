using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Emberglass.Network;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class OrderedBuffOfferTests
{
    sealed class Root : IBuffRoot
    {
        internal float Duration = 3;
        internal int EndAction = 2;
        internal bool ReverseWrites;
        internal List<ModifierFields> Rows = new() { new(1, 59, 5, .25f, 0, 1, false, 0, 0, 7) };

        internal Root Clone() => new() { Duration = Duration, EndAction = EndAction, Rows = new List<ModifierFields>(Rows) };

        public bool ReadHeader(out float duration, out int endAction, out int count)
        {
            (duration, endAction, count) = (Duration, EndAction, Rows.Count);
            return true;
        }
        public ModifierFields ReadModifier(int index) => Rows[index];
        public void Replace(BuffRootValues values)
        {
            Duration = values.Duration;
            EndAction = values.EndAction;
            Rows.Clear();
            Rows.Add(values.First);
            Rows.Add(values.Second);
            if (ReverseWrites) Rows.Reverse();
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void DeliveredValuesMustMatchCloneOrder(bool reverse)
    {
        try
        {
            var edit = new BuffRootEdit(4.5f, .125f, .5f);
            var recipe = PrefabRecipe.Declare("example.test", "EditedBuff", -491593410, 2, edit);
            Assert.Throws<InvalidOperationException>(() => PrefabRecipe.Declare("example.test", "EditedBuff",
                -491593410, 2, edit with { Duration = 5 }));
            var stock = new Root();
            var clientStock = new Root();
            var inherited = stock.Rows.Single();
            var server = stock.Clone();
            BuffRootValues values = null!;
            Assert.True(BuffRootValues.TryApply(server, edit, ref values));
            Assert.Equal(4.5f, server.Duration);
            Assert.Equal(new[]{inherited with {Value=.125f}, inherited with {Value=.5f}}, server.Rows);
            recipe.RegisteredValues = values;
            var offers = new List<CustomPrefabMirrorRecipePacket>();
            PrefabOffers.Connected(42, offers.Add);
            PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            var offer = RoundTrip(Assert.Single(offers));
            Assert.True(BuffRootValues.TryDecode(offer.BuffRootV1, out var desired));
            Assert.False(BuffRootValues.TryDecode(offer.BuffRootV1[..^1], out _));
            var client = clientStock.Clone();
            client.ReverseWrites = reverse;
            bool verified = BuffRootValues.TryApply(client, null!, ref desired);
            Assert.Equal(!reverse, verified);
            var actual = BuffRootValues.ReadClone(client);
            Assert.Equal(reverse ? desired.Second : desired.First, actual.First);
            Assert.Equal(reverse ? desired.First : desired.Second, actual.Second);
            int notices = 0;
            recipe.ClientReady += _ => notices++;
            var ack = new CustomPrefabMirrorAckPacket(offer.ProviderId, offer.GeneratedPrefabGuid, verified, "readback")
            { Revision=offer.Revision, OfferId=offer.OfferId, RootDigest=actual.Digest() };
            Assert.Equal(!reverse, PrefabOffers.Acknowledge(42, RoundTrip(ack)));
            Assert.False(PrefabOffers.Acknowledge(42, ack));
            Assert.Equal(!reverse, recipe.IsReady(42));
            Assert.Equal(reverse ? 0 : 1, notices);
            // Even a positive success flag cannot substitute for the offered root's digest.
            PrefabOffers.Connected(42, offers.Add);
            ack.OfferId = offers.Last().OfferId;
            ack.Succeeded = true;
            ack.RootDigest = reverse ? actual.Digest() : null;
            Assert.False(PrefabOffers.Acknowledge(42, RoundTrip(ack)));
            Assert.False(recipe.IsReady(42));
            foreach (var original in new[] {stock, clientStock})
            {
                Assert.Equal(3, original.Duration);
                Assert.Equal(2, original.EndAction);
                Assert.Equal(inherited, Assert.Single(original.Rows));
            }
        }
        finally { PrefabOffers.Reset(); }
    }

    static T RoundTrip<T>(T packet) where T : class =>
        (T)Serialization.GetUnpacker(typeof(T))(Serialization.GetPacker(typeof(T))(packet));
}
