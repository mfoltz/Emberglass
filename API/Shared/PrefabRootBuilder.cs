using Emberglass.CustomPrefabs;

namespace Emberglass.API.Shared;

[Flags]
public enum PrefabEditTargets : byte { Server = 1, Client = 2, Both = Server | Client }

public readonly record struct RootUnitMounterShareBuffTag;
public readonly record struct RootLifetime(float Duration, int EndAction);
public readonly record struct RootStatModifier(int Cap, byte Stat, byte Operation, float Value,
    float SoftCap, float Multiplier, bool ByStacks, float StackValue, int Priority, int Id);

/// <summary>Experimental root operations for supported component, tag and buffer layouts on the pinned build.</summary>
public sealed class PrefabRootBuilder
{
    readonly List<RootOperation> operations = new();

    public void AddComponent<T>(PrefabEditTargets targets = PrefabEditTargets.Both) where T : struct
        => Append<T>(ComponentField<T>(), RootAction.Ensure, targets);

    public void SetComponent(RootLifetime value, PrefabEditTargets targets = PrefabEditTargets.Both)
        => Append<RootLifetime>(RootField.Lifetime, RootAction.Set, targets, value.Duration, (int)value.EndAction);

    public void RemoveComponent<T>(PrefabEditTargets targets = PrefabEditTargets.Both) where T : struct
        => Append<T>(ComponentField<T>(), RootAction.Remove, targets);

    public void AddBuffer<T>(PrefabEditTargets targets = PrefabEditTargets.Both) where T : struct
        => Append<T>(RootField.Modifiers, RootAction.Ensure, targets);

    public void SetBuffer(IReadOnlyList<RootStatModifier> elements, PrefabEditTargets targets = PrefabEditTargets.Both)
    {
        ArgumentNullException.ThrowIfNull(elements);
        if (elements.Count > RootOperation.MaxRows) throw new ArgumentOutOfRangeException(nameof(elements));
        Append<RootStatModifier>(RootField.Modifiers, RootAction.Set, targets,
            rows: elements.Select(x => new ModifierFields(x.Cap, x.Stat, x.Operation, x.Value, x.SoftCap, x.Multiplier, x.ByStacks, x.StackValue, x.Priority, x.Id)).ToArray());
    }

    public void RemoveBuffer<T>(PrefabEditTargets targets = PrefabEditTargets.Both) where T : struct
        => Append<T>(RootField.Modifiers, RootAction.Remove, targets);

    static RootField ComponentField<T>() where T : struct =>
        typeof(T) == typeof(RootUnitMounterShareBuffTag) ? RootField.MounterShareTag :
        typeof(T) == typeof(RootLifetime) ? RootField.Lifetime :
        throw new NotSupportedException($"Unsupported root component {typeof(T).Name}.");

    void Append<T>(RootField field, RootAction action, PrefabEditTargets targets,
        float duration = 0, int endAction = 0, ModifierFields[] rows = null)
    {
        if (field == RootField.Modifiers && typeof(T) != typeof(RootStatModifier))
            throw new NotSupportedException($"Unsupported prefab root type {typeof(T).Name}.");
        if (targets == 0 || (targets & ~PrefabEditTargets.Both) != 0) throw new ArgumentOutOfRangeException(nameof(targets));
        if (operations.Any(op => op.Field == field && (op.Targets & targets) != 0))
            throw new InvalidOperationException($"Duplicate operation for {field} in the same world.");
        operations.Add(new(field, action, targets, duration, endAction, rows));
    }

    internal RootOperation[] ForWorld(PrefabEditTargets world)
    {
        if (world != PrefabEditTargets.Client && world != PrefabEditTargets.Server)
            throw new ArgumentOutOfRangeException(nameof(world));
        return operations.Where(op => (op.Targets & world) != 0).OrderBy(op => op.Field).ToArray();
    }
}
