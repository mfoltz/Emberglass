using Il2CppInterop.Runtime;
using Unity.Entities;
using Unity.Entities.LowLevel.Unsafe;
namespace Emberglass.CustomPrefabs;

internal sealed unsafe class StockRootStorage : IStockRootTarget
{
    internal static void Validate(TypeIndex index, StockRow row)
    {
        var info = FindTypeInfo(index, row);
        var category = row.Buffer ? TypeManager.TypeCategory.BufferData : TypeManager.TypeCategory.ComponentData;
        var actualIndex = info.TypeIndex;
        if (actualIndex != index)
            throw Refused(row, "TypeIndex", index.Value, actualIndex.Value);
        var actualCategory = info.Category;
        if (actualCategory != category)
            throw Refused(row, "Category", category, actualCategory);
        var size = row.Buffer ? info.ElementSize : info.TypeSize;
        if (size != row.Size)
            throw Refused(row, row.Buffer ? "ElementSize" : "TypeSize", row.Size, size);
        if (index.IsManagedType)
            throw Refused(row, "IsManagedType", false, true);
        if (index.HasNativeContainer)
            throw Refused(row, "HasNativeContainer", false, true);
        if (index.IsZeroSized)
            throw Refused(row, "IsZeroSized", false, true);
        if (index.IsChunkComponent)
            throw Refused(row, "IsChunkComponent", false, true);
        var entityOffsets = info.EntityOffsetCount;
        if (entityOffsets != 0)
            throw Refused(row, "EntityOffsetCount", 0, entityOffsets);
        if (info.HasBlobAssetRefs)
            throw Refused(row, "HasBlobAssetRefs", false, true);
        if (info.HasWeakAssetRefs)
            throw Refused(row, "HasWeakAssetRefs", false, true);

    }

    readonly EntityManager manager;
    readonly Entity entity;
    readonly Dictionary<string, TypeIndex> indices = new();

    internal StockRootStorage(EntityManager manager, Entity entity, StockRow[] rows)
    {
        this.manager = manager;
        this.entity = entity;
        foreach (var row in rows)
        {
            var type = System.Reflection.Assembly.Load("ProjectM.Shared").GetType(row.Name, true);
            var index = TypeManager.GetTypeIndex(Il2CppType.From(type));
            if (index == TypeIndex.Null) throw new InvalidDataException("Unregistered stock type.");
            Validate(index, row);
            indices.Add(row.Name, index);
        }
    }

    public void Ensure(StockRow row)
    {
        var type = ComponentType.ReadWrite(indices[row.Name]);
        if (!manager.HasComponent(entity, type)) manager.AddComponent(entity, type);
    }

    public void Remove(StockRow row)
    {
        var type = ComponentType.ReadWrite(indices[row.Name]);
        if (manager.HasComponent(entity, type)) manager.RemoveComponent(entity, type);
    }

    public byte[] Read(StockRow row)
    {
        var index = indices[row.Name];
        var type = ComponentType.ReadWrite(index);
        if (!manager.HasComponent(entity, type)) return null;
        if (!row.Buffer)
        {
            var ptr = manager.GetComponentDataRawRO(entity, index);
            if (ptr == null) throw new InvalidDataException("Unreadable component.");
            return new ReadOnlySpan<byte>(ptr, row.Size).ToArray();
        }
        var buffer = Locate(manager, entity, type, row.Size, out int slot);
        var data = buffer.GetUnsafeReadOnlyPtrAndLength(slot, out int count);
        if (count == 0) return Array.Empty<byte>();
        if (count < 0 || count > 32 || data == null) throw new InvalidDataException("Unreadable or oversized buffer.");
        return new ReadOnlySpan<byte>(data, checked(count * row.Size)).ToArray();
    }

    public void Write(StockRow row)
    {
        var index = indices[row.Name];
        if (!row.Buffer)
        {
            fixed (byte* source = row.Bytes) manager.SetComponentDataRaw(entity, index, source, row.Size);
            return;
        }
        var type = ComponentType.ReadWrite(index);
        var before = Locate(manager, entity, type, row.Size, out int slot);
        before.ResizeUninitialized(slot, row.Count);
        var after = Locate(manager, entity, type, row.Size, out slot);
        var dest = after.GetUnsafePtrAndLength(slot, out int count);
        if (count != row.Count || (count != 0 && dest == null)) throw new InvalidDataException("Invalid resized storage.");
        if (count != 0) row.Bytes.AsSpan().CopyTo(new Span<byte>(dest, row.Bytes.Length));
    }

    static TypeManager.TypeInfo FindTypeInfo(TypeIndex index, StockRow row)
    {
        var entries = TypeManager.GetAllTypes();
        if (entries is null)
            throw Refused(row, "TypeInfoArray", "present", "null");

        var arrayClass = IL2CPP.il2cpp_object_get_class(entries.Pointer);
        if (arrayClass == IntPtr.Zero)
            throw Refused(row, "TypeInfoArrayClass", "present", "null");
        int nativeStride = IL2CPP.il2cpp_array_element_size(arrayClass);
        int managedStride = sizeof(TypeManager.TypeInfo);
        if (nativeStride != managedStride)
            throw Refused(row, "TypeInfoStride", managedStride, nativeStride);

        var values = entries.AsSpan();
        bool found = false;
        TypeManager.TypeInfo match = default;
        foreach (ref readonly var entry in values)
        {
            if (entry.TypeIndex.Value != index.Value)
                continue;
            if (found)
                throw Refused(row, "TypeIndexMatches", 1, 2);
            match = entry;
            found = true;
        }
        GC.KeepAlive(entries); // The span points into the IL2CPP array.
        if (!found)
            throw Refused(row, "TypeIndexMatches", 1, 0);
        return match;
    }

    static InvalidDataException Refused(StockRow row, string check, object expected, object observed) =>
        new(FormattableString.Invariant($"Unsupported ECS layout. row={row.Name} check={check} expected={expected} observed={observed}"));

    static UnsafeUntypedBufferAccessor Locate(EntityManager manager, Entity clone, ComponentType type, int size, out int slot)
    {
        var storage = manager.GetStorageInfo(clone);
        var handle = manager.GetDynamicComponentTypeHandle(type);
        var accessor = storage.Chunk.GetUntypedBufferAccessor(ref handle);
        slot = storage.IndexInChunk;
        if (accessor.ElementSize != size || (uint)slot >= (uint)accessor.Length)
            throw new InvalidDataException("Invalid clone buffer storage.");
        return accessor;
    }
}
