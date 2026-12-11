using System.Security.Cryptography;
using Emberglass.API.Shared;

namespace Emberglass.CustomPrefabs;

// Versioned inside the existing byte field. A V1 reader accepts only the 70-byte legacy layout.
internal static class RootRecipeWire
{
    internal static byte[] Encode(RootOperation[] operations)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream);
        writer.Write((byte)0xEC);
        writer.Write((byte)(operations.Any(op => op.Field == RootField.MounterShareTag) ? 3 : 2));
        writer.Write((byte)operations.Length);
        foreach (var op in operations)
        {
            writer.Write((byte)op.Field);
            writer.Write((byte)op.Action);
            if (op.Action != RootAction.Set) continue;
            if (op.Field == RootField.Lifetime)
            {
                writer.Write(op.Duration);
                writer.Write(op.EndAction);
            }
            else
            {
                writer.Write((byte)op.Rows.Length);
                foreach (var row in op.Rows) row.Write(writer);
            }
        }
        // Keep every V2 packet odd-sized so an older client will refuse it.
        if (stream.Length % 2 == 0) writer.Write((byte)0);
        return stream.ToArray();
    }

    internal static bool TryDecode(byte[] bytes, out RootOperation[] operations)
    {
        operations = null;
        if (bytes == null || bytes.Length < 3 || bytes.Length > 1024 || bytes[0] != 0xEC || bytes[1] is not (2 or 3) || bytes[2] > bytes[1])
            return false;
        try
        {
            using var reader = new BinaryReader(new MemoryStream(bytes, 3, bytes.Length - 3, false));
            var result = new RootOperation[bytes[2]];
            for (int i = 0; i < result.Length; i++)
            {
                var field = (RootField)reader.ReadByte();
                var action = (RootAction)reader.ReadByte();
                if (field > RootField.MounterShareTag || (field == RootField.MounterShareTag && (bytes[1] != 3 || action == RootAction.Set)) || action > RootAction.Remove || (i > 0 && field <= result[i - 1].Field))
                    return false;
                float duration = 0;
                int endAction = 0;
                ModifierFields[] rows = null;
                if (action == RootAction.Set && field == RootField.Lifetime)
                {
                    duration = reader.ReadSingle();
                    endAction = reader.ReadInt32();
                }
                if (action == RootAction.Set && field == RootField.Modifiers)
                {
                    int count = reader.ReadByte();
                    if (count > RootOperation.MaxRows) return false;
                    rows = new ModifierFields[count];
                    for (int j = 0; j < count; j++) rows[j] = ModifierFields.Read(reader);
                }
                result[i] = new(field, action, PrefabEditTargets.Client, duration, endAction, rows);
            }
            if (!Encode(result).AsSpan().SequenceEqual(bytes)) return false;
            operations = result;
            return true;
        }
        catch (EndOfStreamException) { return false; }
    }

    // For Ensure, inherit the actual source value or use ECS's zero-initialized value.
    internal static RootOperation[] Expect(RootOperation[] plan, IRootEditTarget source) =>
        plan.Select(op => op.Action != RootAction.Ensure || op.Field == RootField.MounterShareTag ? op : source.Has(op.Field) ? source.Read(op.Field)
            : op with { Action = RootAction.Set, Rows = op.Field == RootField.Modifiers ? [] : null }).ToArray();

    internal static string Digest(RootOperation[] plan, RootOperation[] values)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        hash.AppendData(Encode(plan));
        hash.AppendData(Encode(values));
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    internal static string Readback(RootOperation[] plan, IRootEditTarget target) =>
        Digest(plan, plan.Select(op => target.Has(op.Field) ? target.Read(op.Field) :
            op with { Action = RootAction.Remove }).ToArray());
}
