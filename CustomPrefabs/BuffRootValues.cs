using System.Security.Cryptography;
using Emberglass.API.Shared;
using ProjectM;
using Unity.Entities;

namespace Emberglass.CustomPrefabs;

// Explicit primitive fields keep native padding and IL2CPP references off the wire.
internal readonly record struct ModifierFields(int Cap, byte Stat, byte Operation, float Value,
    float SoftCap, float Multiplier, bool ByStacks, float StackValue, int Priority, int Id)
{
    internal static ModifierFields From(ModifyUnitStatBuff_DOTS x) =>
        new((int)x.AttributeCapType, (byte)x.StatType, (byte)x.ModificationType, x.Value,
            x.SoftCapValue, x.Modifier, x.IncreaseByStacks, x.ValueByStacks, x.Priority, x.Id.Id);

    internal ModifyUnitStatBuff_DOTS Native() => new()
    {
        AttributeCapType = (AttributeCapType)Cap, StatType = (UnitStatType)Stat,
        ModificationType = (ModificationType)Operation, Value = Value, SoftCapValue = SoftCap,
        Modifier = Multiplier, IncreaseByStacks = ByStacks, ValueByStacks = StackValue,
        Priority = Priority, Id = new ModificationId(Id)
    };

    internal void Write(BinaryWriter w)
    {
        w.Write(Cap); w.Write(Stat); w.Write(Operation); w.Write(Value); w.Write(SoftCap);
        w.Write(Multiplier); w.Write(ByStacks); w.Write(StackValue); w.Write(Priority); w.Write(Id);
    }

    internal static ModifierFields Read(BinaryReader r) =>
        new(r.ReadInt32(), r.ReadByte(), r.ReadByte(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle(),
            r.ReadBoolean(), r.ReadSingle(), r.ReadInt32(), r.ReadInt32());
}

internal sealed record BuffRootValues(float Duration, int EndAction, ModifierFields First, ModifierFields Second)
{
    internal byte[] Encode()
    {
        using var stream = new MemoryStream(70);
        using var writer = new BinaryWriter(stream);
        writer.Write(Duration); writer.Write(EndAction); First.Write(writer); Second.Write(writer);
        return stream.ToArray();
    }

    internal string Digest() => Convert.ToHexString(SHA256.HashData(Encode()));

    internal static bool TryDecode(byte[] bytes, out BuffRootValues values)
    {
        values = null;
        if (bytes?.Length != 70) return false;
        using var reader = new BinaryReader(new MemoryStream(bytes, writable: false));
        var decoded = new BuffRootValues(reader.ReadSingle(), reader.ReadInt32(),
            ModifierFields.Read(reader), ModifierFields.Read(reader));
        if (!decoded.Encode().AsSpan().SequenceEqual(bytes)) return false;
        values = decoded;
        return true;
    }

    internal static BuffRootValues Authored(BuffRootEdit edit, int endAction, ModifierFields inherited) =>
        new(edit.Duration, endAction, inherited with { Value = edit.FirstModifierValue },
            inherited with { Value = edit.SecondModifierValue });

    internal static BuffRootValues ReadClone(IBuffRoot target)
    {
        if (!target.ReadHeader(out float duration, out int endAction, out int count) || count != 2) return null;
        return new(duration, endAction, target.ReadModifier(0), target.ReadModifier(1));
    }

    internal static bool TryApply(IBuffRoot target, BuffRootEdit edit, ref BuffRootValues expected)
    {
        if (!target.ReadHeader(out _, out int endAction, out int count)) return false;
        if (edit != null)
        {
            if (count != 1) return false;
            expected = Authored(edit, endAction, target.ReadModifier(0));
        }
        target.Replace(expected);
        return expected.Digest() == ReadClone(target)?.Digest();
    }
}

internal interface IBuffRoot
{
    bool ReadHeader(out float duration, out int endAction, out int count);
    ModifierFields ReadModifier(int index);
    void Replace(BuffRootValues values);
}

internal readonly struct EntityBuffRoot(Entity target) : IBuffRoot
{
    public bool ReadHeader(out float duration, out int endAction, out int count)
    {
        duration = 0;
        endAction = 0;
        count = 0;
        if (!target.TryGetComponent(out LifeTime life) ||
            !target.TryGetBuffer(out DynamicBuffer<ModifyUnitStatBuff_DOTS> rows)) return false;
        duration = life.Duration;
        endAction = (int)life.EndAction;
        count = rows.Length;
        return true;
    }

    public ModifierFields ReadModifier(int index)
    {
        if (!target.TryGetBuffer(out DynamicBuffer<ModifyUnitStatBuff_DOTS> rows))
            throw new InvalidOperationException("Missing modifier buffer.");
        return ModifierFields.From(rows[index]);
    }

    public void Replace(BuffRootValues values)
    {
        if (!target.TryGetBuffer(out DynamicBuffer<ModifyUnitStatBuff_DOTS> rows))
            throw new InvalidOperationException("Missing modifier buffer.");
        var first = values.First.Native();
        var second = values.Second.Native();
        target.Write(new LifeTime { Duration = values.Duration, EndAction = (LifeTimeEndAction)values.EndAction });
        rows.Clear();
        rows.Add(first);
        rows.Add(second);
    }
}
