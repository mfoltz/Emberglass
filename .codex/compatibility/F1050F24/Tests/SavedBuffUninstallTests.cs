using Emberglass.CustomPrefabs;
using Xunit;

namespace Emberglass.Tests.Network;

public class SavedBuffUninstallTests
{
    [Theory]
    [InlineData(true, 220, 401, 7, true)]
    [InlineData(false, 220, 401, 7, false)]
    [InlineData(true, 221, 401, 7, false)]
    [InlineData(true, 220, 402, 7, false)]
    [InlineData(true, 220, 401, 8, false)]
    public void ReadRequiresExactRegistrationWitness(bool found, int world, int index, int version, bool admitted)
    {
        Assert.Equal(admitted, BuffRemovalGate.MatchesReadWitness(220, (ulong)world, found, (401, 7), (index, version)));
    }

    [Theory]
    [InlineData("Mitch", false, 7, 8, true)]
    [InlineData("Other", false, 7, 8, false)]
    [InlineData("Mitch", true, 7, 8, false)]
    [InlineData("Mitch", false, 9, 8, false)]
    [InlineData("Mitch", false, 7, 10, false)]
    public void RequiresExactOfflineOwner(string name, bool connected, int ownerVersion, int characterVersion, bool expected)
    {
        Assert.Equal(expected, BuffRemovalGate.IsOfflineOwner(76561198004949073, name, connected,
            (10, 7), (10, ownerVersion), (20, 8), (20, characterVersion)));
    }

    [Theory]
    [InlineData(false, false, 1)]
    [InlineData(true, false, 0)]
    [InlineData(false, true, 0)]
    public void SelectOnlyMitchsUniqueVersionedInstance(bool duplicate, bool wrongOwner, int expectedCalls)
    {
        var gate = new BuffRemovalGate();
        var rows = new BuffRemovalGate.MatchingRows<(int,int)>();
        var witness = (322523, 1);
        rows.Visit(-491593410, (18, 2));
        rows.Visit(-1142903639, witness);
        if (duplicate) rows.Visit(-1142903639, (322524, 3));
        rows.Visit(-1754501867, (21, 4));
        var user = (322500, 1);
        var character = (322502, 1);
        bool owner = BuffRemovalGate.IsOfflineOwner(76561198004949073, "Mitch", false,
            user, wrongOwner ? (322500, 2) : user, character, character);
        int calls = 0;
        void Inspect() => gate.Observe(owner, rows.Count, true, rows.Instance == witness, true, () => ++calls == 1);
        if (expectedCalls == 0) Assert.Throws<InvalidOperationException>(Inspect);
        else Inspect();
        Assert.Equal(expectedCalls, calls);
    }

    [Fact]
    public void OneExactMatchForMitchThenOneClearedAutosave()
    {
        var gate = new BuffRemovalGate();
        int calls = 0;
        gate.Observe(true, 1, true, true, true, () => ++calls == 1);
        Assert.Equal(BuffRemovalGate.Step.Requested, gate.State);
        gate.Observe(true, 0, false, true, false, () => throw new Exception("duplicate removal"));
        Assert.Equal(BuffRemovalGate.Step.Cleared, gate.State);
        gate.AdmitSave(true, false);
        gate.AdmitSave(true, true);
        Assert.Equal(BuffRemovalGate.Step.Serializing, gate.State);
        Assert.Equal(1, calls);
        Assert.Throws<InvalidOperationException>(() => gate.AdmitSave(true, false));
    }

    [Theory]
    [InlineData(true, 2, true)]
    [InlineData(false, 1, true)]
    [InlineData(true, 1, false)]
    public void DuplicateWrongOwnerOrWrongInstanceNeverCallsStock(bool owner, int rows, bool exact)
    {
        var gate = new BuffRemovalGate();
        int calls = 0;
        Assert.Throws<InvalidOperationException>(() =>
            gate.Observe(owner, rows, true, exact, true, () => ++calls == 1));
        Assert.Equal(0, calls);
        Assert.Equal(BuffRemovalGate.Step.Refused, gate.State);
    }

    [Fact]
    public void WaitForBothBufferCleanupAndVersionedEntityDestruction()
    {
        var gate = new BuffRemovalGate();
        int calls = 0;
        bool Request() => ++calls == 1;
        gate.Observe(true, 1, true, true, true, Request);
        gate.Observe(true, 1, true, true, true, Request);
        gate.Observe(true, 0, false, true, true, Request);
        Assert.Equal(BuffRemovalGate.Step.Requested, gate.State);
        gate.Observe(true, 0, false, true, false, Request);
        Assert.Equal(BuffRemovalGate.Step.Cleared, gate.State);
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false,false)]
    [InlineData(false,true)]
    [InlineData(true,false)]
    [InlineData(true,true)]
    public void EarlyAutosaveIsTerminal(bool requested, bool serialization)
    {
        var gate = new BuffRemovalGate();
        if (requested) gate.Observe(true, 1, true, true, true, () => true);
        Assert.Throws<InvalidOperationException>(() => gate.AdmitSave(true, serialization));
        gate.Observe(true, 1, true, true, true, () => throw new Exception("request after refusal"));
        Assert.Equal(BuffRemovalGate.Step.Refused, gate.State);
    }
}
