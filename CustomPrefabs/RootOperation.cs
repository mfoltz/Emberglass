using Emberglass.API.Shared;

namespace Emberglass.CustomPrefabs;

internal enum RootField : byte { Lifetime, Modifiers, MounterShareTag }
internal enum RootAction : byte { Ensure, Set, Remove }

internal sealed record RootOperation(RootField Field, RootAction Action, PrefabEditTargets Targets,
    float Duration, int EndAction, ModifierFields[] Rows)
{
    // A bounded list also bounds the offer size and per-clone readback work.
    internal const int MaxRows = 32;

    internal void Apply(IRootEditTarget clone)
    {
        if (Action == RootAction.Remove)
        {
            if (clone.Has(Field)) clone.Remove(Field);
            return;
        }
        if (!clone.Has(Field)) clone.Add(Field);
        if (Action != RootAction.Set) return;
        if (Field == RootField.Lifetime) clone.SetLifetime(Duration, EndAction);
        else clone.SetModifiers(Rows);
    }
}

internal interface IRootEditTarget
{
    RootOperation Read(RootField field);
    bool Has(RootField field);
    void Add(RootField field);
    void Remove(RootField field);
    void SetLifetime(float duration, int endAction);
    void SetModifiers(ModifierFields[] elements);
}
