namespace VMap;

/// <summary>Command-line options. Never persisted.</summary>
public sealed record AppOptions
{
    public string? SelfTest { get; init; }
    public string? Project { get; init; }
    public string? OutDir { get; init; }
    public string? Basemap { get; init; }
    public string? Culture { get; init; }
    public bool DevTools { get; init; }
    public string? BridgeEndpoint { get; init; }

    /// <summary>Another settings.json (tests: a restart that shares one file).</summary>
    public string? Settings { get; init; }

    /// <summary>Selftests only: a host (or host/path prefix) whose requests are answered 503 (the fallback test).</summary>
    public string? BlockHost { get; init; }

    public bool IsSelfTest => !string.IsNullOrEmpty(SelfTest);

    public static AppOptions Parse(IReadOnlyList<string> args)
    {
        var o = new AppOptions();
        for (int i = 0; i < args.Count; i++)
        {
            string a = args[i];
            string? Next() => i + 1 < args.Count ? args[++i] : null;
            o = a switch
            {
                "--selftest" => o with { SelfTest = Next() },
                "--project" => o with { Project = Next() },
                "--out" => o with { OutDir = Next() },
                "--basemap" => o with { Basemap = Next() },
                "--culture" => o with { Culture = Next() },
                "--devtools" => o with { DevTools = true },
                "--bridge" => o with { BridgeEndpoint = Next() },
                "--settings" => o with { Settings = Next() },
                "--block-host" => o with { BlockHost = Next() },
                _ => o
            };
        }
        return o;
    }
}
