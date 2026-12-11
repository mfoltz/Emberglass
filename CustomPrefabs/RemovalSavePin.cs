#nullable enable
using System.Globalization;

namespace Emberglass.CustomPrefabs;

internal sealed class RemovalSavePin
{
    internal const int BlockBytes = 1024 * 1024;
    internal const int MaxBytes = 7 * BlockBytes;
    internal string SHA256 { get; }
    internal int Length { get; }

    private RemovalSavePin(string hash, int length) { SHA256 = hash; Length = length; }

    internal static RemovalSavePin Parse(string? hash, string? length)
    {
        if (hash == null || hash.Length != 64 || !hash.All(Uri.IsHexDigit))
            throw new InvalidDataException("RemovalSaveSHA256 must contain 64 hexadecimal digits.");
        if (!int.TryParse(length, NumberStyles.None, CultureInfo.InvariantCulture, out int count)
            || count is < 1 or > MaxBytes)
            throw new InvalidDataException($"RemovalSaveLength must be between 1 and {MaxBytes} bytes.");
        return new RemovalSavePin(hash.ToUpperInvariant(), count);
    }
}
