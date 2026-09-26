namespace VMap.Persistence;

/// <summary>
/// Atomic whole-file writes: bytes go to "&lt;name&gt;.vmap-tmp" in the same folder, flushed
/// to disk, then swapped in with File.Replace (or File.Move when the target does not
/// exist yet). A failed write leaves the original untouched and no temp file behind.
/// </summary>
public static class AtomicFile
{
    public const string TempSuffix = ".vmap-tmp";

    public static void WriteAllBytes(string path, ReadOnlySpan<byte> bytes)
    {
        string tmp = path + TempSuffix;
        try
        {
            using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(bytes);
                fs.Flush(flushToDisk: true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, destinationBackupFileName: null);
            else File.Move(tmp, path);
        }
        catch
        {
            TryDelete(tmp);
            throw;
        }
    }

    public static void WriteAllText(string path, string text) =>
        WriteAllBytes(path, new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text));

    private static void TryDelete(string file)
    {
        try { if (File.Exists(file)) File.Delete(file); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
