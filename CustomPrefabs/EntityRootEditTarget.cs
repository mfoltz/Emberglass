using Emberglass.API.Shared;
using ProjectM;
using Unity.Entities;

namespace Emberglass.CustomPrefabs;

internal readonly struct EntityRootEditTarget(Entity clone) : IRootEditTarget
{
    public RootOperation Read(RootField field)
    {
        if (field == RootField.MounterShareTag)
            return new(field, clone.Has<UnitMounterShareBuffTag>() ? RootAction.Ensure : RootAction.Remove,
                PrefabEditTargets.Both, 0, 0, null);
        if (field == RootField.Lifetime && clone.TryGetComponent(out LifeTime life))
            return new(field, RootAction.Set, PrefabEditTargets.Both, life.Duration, (int)life.EndAction, null);
        if (field != RootField.Modifiers || !clone.TryGetBuffer(out DynamicBuffer<ModifyUnitStatBuff_DOTS> buffer)
            || buffer.Length > RootOperation.MaxRows)
            throw new InvalidOperationException("Missing or unsupported root layout.");
        var rows = new ModifierFields[buffer.Length];
        for (int i = 0; i < rows.Length; i++) rows[i] = ModifierFields.From(buffer[i]);
        return new(field, RootAction.Set, PrefabEditTargets.Both, 0, 0, rows);
    }

    public bool Has(RootField field) => field switch
    {
        RootField.Lifetime => clone.Has<LifeTime>(),
        RootField.Modifiers => clone.Has<ModifyUnitStatBuff_DOTS>(),
        RootField.MounterShareTag => clone.Has<UnitMounterShareBuffTag>(),
        _ => throw new ArgumentOutOfRangeException(nameof(field))
    };
    public void Add(RootField field)
    {
        if (field == RootField.MounterShareTag) clone.Add<UnitMounterShareBuffTag>();
        else if (field == RootField.Lifetime) clone.Add<LifeTime>();
        else clone.AddBuffer<ModifyUnitStatBuff_DOTS>();
    }
    public void Remove(RootField field)
    {
        if (field == RootField.MounterShareTag) clone.Remove<UnitMounterShareBuffTag>();
        else if (field == RootField.Lifetime) clone.Remove<LifeTime>();
        else clone.Remove<ModifyUnitStatBuff_DOTS>();
    }
    public void SetLifetime(float duration, int endAction) =>
        clone.Write(new LifeTime { Duration = duration, EndAction = (LifeTimeEndAction)endAction });

    public void SetModifiers(ModifierFields[] elements)
    {
        if (!clone.TryGetBuffer(out DynamicBuffer<ModifyUnitStatBuff_DOTS> buffer))
            throw new InvalidOperationException("Expected a writable root modifier buffer.");
        buffer.Clear();
        foreach (var element in elements) buffer.Add(element.Native());
    }
}
