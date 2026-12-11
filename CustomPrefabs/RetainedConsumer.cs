#nullable enable
using System.Security.Cryptography;
using System.Text;
using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("StoneConsumer")]
namespace Emberglass.CustomPrefabs;

// Private declaration interface for the pinned consumer. Only a successfully loaded plugin can supply a claim.
internal interface IRecipeConsumer { RecipeClaim? LoadedClaim { get; } }
internal sealed record RecipeClaim(string Consumer, string Profile, string Identity, int Revision, int Source, string Name)
{
    internal byte[] Encode() => Encode(typeof(RetainedConsumer).Module.ModuleVersionId);

    internal byte[] Encode(Guid build)
    {
        var ids = CustomPrefabIds.Create(Identity, Source, Name);
        var body = FormattableString.Invariant($"1\n{build:N}\n{Consumer}\n{Profile}\n{Identity}\n{Revision}\n{Source}\n{Name}\n{ids.GeneratedPrefabGuid}\n{ids.GeneratedAssetGuid}\n");
        return Encoding.UTF8.GetBytes(body + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(body))) + "\n");
    }
}

internal static class RetainedConsumer
{
    internal static void VerifyInstallation(string root, string core, string? consumer)
    {
        // The isolated proof contains just the core and this one consumer. Reject an unexpected DLL
        // even if the chainloader silently skipped it or removed its registry entry after a fault.
        var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var pending = new Stack<DirectoryInfo>();
        pending.Push(new(root));
        int count = 0;
        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            if ((dir.Attributes & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException("Redirected plugin directory.");
            foreach (var item in dir.EnumerateFileSystemInfos("*", new EnumerationOptions { AttributesToSkip = 0, IgnoreInaccessible = false }))
            {
                if (++count > 32 || (item.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new InvalidDataException("Ambiguous plugin inventory.");
                if (item is DirectoryInfo child) pending.Push(child);
                else if (item.Extension.Equals(".dll", StringComparison.OrdinalIgnoreCase)) found.Add(item.FullName);
            }
        }
        if (!found.SetEquals(consumer == null ? new[] { core } : new[] { core, consumer }))
            throw new InvalidDataException("Unexpected or failed plugin is still installed.");
    }

    internal static bool HasEntry(string path)
    {
        try { _ = File.GetAttributes(path); return true; }
        catch (FileNotFoundException) { return false; }
    }

    private static void VerifyBytes(string path, byte[] expected, FileShare share = FileShare.Read)
    {
        if ((File.GetAttributes(path) & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0)
            throw new InvalidDataException("Redirected declaration or rollback file.");
        using var file = File.Open(path, FileMode.Open, FileAccess.Read, share);
        if (file.Length != expected.Length)
            throw new InvalidDataException("Retained declaration length differs.");
        foreach (byte value in expected)
            if (file.ReadByte() != value) throw new InvalidDataException("Retained declaration or recipe compatibility differs.");
        if (file.ReadByte() != -1) throw new InvalidDataException("Retained declaration grew.");
    }

    private static void WriteNew(string path, byte[] bytes)
    {
        using var file = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None);
        file.Write(bytes);
        file.Flush(true);
    }

    internal static void VerifyUpgrade(RecipeClaim expected, bool registered, RecipeClaim? declared, string record,
        string backup, byte[] original, byte[] target, bool migrating, bool removing)
    {
        RequireConsumer(expected, registered, declared, removing);
        string pending = record + ".pending";
        if (HasEntry(pending)) throw new InvalidDataException("Incomplete declaration upgrade. Restore the verified backup.");
        if (migrating && !HasEntry(backup))
        {
            // Exclude in-place writers through the atomic replacement. CreateNew preserves any prior rollback.
            VerifyBytes(record, original);
            using var source = File.Open(record, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            WriteNew(pending, target);
            VerifyBytes(record, original, FileShare.Read | FileShare.Delete);
            WriteNew(backup, original);
            VerifyBytes(backup, original);
            File.Replace(pending, record, null);
        }
        VerifyBytes(backup, original);
        VerifyBytes(record, target);
    }

    private static void RequireConsumer(RecipeClaim expected, bool registered, RecipeClaim? declared, bool removing)
    {
        if (removing ? registered || declared != null : !registered || declared != expected)
            throw new InvalidDataException("Consumer declaration disagrees with the selected operation.");
    }

    internal static void Decide(RecipeClaim expected, bool registered, RecipeClaim? declared, string record, byte[]? removalDeclaration = null)
    {
        bool removing = removalDeclaration != null;
        RequireConsumer(expected, registered, declared, removing);
        var bytes = removalDeclaration ?? expected.Encode();
        if (!removing && !File.Exists(record))
        {
            var temp = record + ".pending";
            WriteNew(temp, bytes);
            File.Move(temp, record, false);
        }
        if (HasEntry(record + ".pending"))
            throw new InvalidDataException("Incomplete or redirected retained declaration.");
        VerifyBytes(record, bytes);
    }
}
