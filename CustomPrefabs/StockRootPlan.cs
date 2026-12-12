using System.Security.Cryptography;
using System.Text;
using Emberglass.API.Shared;
using Il2CppInterop.Runtime;
using Unity.Entities;

namespace Emberglass.CustomPrefabs;

internal sealed record StockRow(string Name, string Layout, bool Buffer, int Size, int Count, byte[] Bytes, RootAction Action = RootAction.Set)
{
    internal string Encode(byte[] value) => FormattableString.Invariant($"{(Action == RootAction.Set ? "" : Action + "|")}{Name}|{Layout}|{(Buffer ? 1 : 0)}|{Size}|{Count}|{Convert.ToHexString(value)}");
}

internal sealed class StockRootPlan
{
    internal readonly string PayloadDigest;
    internal readonly StockRow[] Rows;
    StockRootPlan(StockRow[] rows, string digest) { Rows = rows; PayloadDigest = digest; }
    internal static byte[] Encode(IEnumerable<StockRow> rows) =>
        Encoding.UTF8.GetBytes(string.Join("\n", rows.Select(r => r.Encode(r.Bytes))));
    internal static string Digest(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes));

    internal static StockRootPlan Decode(byte[] bytes)
    {
        if (bytes == null || bytes.Length == 0 || bytes.Length > 1024)
            throw new InvalidDataException("Invalid stock recipe length.");
        var lines = Encoding.UTF8.GetString(bytes).Split('\n');
        if (lines.Length > 2) throw new InvalidDataException("Too many stock rows.");
        var rows = new List<StockRow>();
        var names = new HashSet<string>(StringComparer.Ordinal);
        var assembly = System.Reflection.Assembly.Load("ProjectM.Shared");
        foreach (var line in lines)
        {
            var fields = line.Split('|');
            var action = RootAction.Set;
            if (fields.Length == 7)
            {
                action = fields[0] switch { "Ensure" => RootAction.Ensure, "Remove" => RootAction.Remove,
                    _ => throw new InvalidDataException("Unknown presence action.") };
                fields = fields[1..];
            }
            if (fields.Length != 6 || fields[0].Length == 0 ||
                fields[0].Any(c => !(char.IsLetterOrDigit(c) || c is '.' or '_' or '+')) ||
                !names.Add(fields[0]) || fields[2] is not ("0" or "1"))
                throw new InvalidDataException("Invalid stock row identity or category.");
            bool buffer = fields[2] == "1";
            if (!int.TryParse(fields[3], out int size) || size < 1 || size > 512 ||
                !int.TryParse(fields[4], out int count) || count < 0 || count > 32 ||
                (action != RootAction.Set ? count != 0 : !buffer && count != 1) || fields[5].Length != 2 * size * count ||
                !fields[5].All(Uri.IsHexDigit))
                throw new InvalidDataException("Invalid stock row dimensions.");
            var type = assembly.GetType(fields[0], false);
            if (type == null || type.Assembly != assembly || !type.IsValueType || type.ContainsGenericParameters ||
                StockRootBuilder.Layout(type) != fields[1] || System.Runtime.InteropServices.Marshal.SizeOf(type) != size)
                throw new InvalidDataException("Invalid local stock layout.");
            rows.Add(new(fields[0], fields[1], buffer, size, count, Convert.FromHexString(fields[5]), action));
        }
        if (!bytes.AsSpan().SequenceEqual(Encode(rows))) throw new InvalidDataException("Noncanonical stock rows.");
        return new(rows.ToArray(), Digest(bytes));
    }

    internal bool HasPresence => Rows.Any(row => row.Action != RootAction.Set);
    internal string OfferedStateDigest { get; set; }

    internal string Expected(Func<StockRow, byte[]> inherited) => Readback(row => row.Action switch
    {
        RootAction.Remove => null,
        RootAction.Ensure => inherited(row) ?? new byte[row.Buffer ? 0 : row.Size],
        _ => row.Bytes
    });

    internal string Readback(Func<StockRow, byte[]> read)
    {
        var actual = new List<string>();
        foreach (var row in Rows)
        {
            var data = read(row);
            if (row.Action == RootAction.Set)
            {
                if (data == null || !row.Bytes.AsSpan().SequenceEqual(data)) return null;
                actual.Add(row.Encode(data));
                continue;
            }
            if ((data == null) != (row.Action == RootAction.Remove)) return null;
            if (data != null && (row.Buffer ? data.Length % row.Size != 0 || data.Length / row.Size > 32 : data.Length != row.Size))
                return null;
            actual.Add(row.Encode(row.Bytes) + (data == null ? "|absent" : "|present|" + Convert.ToHexString(data)));
        }
        return Digest(Encoding.UTF8.GetBytes(string.Join("\n", actual)));
    }

    internal string Apply(IStockRootTarget target)
    {
        foreach (var row in Rows)
        {
            switch (row.Action)
            {
                case RootAction.Remove: target.Remove(row); break;
                case RootAction.Ensure: target.Ensure(row); break;
                case RootAction.Set: target.Ensure(row); target.Write(row); break;
                default: throw new InvalidDataException("Unknown stock action.");
            }
        }
        return Readback(target.Read);
    }

    internal IStockRootTarget Target(EntityManager manager, Entity entity) => new StockRootStorage(manager, entity, Rows);
}

internal interface IStockRootTarget
{
    byte[] Read(StockRow row);
    void Ensure(StockRow row);
    void Remove(StockRow row);
    void Write(StockRow row);
}
