using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace OpenFairway.Mods.Climb;

/// <summary>The walking and running clips that ship with the mod. They are human animation clips in a Unity
/// asset bundle, so the game's own animator plays them on any of its characters and fits them to the body.
/// The motion is from the Universal Animation Library by Quaternius (public domain); tools/moves builds the
/// bundle. Loaded once and kept for the session. Immersive Mode is built from this file too and carries its
/// own copy of the bundle.</summary>
internal sealed class RoamMoves
{
    internal const int Idle = 0, Walk = 1, Run = 2, Count = 3;
    private static readonly string[] Names = { "Idle", "Walk", "Run" };
    private const string File = "openfairway-moves";

    /// <summary>The clips, in the order of the numbers above.</summary>
    internal readonly IntPtr[] Clips = new IntPtr[Count];
    /// <summary>Seconds a clip lasts, and metres a second it covers on the legs it was made on.</summary>
    internal readonly float[] Lengths = new float[Count], Speeds = new float[Count];
    /// <summary>Hip to ankle on the character the clips were made on, metres.</summary>
    internal float Legs { get; private set; } = .83f;

    private static RoamMoves? _loaded;
    private static string? _failure;
    // The game opens a bundle once only, so each stays open for the session.
    private static readonly Dictionary<string, IntPtr> Bundles = new();
    private static readonly Dictionary<string, (IntPtr[] Clips, float[] Lengths)> Others = new();

    /// <param name="folder">The mod's assets folder.</param>
    internal static RoamMoves Load(RoamEngine e, string folder)
    {
        // Between rounds the game clears away what it thinks nobody uses: clips that went that way are read
        // from the bundle again.
        if (_loaded != null && _loaded.Clips.All(e.Alive)) return _loaded;
        _loaded = null;
        // A bundle that would not load once will not load the second time either.
        if (_failure != null) throw new InvalidOperationException(_failure);
        try { return _loaded = new RoamMoves(e, folder); }
        catch (Exception x) when (x is InvalidOperationException or IOException or FormatException)
        {
            _failure = "The walking animations could not be loaded: " + x.Message;
            throw new InvalidOperationException(_failure);
        }
    }

    /// <summary>Clips of another bundle of the mod, by name, and the seconds each lasts.</summary>
    internal static (IntPtr[] Clips, float[] Lengths) Other(RoamEngine e, string folder, string file, params string[] names)
    {
        if (Others.TryGetValue(file, out var known) && known.Clips.All(e.Alive)) return known;
        var (clips, facts) = Read(e, Path.Combine(folder, file), names);
        return Others[file] = (clips, facts.Select(f => f.Length).ToArray());
    }

    private RoamMoves(RoamEngine e, string folder)
    {
        var (clips, facts) = Read(e, Path.Combine(folder, File), Names, legs => Legs = legs);
        for (var i = 0; i < Count; i++) (Clips[i], Lengths[i], Speeds[i]) = (clips[i], facts[i].Length, facts[i].Speed);
    }

    /// <summary>The bundle, open. Another mod may carry the same bundle and have opened it first: then that
    /// one is used, because the game will not open it again.</summary>
    private static IntPtr Open(RoamEngine e, string path)
    {
        var name = Path.GetFileName(path);
        if (Bundles.TryGetValue(name, out var bundle) && e.Alive(bundle)) return bundle;
        bundle = IntPtr.Zero;
        foreach (var open in e.Rt.ReadArray(e.Call("Resources", "FindObjectsOfTypeAll(System.Type)", IntPtr.Zero, e.Type("AssetBundle"))))
            if (e.Alive(open) && e.Name(open) == name) { bundle = open; break; }
        if (bundle == IntPtr.Zero) bundle = e.Call("AssetBundle", "LoadFromFile(System.String)", IntPtr.Zero, e.Rt.NewString(path));
        if (!e.Alive(bundle)) throw new InvalidOperationException("the game would not open " + name);
        e.Rt.Pin(bundle);
        return Bundles[name] = bundle;
    }

    /// <summary>Reads the list beside a bundle and takes the named clips out of the bundle.</summary>
    private static (IntPtr[] Clips, (float Length, float Speed)[] Facts) Read(RoamEngine e, string path, string[] names, Action<float>? legs = null)
    {
        var facts = new Dictionary<string, (float Length, float Speed)>();
        foreach (var line in System.IO.File.ReadAllLines(path + ".txt"))
        {
            var part = line.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (part.Length == 0 || part[0].StartsWith('#')) continue;
            float Number(int i) => float.Parse(part[i], CultureInfo.InvariantCulture);
            if (part[0] == "legs") legs?.Invoke(Number(1));
            else if (part.Length >= 3) facts[part[0]] = (Number(1), Number(2));
        }

        var bundle = Open(e, path);
        var found = new Dictionary<string, IntPtr>();
        foreach (var clip in e.Rt.ReadArray(e.Call("AssetBundle", "LoadAllAssets(System.Type)", bundle, e.Type("AnimationClip"))))
            if (e.Alive(clip)) found[e.Name(clip)] = clip;
        var clips = new IntPtr[names.Length];
        var about = new (float, float)[names.Length];
        for (var i = 0; i < names.Length; i++)
        {
            if (!found.TryGetValue(names[i], out var clip) || !facts.TryGetValue(names[i], out var fact))
                throw new InvalidOperationException(Path.GetFileName(path) + " has no " + names[i] + " (it has " + string.Join(", ", found.Keys.OrderBy(n => n)) + ")");
            clips[i] = clip;
            e.Rt.Pin(clip);
            // Kept through the game's clearing up between rounds (HideFlags.DontUnloadUnusedAsset).
            if (e.Has("Object", "set_hideFlags", 1)) e.Set("Object", clip, "hideFlags", 32);
            about[i] = fact;
        }
        return (clips, about);
    }
}
