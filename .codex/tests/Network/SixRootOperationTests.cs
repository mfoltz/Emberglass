using Emberglass.API.Shared;
using Emberglass.CustomPrefabs;
using Xunit;

namespace Emberglass.Tests.Network;

[Collection("Assembly setup")]
public class SixRootOperationTests
{
    sealed class Root : IRootEditTarget
    {
        internal readonly Dictionary<RootField, RootOperation> Fields = new();
        public bool Has(RootField field) => Fields.ContainsKey(field);
        public RootOperation Read(RootField field) => Fields[field];
        public void Remove(RootField field) => Fields.Remove(field);
        public void Add(RootField field) => Fields.Add(field, new(field, field == RootField.MounterShareTag ? RootAction.Ensure : RootAction.Set, PrefabEditTargets.Both,
            0, 0, field == RootField.Modifiers ? Array.Empty<ModifierFields>() : null!));
        public void SetLifetime(float duration, int endAction) =>
            Fields[RootField.Lifetime] = Read(RootField.Lifetime) with { Duration = duration, EndAction = endAction };
        public void SetModifiers(ModifierFields[] rows) =>
            Fields[RootField.Modifiers] = Read(RootField.Modifiers) with { Rows = rows.ToArray() };

        internal static Root Stock(bool inherited)
        {
            var root = new Root();
            if (inherited)
            {
                root.Add(RootField.Lifetime);
                root.SetLifetime(3, 1);
                root.Add(RootField.Modifiers);
                root.SetModifiers(new[]{new ModifierFields(0, 0, 0, .25f, 0, 1, false, 0, 0, 0)});
            }
            return root;
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SixOperationsRoundTripAbsentAndInheritedRoots(bool inherited)
    {
        var stock = Root.Stock(inherited);
        foreach (var action in new[]{"ensure","replace","clear","remove"})
        {
            var builder = new PrefabRootBuilder();
            switch (action)
            {
                case "ensure":
                    builder.AddComponent<RootLifetime>(); builder.AddBuffer<RootStatModifier>(); break;
                case "remove":
                    builder.RemoveComponent<RootLifetime>(); builder.RemoveBuffer<RootStatModifier>(); break;
                default:
                    builder.SetComponent(new RootLifetime {Duration=4.5f});
                    builder.SetBuffer(action == "clear" ? Array.Empty<RootStatModifier>() :
                        new[]{new RootStatModifier { Value=.125f }, new RootStatModifier { Value=.5f }});
                    break;
            }
            var plan = builder.ForWorld(PrefabEditTargets.Client);
            var bytes = RootRecipeWire.Encode(plan);
            Assert.True(RootRecipeWire.TryDecode(bytes, out var decoded));
            Assert.False(RootRecipeWire.TryDecode(bytes[..^1], out _));
            Assert.False(BuffRootValues.TryDecode(bytes, out _));
            var clone = Root.Stock(inherited);
            foreach (var op in decoded) op.Apply(clone);
            var expected = RootRecipeWire.Digest(plan, RootRecipeWire.Expect(plan, stock));
            Assert.Equal(expected, RootRecipeWire.Readback(decoded, clone));
            if (action == "remove") Assert.Empty(clone.Fields);
            else
            {
                var rows = clone.Read(RootField.Modifiers).Rows;
                var values = action == "replace" ? new[]{.125f,.5f} :
                    action == "ensure" && inherited ? new[]{.25f} : Array.Empty<float>();
                Assert.Equal(values, rows.Select(r=>r.Value));
                if (action == "replace")
                {
                    Array.Reverse(rows);
                    Assert.NotEqual(expected, RootRecipeWire.Readback(decoded, clone));
                }
            }
            if (inherited) Assert.Equal(.25f, Assert.Single(stock.Read(RootField.Modifiers).Rows).Value);
            else Assert.Empty(stock.Fields);
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public void TagPresenceIsRequiredForTheExactOffer(bool inherited, bool remove)
    {
        try
        {
            var recipe = PrefabRecipe.DeclareRoot("example.tags", "TaggedBloodRage", -491593410, 4, root =>
            {
                root.AddComponent<RootLifetime>();
                root.SetBuffer(Array.Empty<RootStatModifier>());
                if (remove) root.RemoveComponent<RootUnitMounterShareBuffTag>();
                else root.AddComponent<RootUnitMounterShareBuffTag>();
            });
            var stock = Root.Stock(true);
            var clone = Root.Stock(true);
            if (inherited)
            {
                stock.Add(RootField.MounterShareTag);
                clone.Add(RootField.MounterShareTag);
            }
            recipe.ExpectedClientDigest = RootRecipeWire.Digest(recipe.ClientPlan, RootRecipeWire.Expect(recipe.ClientPlan, stock));
            var offers = new List<CustomPrefabMirrorRecipePacket>();
            PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            PrefabOffers.Connected(17, offers.Add);
            var wire = Emberglass.Network.Serialization.GetPacker(typeof(CustomPrefabMirrorRecipePacket))(Assert.Single(offers));
            var offer = (CustomPrefabMirrorRecipePacket)Emberglass.Network.Serialization.GetUnpacker(typeof(CustomPrefabMirrorRecipePacket))(wire);
            Assert.Equal(3, offer.RootFormat);
            Assert.True(offer.TryReadRoot(out _, out var operations));
            foreach (var operation in operations) operation.Apply(clone);
            Assert.Equal(!remove, clone.Has(RootField.MounterShareTag));
            Assert.Equal(inherited, stock.Has(RootField.MounterShareTag));
            Assert.Empty(clone.Read(RootField.Modifiers).Rows);
            Assert.Single(stock.Read(RootField.Modifiers).Rows);
            var ack = new CustomPrefabMirrorAckPacket(offer.ProviderId, offer.GeneratedPrefabGuid, true, "verified")
                { Revision = offer.Revision, OfferId = offer.OfferId, RootDigest = RootRecipeWire.Readback(operations, clone) };
            Assert.True(PrefabOffers.Acknowledge(17, ack));
            PrefabOffers.Disconnected(17);
            PrefabOffers.Connected(17, offers.Add);
            if (remove) clone.Add(RootField.MounterShareTag); else clone.Remove(RootField.MounterShareTag);
            ack.OfferId = offers.Last().OfferId;
            ack.RootDigest = RootRecipeWire.Readback(operations, clone);
            Assert.False(PrefabOffers.Acknowledge(17, ack));
            Assert.False(recipe.IsReady(17));
        }
        finally { PrefabOffers.Reset(); }
    }

    [Fact]
    public void TaggedFormatDoesNotFallBackToLegacyValueDecoder()
    {
        var packet = new CustomPrefabMirrorRecipePacket
        {
            Revision = 4, OfferId = Guid.NewGuid().ToString("N"), RootFormat = 3, BuffRootV1 = new byte[70]
        };
        Assert.True(BuffRootValues.TryDecode(packet.BuffRootV1, out _));
        Assert.False(packet.TryReadRoot(out _, out _));
        packet.BuffRootV1 = null;
        Assert.False(packet.TryReadRoot(out _, out _));
    }

    [Fact]
    public void PublicDeclarationFiltersClientPayloadAndBindsReadbackToItsConnection()
    {
        try
        {
            var recipe = PrefabRecipe.DeclareRoot("independent.author", "Root", -491593410, 3, builder =>
            {
                builder.RemoveComponent<RootLifetime>(PrefabEditTargets.Server);
                builder.AddBuffer<RootStatModifier>(PrefabEditTargets.Client);
            });
            Assert.Equal(RootField.Lifetime, Assert.Single(recipe.ServerPlan).Field);
            var stock = Root.Stock(true);
            recipe.ExpectedClientDigest = RootRecipeWire.Digest(recipe.ClientPlan, RootRecipeWire.Expect(recipe.ClientPlan, stock));
            var offers = new List<CustomPrefabMirrorRecipePacket>();
            PrefabOffers.Connected(17, offers.Add);
            PrefabOffers.ServerRegistered(recipe.GeneratedPrefabGuid);
            var offer = Assert.Single(offers);
            Assert.True(RootRecipeWire.TryDecode(offer.BuffRootV1, out var ops));
            Assert.Equal(RootField.Modifiers, Assert.Single(ops).Field);
            var ack = new CustomPrefabMirrorAckPacket(offer.ProviderId, offer.GeneratedPrefabGuid, true, "verified")
                {Revision=offer.Revision, OfferId=offer.OfferId, RootDigest=RootRecipeWire.Readback(ops, stock)};
            Assert.False(PrefabOffers.Acknowledge(18, ack));
            Assert.True(PrefabOffers.Acknowledge(17, ack));
            Assert.False(PrefabOffers.Acknowledge(17, ack));
        }
        finally { PrefabOffers.Reset(); }
    }
}
