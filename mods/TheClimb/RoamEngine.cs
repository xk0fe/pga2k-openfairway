using System;
using System.Collections.Generic;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

/// <summary>The engine functions free roaming needs, looked up by name in whichever game is running.</summary>
internal sealed unsafe class RoamEngine
{
    internal readonly IGameRuntime Rt;
    private readonly Dictionary<string, IntPtr> _classes = new();
    private readonly Dictionary<(IntPtr, string, int), IntPtr> _methods = new();
    private const string Animation = "UnityEngine.AnimationModule", Core = "UnityEngine.CoreModule";
    private static readonly Dictionary<string, (string Assembly, string Namespace)> Homes = new()
    {
        ["Animator"] = (Animation, "UnityEngine"), ["AnimationClip"] = (Animation, "UnityEngine"),
        ["AnimationPlayableOutput"] = (Animation, "UnityEngine.Animations"),
        ["AnimationClipPlayable"] = (Animation, "UnityEngine.Animations"),
        ["AnimationMixerPlayable"] = (Animation, "UnityEngine.Animations"),
        ["PlayableGraph"] = (Core, "UnityEngine.Playables"), ["PlayableHandle"] = (Core, "UnityEngine.Playables"),
        ["PlayableOutputHandle"] = (Core, "UnityEngine.Playables"),
        ["Terrain"] = ("UnityEngine.TerrainModule", "UnityEngine"),
        ["Collider"] = ("UnityEngine.PhysicsModule", "UnityEngine"),
        ["Physics"] = ("UnityEngine.PhysicsModule", "UnityEngine"),
        ["AssetBundle"] = ("UnityEngine.AssetBundleModule", "UnityEngine"),
        ["Player"] = ("HB.Golf", ""), ["PlayerModel"] = ("HB.Golf", ""), ["CameraManager"] = ("HB.Golf", ""), ["Game"] = ("HB.Golf", ""),
        ["PopupContainer"] = ("HB.Golf", "MVC"),
        ["PlayerAnimation"] = ("HB.Golf", "HB.Golf.Animation"),
        ["PlayerAssetsLoadManager"] = ("HB.Golf", ""), ["ModelPreferences"] = ("HB.Golf", ""),
    };

    internal RoamEngine(IGameRuntime rt) => Rt = rt;

    private static readonly HashSet<IntPtr> Held = new();

    /// <summary>
    /// For every game object that is remembered from one frame to the next. The game cannot see what is
    /// remembered here, and clears away objects nobody on its side refers to: most of what the engine hands
    /// out (bones, bodies, cameras, materials) is such an object. Used after that, it takes the game down.
    /// </summary>
    internal IntPtr Keep(IntPtr obj)
    {
        if (obj != IntPtr.Zero && Held.Add(obj)) Rt.Pin(obj);
        return obj;
    }

    internal IntPtr Class(string name)
    {
        if (_classes.TryGetValue(name, out var k)) return k;
        var (assembly, space) = Homes.TryGetValue(name, out var home) ? home : (Core, "UnityEngine");
        k = Rt.FindClass(assembly, space, name);
        if (k == IntPtr.Zero) throw new InvalidOperationException(name + " unavailable");
        return _classes[name] = k;
    }

    internal IntPtr Type(string name) => Rt.GetTypeObject(Class(name));

    internal IntPtr Method(string type, string method, int count)
    {
        var key = (Class(type), method, count);
        if (_methods.TryGetValue(key, out var m)) return m;
        m = Rt.FindMethod(key.Item1, method, count);
        if (m == IntPtr.Zero) throw new InvalidOperationException(type + "." + method + " unavailable");
        return _methods[key] = m;
    }

    internal bool Has(string type, string method, int count)
    {
        try { Method(type, method, count); return true; }
        catch (InvalidOperationException) { return false; }
    }

    /// <summary>The engine call in progress, if any: for telling where a frame stopped.</summary>
    internal static volatile string? Doing;

    internal IntPtr Call(string type, string method, IntPtr obj, params IntPtr[] args)
    {
        var found = Method(type, method, args.Length);
        Doing = method;
        var result = Rt.Invoke(found, obj, args);
        Doing = null;
        return result;
    }

    internal static T Value<T>(IntPtr boxed) where T : unmanaged => boxed == IntPtr.Zero ? default : *(T*)(boxed + 16);
    internal bool Flag(string type, string method, IntPtr obj) => Value<byte>(Call(type, method, obj)) != 0;
    internal bool Alive(IntPtr obj) => obj != IntPtr.Zero && Rt.IsAlive(obj);

    internal void Set<T>(string type, IntPtr obj, string property, T value) where T : unmanaged =>
        Call(type, "set_" + property, obj, (IntPtr)(&value));

    internal string Name(IntPtr obj) => Rt.ReadString(Call("Object", "get_name", obj)) ?? "";
    internal IntPtr TransformOf(IntPtr component) => Call("Component", "get_transform", component);
    internal IntPtr ObjectOf(IntPtr component) => Call("Component", "get_gameObject", component);
    internal Vector3 Position(IntPtr transform) => Value<Vector3>(Call("Transform", "get_position", transform));
    internal Quaternion Rotation(IntPtr transform) => Value<Quaternion>(Call("Transform", "get_rotation", transform));
    internal void Enable(IntPtr behaviour, bool on) => Set("Behaviour", behaviour, "enabled", (byte)(on ? 1 : 0));
    internal bool Enabled(IntPtr behaviour) => Flag("Behaviour", "get_enabled", behaviour);

    /// <summary>Places a transform on the ground plane facing a compass direction (radians, clockwise from +Z).</summary>
    internal void Place(IntPtr transform, Vector3 position, float yaw)
    {
        Set("Transform", transform, "position", position);
        Set("Transform", transform, "rotation", new Quaternion(0, MathF.Sin(yaw / 2), 0, MathF.Cos(yaw / 2)));
    }

    internal static float Yaw(Quaternion q) =>
        MathF.Atan2(2 * (q.X * q.Z + q.W * q.Y), 1 - 2 * (q.X * q.X + q.Y * q.Y));

    internal static Vector3 Forward(float yaw) => new(MathF.Sin(yaw), 0, MathF.Cos(yaw));
    internal static Vector3 Right(float yaw) => new(MathF.Cos(yaw), 0, -MathF.Sin(yaw));

    /// <summary>The shortest signed turn from one direction to another.</summary>
    internal static float Turn(float from, float to)
    {
        var d = (to - from) % MathF.Tau;
        if (d > MathF.PI) d -= MathF.Tau;
        if (d < -MathF.PI) d += MathF.Tau;
        return d;
    }

    internal IntPtr[] ComponentsBelow(IntPtr gameObject, string type)
    {
        byte inactive = 1;
        return Rt.ReadArray(Call("GameObject", "GetComponentsInChildren(System.Type,System.Boolean)", gameObject, Type(type), (IntPtr)(&inactive)));
    }

    /// <summary>
    /// What keeps hair and headwear on a character: scripts that copy the skeleton onto the part's own
    /// bones. They do it before a pose is changed here, so they are asked again afterwards.
    /// </summary>
    internal (IntPtr Script, IntPtr Copy)[] Followers(IntPtr gameObject)
    {
        var found = new List<(IntPtr, IntPtr)>();
        foreach (var script in ComponentsBelow(gameObject, "MonoBehaviour"))
        {
            if (!Alive(script)) continue;
            var kind = Rt.GetClass(script);
            if (!Rt.GetClassName(kind).EndsWith("TransformCopy", StringComparison.Ordinal)) continue;
            var copy = Rt.FindMethod(kind, "CopyTransforms()", 0);
            if (copy != IntPtr.Zero) found.Add((Keep(script), copy));
        }
        return found.ToArray();
    }

    internal void Follow((IntPtr Script, IntPtr Copy)[] followers)
    {
        foreach (var (script, copy) in followers)
            if (Alive(script) && Enabled(script)) Rt.Invoke(copy, script);
    }

    internal void Destroy(IntPtr obj)
    {
        if (Alive(obj)) Call("Object", "Destroy(UnityEngine.Object)", IntPtr.Zero, obj);
    }
}

/// <summary>Plays chosen animation clips on one character. The clips sit on a mixer in a playable graph of our
/// own, which takes the character's animator over for as long as the graph lives. Destroying the graph hands
/// the animator back to the game untouched.</summary>
internal sealed unsafe class Puppet : IDisposable
{
    internal sealed record Move(int Track, float From, float To, bool Loop, float Rate = 1);

    private readonly RoamEngine _e;
    private byte* _memory;
    private readonly int _count;
    private readonly float[] _weights, _targets;
    private readonly double[] _times;
    private Move _move;
    private Move? _after;
    private double _clock;
    private static bool? _boxedThis;
    internal readonly float[] Lengths;

    /// <summary>How long a blend to or from each clip takes, seconds. A clip that stands the character very
    /// differently from the others wants longer.</summary>
    internal readonly float[] Fades;

    /// <summary>True while one move is blending into another.</summary>
    internal bool Blending
    {
        get
        {
            for (var i = 0; i < _count; i++)
                if (_weights[i] != _targets[i]) return true;
            return false;
        }
    }

    // A struct in the game is used through a small block here: a blank header, the struct, a blank tail.
    // Depending on the engine version a struct's own methods want a pointer to the header or to the struct.
    private const int Slot = 48;
    private byte* Data(int index) => _memory + index * Slot + 16;
    private IntPtr This(int index) => (IntPtr)(_boxedThis == true ? Data(index) - 16 : Data(index));
    private const int Graph = 0, Output = 1, Mixer = 2, FirstClip = 3;

    /// <param name="fitFeet">For clips made on another body: the animator puts the feet where the clip
    /// has them on the ground, whatever the build of the character.</param>
    internal Puppet(RoamEngine e, IntPtr animator, IReadOnlyList<IntPtr> clips, Move start, bool fitFeet = false)
    {
        _e = e;
        _count = clips.Count;
        _weights = new float[_count];
        _targets = new float[_count];
        Lengths = new float[_count];
        Fades = new float[_count];
        _times = new double[_count];
        Array.Fill(Fades, .22f);
        _memory = (byte*)NativeMemory.AllocZeroed((nuint)((FirstClip + _count) * Slot));
        try
        {
            Store(Graph, e.Call("PlayableGraph", "Create(System.String)", IntPtr.Zero, e.Rt.NewString("OpenFairway")));
            _boxedThis ??= FindConvention();
            Store(Output, e.Call("AnimationPlayableOutput", "Create", IntPtr.Zero, (IntPtr)Data(Graph), e.Rt.NewString("roam"), animator));
            int inputs = _count, zero = 0;
            byte normalize = 0;
            Store(Mixer, e.Has("AnimationMixerPlayable", "Create", 3)
                ? e.Call("AnimationMixerPlayable", "Create", IntPtr.Zero, (IntPtr)Data(Graph), (IntPtr)(&inputs), (IntPtr)(&normalize))
                : e.Call("AnimationMixerPlayable", "Create", IntPtr.Zero, (IntPtr)Data(Graph), (IntPtr)(&inputs)));
            double still = 0;
            for (var i = 0; i < _count; i++)
            {
                Store(FirstClip + i, e.Call("AnimationClipPlayable", "Create", IntPtr.Zero, (IntPtr)Data(Graph), clips[i]));
                if (fitFeet)
                {
                    byte on = 1;
                    e.Call("AnimationClipPlayable", "SetApplyFootIK", This(FirstClip + i), (IntPtr)(&on));
                }
                Lengths[i] = RoamEngine.Value<float>(e.Call("AnimationClip", "get_length", clips[i]));
                var port = i;
                e.Call("PlayableGraph", "ConnectInternal", This(Graph), (IntPtr)Data(FirstClip + i), (IntPtr)(&zero), (IntPtr)Data(Mixer), (IntPtr)(&port));
                // Time is set by hand every frame, so a clip can loop over any part of itself.
                e.Call("PlayableHandle", "SetSpeed", This(FirstClip + i), (IntPtr)(&still));
            }
            e.Call("PlayableOutputHandle", "SetSourcePlayable", This(Output), (IntPtr)Data(Mixer), (IntPtr)(&zero));
            _move = start;
            _clock = start.From;
            _targets[start.Track] = 1;
            _weights[start.Track] = 1;
            for (var i = 0; i < _count; i++) Weight(i, _weights[i]);
            Time(start.Track, _clock);
            e.Call("PlayableGraph", "Play", This(Graph));
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void Store(int index, IntPtr boxed)
    {
        if (boxed == IntPtr.Zero) throw new InvalidOperationException("The animation graph could not be made");
        Buffer.MemoryCopy((void*)(boxed + 16), Data(index), 16, 16);
    }

    /// <summary>Asks the new graph whether it is valid, through each kind of pointer. Only the right kind says
    /// yes. The wrong one reads the blank header or tail, which is a null handle and safely answers no.</summary>
    private bool FindConvention()
    {
        if (_e.Flag("PlayableGraph", "IsValid", (IntPtr)Data(Graph))) return false;
        if (_e.Flag("PlayableGraph", "IsValid", (IntPtr)(Data(Graph) - 16))) return true;
        throw new InvalidOperationException("The animation graph cannot be driven in this build");
    }

    private void Weight(int track, float weight) =>
        _e.Call("PlayableHandle", "SetInputWeight(System.Int32,System.Single)", This(Mixer), (IntPtr)(&track), (IntPtr)(&weight));

    private void Time(int track, double time)
    {
        _times[track] = time;
        _e.Call("PlayableHandle", "SetTime", This(FirstClip + track), (IntPtr)(&time));
    }

    /// <summary>Sets the mix by hand, for a character whose clips are blended by its own logic instead of
    /// <see cref="Play"/> and <see cref="Update"/>: how much of each clip, and where in each clip.</summary>
    internal void Mix(ReadOnlySpan<float> weights, ReadOnlySpan<double> times)
    {
        if (_memory == null) return;
        for (var i = 0; i < _count; i++)
        {
            Time(i, times[i]);
            if (_weights[i] == weights[i]) continue;
            _weights[i] = _targets[i] = weights[i];
            Weight(i, weights[i]);
        }
    }

    internal Move Current => _move;
    internal bool Finished => !_move.Loop && _clock >= _move.To;

    /// <summary>Blends to a move. A move that does not loop runs once and is followed by <paramref name="after"/>.</summary>
    internal void Play(Move move, Move? after = null)
    {
        _after = after;
        if (move == _move) return;
        if (move.Track != _move.Track || !move.Loop) _clock = move.From;
        _move = move;
        for (var i = 0; i < _count; i++) _targets[i] = i == move.Track ? 1 : 0;
    }

    internal void Update(float dt)
    {
        if (_memory == null) return;
        _clock += dt * _move.Rate;
        if (_clock >= _move.To)
        {
            if (_move.Loop) _clock = _move.From + (_clock - _move.From) % Math.Max(.01, _move.To - _move.From);
            else if (_after != null) { var next = _after; _after = null; Play(next); }
            else _clock = _move.To;
        }
        Time(_move.Track, _clock);
        // A move that is fading out holds the pose it was left in. Left alone its clip would play on.
        for (var i = 0; i < _count; i++)
            if (i != _move.Track && _weights[i] > 0) Time(i, _times[i]);
        var fade = 0f;
        for (var i = 0; i < _count; i++)
            if (_weights[i] != _targets[i]) fade = Math.Max(fade, Fades[i]);
        for (var i = 0; i < _count; i++)
        {
            if (_weights[i] == _targets[i]) continue;
            var step = dt / fade;
            _weights[i] = _targets[i] > _weights[i] ? Math.Min(_targets[i], _weights[i] + step) : Math.Max(_targets[i], _weights[i] - step);
            Weight(i, _weights[i]);
        }
    }

    public void Dispose()
    {
        if (_memory == null) return;
        try
        {
            if (_boxedThis != null && *(IntPtr*)Data(Graph) != IntPtr.Zero) _e.Call("PlayableGraph", "Destroy", This(Graph));
        }
        catch (Exception) { }
        NativeMemory.Free(_memory);
        _memory = null;
    }

    /// <summary>Jumps within the current move, so characters sharing a clip do not move in step.</summary>
    internal void Seek(float fraction) => _clock = _move.From + (_move.To - _move.From) * Math.Clamp(fraction, 0, 1);
}
