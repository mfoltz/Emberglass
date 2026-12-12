using System.Reflection;
using System.Runtime.InteropServices;
using Emberglass.CustomPrefabs;

namespace Emberglass.API.Shared;

// Root edits use the same bounded stock layout on both ends of the offer.
public sealed class StockRootBuilder
{
    internal List<StockRow> Rows { get; } = new();

    public void SetComponent<T>(T value) where T : unmanaged => Add(false, new[] { value });
    public void SetBuffer<T>(T[] values) where T : unmanaged => Add(true, values);

    public void AddComponent<T>() where T : unmanaged => Add(false, Array.Empty<T>(), RootAction.Ensure);
    public void RemoveComponent<T>() where T : unmanaged => Add(false, Array.Empty<T>(), RootAction.Remove);
    public void AddBuffer<T>() where T : unmanaged => Add(true, Array.Empty<T>(), RootAction.Ensure);
    public void RemoveBuffer<T>() where T : unmanaged => Add(true, Array.Empty<T>(), RootAction.Remove);

    void Add<T>(bool buffer, T[] values, RootAction action = RootAction.Set) where T : unmanaged
    {
        ArgumentNullException.ThrowIfNull(values);
        var type = typeof(T);
        if (type.Assembly.GetName().Name != "ProjectM.Shared" || values.Length > 32 || Rows.Count >= 2)
            throw new InvalidDataException("Unsupported stock edit.");
        var size = Marshal.SizeOf<T>();
        var bytes = MemoryMarshal.AsBytes(values.AsSpan());
        if (!BitConverter.IsLittleEndian || bytes.Length != size * values.Length)
            throw new InvalidDataException("Incompatible value representation.");
        Rows.Add(new(type.FullName, Layout(type), buffer, size, values.Length, bytes.ToArray(), action));
    }

    internal static string Layout(Type type)
    {
        if (type == typeof(int) || type == typeof(float)) return type.Name;
        if (!type.IsValueType || type.IsPrimitive || type.IsEnum || type.IsPointer)
            throw new InvalidDataException("Unsupported stock value field.");
        var fields = type.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance);
        int end = 0;
        var parts = new List<string>();
        foreach (var field in fields.OrderBy(f => Marshal.OffsetOf(type, f.Name).ToInt32()))
        {
            var offset = Marshal.OffsetOf(type, field.Name).ToInt32();
            if (!field.IsPublic || offset != end) throw new InvalidDataException("Unsupported field layout.");
            parts.Add($"{field.Name}@{offset}:{Layout(field.FieldType)}");
            end += Marshal.SizeOf(field.FieldType);
        }
        if (end == 0 || end != Marshal.SizeOf(type)) throw new InvalidDataException("Unsupported padding.");
        return "{" + string.Join(",", parts) + "}";
    }
}
