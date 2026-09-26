using System.Security.Cryptography;

namespace VMap.Persistence;

/// <summary>
/// Size + SHA-256 of a data file as VMap last read or wrote it. A write is refused when
/// the file on disk no longer matches, meaning someone else changed it (docs §4.8).
/// </summary>
public readonly record struct FileFingerprint(long Length, string Sha256)
{
    public static FileFingerprint Of(ReadOnlySpan<byte> bytes) => new(bytes.Length, Convert.ToHexString(SHA256.HashData(bytes)));

    /// <summary>The fingerprint of the file now, or null if it does not exist.</summary>
    public static FileFingerprint? OfFile(string path)
    {
        if (!File.Exists(path)) return null;
        using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var sha = SHA256.Create();
        byte[] hash = sha.ComputeHash(fs);
        return new FileFingerprint(fs.Length, Convert.ToHexString(hash));
    }
}

/// <summary>Why a save did not happen; null means it did.</summary>
public sealed record SaveFailure(string Reason);
