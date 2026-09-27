using System.Text.Json;
using System.Text.Json.Nodes;
using VMap.Models;
using VMap.Persistence;

namespace VMap.Domain;

/// <summary>
/// A store's items as last read from or written to disk: key → canonical JSON. The key is
/// the item's ID plus its occurrence (<c>"12#0"</c>), so duplicate or blank IDs stay distinct.
/// </summary>
public sealed class StoreSnapshot
{
    public static readonly StoreSnapshot Empty = new(new Dictionary<string, string>());

    private StoreSnapshot(IReadOnlyDictionary<string, string> byKey) => ByKey = byKey;

    public IReadOnlyDictionary<string, string> ByKey { get; }

    public static StoreSnapshot Of<T>(IEnumerable<T> items) where T : class =>
        new(LiveMerge.Keyed(items).ToDictionary(k => k.Key, k => LiveMerge.Canonical(k.Item)));
}

/// <summary>What a merge did, counted against what the user was looking at.</summary>
public sealed record MergeResult<T>(List<T> Items, bool KeptLocal, int Added, int Changed, int Removed);

/// <summary>
/// Live reload (an agent edits the project files while VMap is open): a three-way merge of
/// <i>mine</i> (the items in memory), <i>base</i> (what VMap last read or wrote) and
/// <i>theirs</i> (the file now). Items only they changed take their version, items only
/// the user changed keep the user's, and a clash goes to the user. Normally mine equals
/// base (every edit is saved at once), so the result is simply theirs; mine differs only
/// while a save is pending. Existing objects are updated in place (<c>adopt</c>), so the
/// selection, the list rows and any running operation keep valid references.
/// </summary>
public static class LiveMerge
{
    private static readonly JsonSerializerOptions Json = VMapJson.Options;

    public static MergeResult<T> Merge<T>(IReadOnlyList<T> mine, StoreSnapshot baseSnap, IReadOnlyList<T> theirs, Action<T, T> adopt) where T : class
    {
        var mineByKey = Keyed(mine).ToDictionary(k => k.Key, k => k.Item);
        var theirsByKey = Keyed(theirs).ToDictionary(k => k.Key, k => k.Item);
        var result = new List<T>(theirs.Count + 4);
        bool keptLocal = false;
        int added = 0, changed = 0, removed = 0;

        foreach (var (key, t) in Keyed(theirs))
        {
            bool inBase = baseSnap.ByKey.TryGetValue(key, out string? b);
            if (mineByKey.TryGetValue(key, out var m))
            {
                string mj = Canonical(m);
                if (inBase && mj != b)
                {
                    result.Add(m);          // the user changed it and has not saved: theirs loses
                    keptLocal = true;
                }
                else if (!inBase && mj != Canonical(t))
                {
                    result.Add(m);          // both added the same key: the user's stays
                    keptLocal = true;
                }
                else
                {
                    if (mj != Canonical(t)) changed++;
                    adopt(m, t);
                    result.Add(m);
                }
            }
            else if (inBase)
            {
                keptLocal = true;           // the user deleted it and has not saved
            }
            else
            {
                result.Add(t);              // new in the file
                added++;
            }
        }

        foreach (var (key, m) in Keyed(mine))
        {
            if (theirsByKey.ContainsKey(key)) continue;
            if (!baseSnap.ByKey.TryGetValue(key, out string? b))
            {
                result.Add(m);              // added by the user, not saved yet
                keptLocal = true;
            }
            else if (Canonical(m) != b)
            {
                result.Add(m);              // deleted in the file, but changed by the user
                keptLocal = true;
            }
            else
            {
                removed++;                  // deleted in the file
            }
        }
        return new MergeResult<T>(result, keptLocal, added, changed, removed);
    }

    /// <summary>Items with their keys: ID plus occurrence, in list order.</summary>
    public static IEnumerable<(string Key, T Item)> Keyed<T>(IEnumerable<T> items) where T : class
    {
        var seen = new Dictionary<string, int>();
        foreach (var item in items)
        {
            string id = IdOf(item) ?? "";
            int n = seen.TryGetValue(id, out int c) ? c : 0;
            seen[id] = n + 1;
            yield return ($"{id}#{n}", item);
        }
    }

    private static string? IdOf(object item) => item switch
    {
        LocationData l => l.ID,
        PathData p => p.ID,
        _ => null
    };

    /// <summary>JSON with null text read as "": the xlsx gives "" back for a blank cell VMap wrote from null.</summary>
    public static string Canonical<T>(T item)
    {
        var node = JsonSerializer.SerializeToNode(item, Json);
        return Normalise(node)?.ToJsonString() ?? "null";
    }

    private static JsonNode? Normalise(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject o:
                foreach (string key in o.Select(kv => kv.Key).ToList())
                {
                    if (o[key] is null) o[key] = "";
                    else Normalise(o[key]);
                }
                break;
            case JsonArray a:
                foreach (var item in a) Normalise(item);
                break;
        }
        return node;
    }

    // ── Adopt: copy the file's version into the object already in memory ─────────

    public static void AdoptPin(LocationData mine, LocationData theirs)
    {
        mine.ID = theirs.ID;
        mine.CopyFieldsFrom(theirs);
    }

    public static void AdoptArea(AreaData mine, AreaData theirs)
    {
        AdoptPin(mine, theirs);
        mine.SizeMeters = theirs.SizeMeters;
        mine.IsTL = theirs.IsTL;
        mine.Corners = theirs.Corners;
    }

    /// <summary>Nodes are matched by key too, so a selected node stays the same object.</summary>
    public static void AdoptPath(PathData mine, PathData theirs)
    {
        mine.ID = theirs.ID;
        mine.Title = theirs.Title;
        var existing = Keyed(mine.Nodes).ToDictionary(k => k.Key, k => k.Item);
        var nodes = new List<LocationData>(theirs.Nodes.Count);
        foreach (var (key, t) in Keyed(theirs.Nodes))
        {
            if (existing.TryGetValue(key, out var n))
            {
                AdoptPin(n, t);
                nodes.Add(n);
            }
            else
            {
                nodes.Add(t);
            }
        }
        mine.Nodes = nodes;
    }
}
