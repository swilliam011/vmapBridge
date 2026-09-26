namespace VMap.Tests;

/// <summary>
/// Where test inputs live. The old app's real files are read-only format fixtures:
/// tests copy them to a temp folder first, and skip when they are absent.
/// </summary>
internal static class TestPaths
{
    public const string OldImagesRoot = @"C:\Users\swill\source\repos\videoMap\videoMap\bin\Debug\net8.0-windows\images";

    /// <summary>The 15 xlsx files that map to a folder in the old store (plan §4.1, 26/09/2026).</summary>
    public static readonly string[] RealXlsx =
    [
        @"C:\Users\swill\Desktop\BOE\NewMap.xlsx",
        @"C:\Users\swill\Desktop\Butler\NewMap.xlsx",
        @"C:\Users\swill\Desktop\churches\NewMap.xlsx",
        @"C:\Users\swill\Desktop\Guildhall\map.xlsx",
        @"C:\Users\swill\Desktop\Huish\map.xlsx",
        @"C:\Users\swill\Desktop\Luton\map.xlsx",
        @"C:\Users\swill\Desktop\Manchester\data.xlsx",
        @"C:\Users\swill\Desktop\Masonic Halls\data.xlsx",
        @"C:\Users\swill\Desktop\Masonic Halls\NewMap.xlsx",
        @"C:\Users\swill\Desktop\Salisbury\data.xlsx",
        @"C:\Users\swill\Desktop\sloane\NewMap.xlsx",
        @"C:\Users\swill\Desktop\Town Halls\map.xlsx",
        @"C:\Users\swill\Desktop\Town Halls\NewMap.xlsx",
        @"C:\Users\swill\Downloads\map12.xlsx",
        @"C:\Users\swill\Downloads\NewMap.xlsx",
    ];

    public const string RealCsv = @"C:\Users\swill\Desktop\Town Halls\data.csv";

    public static string RepoRoot
    {
        get
        {
            for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
                if (File.Exists(Path.Combine(d.FullName, "VMap.slnx"))) return d.FullName;
            throw new InvalidOperationException("VMap.slnx not found above the test binaries.");
        }
    }

    public static string Fixture(string name) => Path.Combine(RepoRoot, ".sandbox", "fixtures", name);

    /// <summary>Copies a file into <paramref name="dir"/> and returns the copy's path.</summary>
    public static string CopyTo(string file, string dir)
    {
        Directory.CreateDirectory(dir);
        string dest = Path.Combine(dir, Guid.NewGuid().ToString("N")[..8] + "-" + Path.GetFileName(file));
        using (var src = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        using (var dst = File.Create(dest))
            src.CopyTo(dst);
        return dest;
    }
}

/// <summary>A throwaway temp folder per test class.</summary>
public abstract class TempDirTest : IDisposable
{
    protected string Dir { get; } = Path.Combine(Path.GetTempPath(), "vmap-tests-" + Guid.NewGuid().ToString("N"));

    protected TempDirTest() => Directory.CreateDirectory(Dir);

    public void Dispose()
    {
        try { Directory.Delete(Dir, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }
}
