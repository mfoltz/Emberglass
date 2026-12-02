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
    internal byte[] Encode()
    {
        var ids = CustomPrefabIds.Create(Identity, Source, Name);
        var build = typeof(RetainedConsumer).Module.ModuleVersionId;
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

    internal static void Decide(bool removing, RecipeClaim expected, bool registered, RecipeClaim? declared, string record)
    {
        if (removing ? registered || declared != null : !registered || declared != expected)
            throw new InvalidDataException("Consumer declaration disagrees with the selected operation.");
        var bytes = expected.Encode();
        if (!removing && !File.Exists(record))
        {
            var temp = record + ".pending";
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                file.Write(declared!.Encode());
                file.Flush(true);
            }
            File.Move(temp, record, false);
        }
        if (File.Exists(record + ".pending") || File.GetAttributes(record).HasFlag(FileAttributes.ReparsePoint))
            throw new InvalidDataException("Incomplete or redirected retained declaration.");
        using var input = File.Open(record, FileMode.Open, FileAccess.Read, FileShare.Read);
        if (input.Length != bytes.Length) throw new InvalidDataException("Retained declaration length differs.");
        foreach (byte b in bytes)
            if (input.ReadByte() != b) throw new InvalidDataException("Retained declaration or recipe compatibility differs.");
        if (input.ReadByte() != -1) throw new InvalidDataException("Retained declaration grew.");
    }
}
