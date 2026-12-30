using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

/// <summary>Somebody to walk up to. An NPC is a copy of the golfer's own in-game model in other colours,
/// animated with the game's own clips.</summary>
internal sealed class Npc
{
    internal string Name = "", Role = "";
    internal Vector3 Position;
    internal float Yaw, HomeYaw;
    internal IntPtr Object, Transform;
    internal Puppet Puppet = null!;
    internal bool Facing;
}

internal sealed record NpcLook(uint Shirt, uint Trousers, uint Hair, float Height = 1);
internal sealed record RoamDialog(string Speaker, string Role, string Text, (string Label, Action? Then)[] Options);

/// <summary>Free roaming on the course of a round that is under way. The round is paused: its camera is
/// borrowed, the golfer is steered on foot and people are placed around the tee. Dispose puts everything back
/// and the round carries on from the shot it was waiting for.</summary>
internal sealed unsafe class Roam : IDisposable
{
    internal const int Idle = 0, Walk = 1, Look = 2, Nod = 3, Wave = 4, Cheer = 5, Shake = 6, Swing = 7, Tracks = 8;

    /// <summary>Clip names per game. {G} is Male or Female. The first name that is loaded wins. Only the idle
    /// is required. The walk is a stretch of a longer clip that loops cleanly. A game that has no walk loaded
    /// during a round gets a gait made here in code instead.</summary>
    private sealed record Profile(float WalkFrom, float WalkTo, float Stride, string[][] Clips, bool Fitted = false);

    private static readonly Dictionary<string, Profile> Profiles = new()
    {
        ["pga2k21"] = new(.4f, 1.6f, 1.22f, new[]
        {
            new[] { "{G}_Driver&Iron_StandingIdle_01", "{G}_Putter_StandingIdle_01" },
            new[] { "{G}_Putter_Trans_Walk_GripHold_ToStanding_01", "{G}_Putter_Trans_Walk_ShaftHold_ToStanding_01" },
            new[] { "{G}_Driver_CasualIdle(lookAround)", "{G}_Putter_CasualIdle(lookAround)" },
            new[] { "{G}_Putter_React_Pos_Low_HeadNod_01" },
            new[] { "{G}_Putter_React_Neu_Low_QuickWaveToCrowd_01", "{G}_Putter_React_Neu_Low_WaveToCrowd_01" },
            new[] { "{G}_Putter_React_Pos_Low_MiniFistPump_01", "{G}_Putter_React_Pos_Med_StrongFistPump_01" },
            new[] { "{G}_LongIron_React(headShake)_01" },
            new[] { "{G}_Driver_PracticeSwing_01", "{G}_LongIron_PracticeSwing_01" },
        }),
        ["pga2k23"] = Later,
        ["pga2k25"] = Later,
    };

    private static Profile Later => new(0, 1, 1, Fitted: true, Clips: new[]
    {
        new[] { "Driver_StandingIdle", "Iron_StandingIdle", "Putter_StandingIdle" },
        Array.Empty<string>(),
        new[] { "Driver_BreakoutIdle_LookAdjustGrip", "Iron_BreakoutIdle_LookAdjustGrip" },
        new[] { "Iron_BreakoutIdle_LookAdjustGrip", "Putter_BreakoutIdle_Look" },
        new[] { "NPC_GenericBreakOut01", "Driver_BreakoutIdle_Shuffle" },
        new[] { "Driver_BreakoutIdle_Shuffle", "Iron_BreakoutIdle_Shuffle" },
        new[] { "Iron_BreakoutIdle_Shuffle", "Putter_BreakoutIdle_Shuffle" },
        new[] { "Driver_PracticeSwing", "Iron_PracticeSwing" },
    });

    private readonly RoamEngine _e;
    private readonly Profile _profile;
    private readonly IntPtr _body, _bodyObject, _animator, _positioning, _manager, _shotCamera, _camera, _terrain;
    private readonly IntPtr[] _clips = new IntPtr[Tracks];
    private readonly List<Npc> _people = new();
    private readonly List<IntPtr> _objects = new(), _materials = new(), _lines = new();
    private readonly Dictionary<uint, IntPtr> _paint = new();
    private readonly Puppet _me;
    private readonly Vector3 _origin;
    private readonly float _terrainBase, _teeLift, _downrange;
    private readonly int _layer;
    private readonly bool _managerWasOn, _shotCameraWasOn;
    private IntPtr _marker;
    private Vector3 _position, _eye;
    private float _yaw, _view, _spin;
    private bool _disposed, _leaving;
    private Npc? _partner;
    private Vector3 _talkSide, _focus;
    private readonly Vector3 _startEye;
    private readonly Quaternion _startAim, _startTurn;
    private readonly List<IntPtr> _solvers = new();
    private RoamDialog? _stashed;

    // A walk made in code, for games that load no walking clip during a round.
    private const int Joints = 7; // the humanoid bones from the hips to the feet
    private readonly IntPtr[] _bones = new IntPtr[Joints];
    private readonly Quaternion[] _rest = new Quaternion[Joints];
    private readonly Quaternion[] _bent = new Quaternion[Joints];
    private readonly bool _gaitOnly;
    private float _gait, _phase;

    internal readonly Random Random = new();
    internal RoamDialog? Dialog { get; private set; }
    internal Npc? Near { get; private set; }
    /// <summary>Goes up whenever what the interface shows has changed.</summary>
    internal int Version { get; private set; }
    internal Vector3? Target;
    internal Vector3 Position => _position;
    internal IReadOnlyList<Npc> People => _people;
    internal float WalkSpeed = 1.75f;
    internal const float Reach = 2.6f, Range = 70;

    /// <summary>The way a golfer stands to hit down the hole, as a turn from the hole's direction.</summary>
    internal float Address { get; }
    internal bool Female { get; }
    internal Puppet.Move IdleMove => new(Idle, 0, _me.Lengths[Idle], true);
    internal Puppet.Move Loop(int track) => new(track, 0, _me.Lengths[track], true);
    internal Puppet.Move Once(int track, float rate = 1) => new(track, 0, _me.Lengths[track], false, rate);

    /// <summary>The golfer of the round, standing at their ball with the shot camera on them.</summary>
    private static bool Find(RoamEngine e, out IntPtr model, out IntPtr animator, out IntPtr manager, out IntPtr shotCamera)
    {
        model = animator = manager = shotCamera = IntPtr.Zero;
        foreach (var player in e.Rt.FindObjectsOfType(e.Class("Player")))
        {
            if (!e.Alive(player)) continue;
            var candidate = e.Rt.GetField<IntPtr>(player, e.Rt.GetClass(player), "m_playerModel");
            if (!e.Alive(candidate) || !e.Flag("GameObject", "get_activeInHierarchy", e.ObjectOf(candidate))) continue;
            foreach (var a in e.ComponentsBelow(e.ObjectOf(candidate), "Animator"))
            {
                if (!e.Flag("Animator", "get_isHuman", a) || !e.Flag("GameObject", "get_activeInHierarchy", e.ObjectOf(a))) continue;
                model = candidate;
                animator = a;
                break;
            }
            if (animator != IntPtr.Zero) break;
        }
        if (animator == IntPtr.Zero) return false;
        manager = e.Rt.FindObjectsOfType(e.Class("CameraManager")).FirstOrDefault(e.Alive);
        if (manager == IntPtr.Zero) return false;
        shotCamera = e.Call("CameraManager", "get_CurrentCamera", manager);
        // Only the camera that waits for a shot. Not a flyover or a replay.
        return e.Alive(shotCamera) && e.Rt.GetClassName(e.Rt.GetClass(shotCamera)).Contains("PreShot");
    }

    internal static bool Ready(IGameRuntime rt)
    {
        try { return Find(new RoamEngine(rt), out _, out _, out _, out _); }
        catch (Exception) { return false; }
    }

    internal Roam(IGameRuntime rt, string game)
    {
        _e = new RoamEngine(rt);
        if (!Profiles.TryGetValue(game, out var profile)) throw new InvalidOperationException("No roaming profile for " + game);
        _profile = profile;
        if (!Find(_e, out var model, out _animator, out _manager, out _shotCamera)) throw new InvalidOperationException("The golfer is not on the course");
        _bodyObject = _e.ObjectOf(_animator);
        _body = _e.TransformOf(_animator);
        _layer = RoamEngine.Value<int>(_e.Call("GameObject", "get_layer", _bodyObject));
        _positioning = rt.FindObjectsOfType(_e.Class("PlayerAnimation")).FirstOrDefault(p => _e.Alive(p)
            && RoamEngine.Value<byte>(_e.Call("Transform", "IsChildOf", _body, _e.TransformOf(p))) != 0);
        if (_positioning == IntPtr.Zero) throw new InvalidOperationException("The golfer cannot be released");
        _camera = _e.ComponentsBelow(_e.ObjectOf(_manager), "Camera").FirstOrDefault(c => _e.Enabled(c));
        if (_camera == IntPtr.Zero) _camera = _e.Call("Camera", "get_main", IntPtr.Zero);
        if (!_e.Alive(_camera)) throw new InvalidOperationException("No camera to borrow");

        _origin = _position = _e.Position(_body);
        _startTurn = _e.Rotation(_body);
        _yaw = RoamEngine.Yaw(_startTurn);
        var cameraTransform = _e.TransformOf(_camera);
        _downrange = _view = RoamEngine.Yaw(_e.Rotation(cameraTransform));
        _eye = _startEye = _e.Position(cameraTransform);
        _startAim = _e.Rotation(cameraTransform);

        // The course is a terrain. Of those loaded, the one whose surface is at the golfer's feet.
        var best = float.MaxValue;
        foreach (var terrain in rt.FindObjectsOfType(_e.Class("Terrain")))
        {
            if (!_e.Alive(terrain)) continue;
            var basis = _e.Position(_e.TransformOf(terrain)).Y;
            var gap = MathF.Abs(Sample(terrain, _origin) + basis - _origin.Y);
            if (gap >= best) continue;
            (best, _terrain, _terrainBase) = (gap, terrain, basis);
        }
        if (_terrain == IntPtr.Zero || best > 3) throw new InvalidOperationException("No ground to walk on");
        _teeLift = _origin.Y - (Sample(_terrain, _origin) + _terrainBase);

        var names = new Dictionary<string, IntPtr>();
        foreach (var clip in rt.ReadArray(_e.Call("Resources", "FindObjectsOfTypeAll(System.Type)", IntPtr.Zero, _e.Type("AnimationClip"))))
            if (_e.Alive(clip)) names.TryAdd(_e.Name(clip), clip);
        // The first game names its animation set after the golfer. The later ones have none, and ask the model.
        var set = _e.Call("Animator", "get_runtimeAnimatorController", _animator);
        var controller = _e.Alive(set) ? _e.Name(set) : "";
        var leftHanded = controller.Contains("_LH", StringComparison.OrdinalIgnoreCase);
        Female = !controller.StartsWith("Male", StringComparison.OrdinalIgnoreCase);
        if (controller.Length == 0)
            try
            {
                var kind = rt.GetClass(model);
                Female = rt.GetField<int>(model, kind, "modelType") == 1;
                var choices = rt.GetField<IntPtr>(model, kind, "modelPrefs");
                leftHanded = choices != IntPtr.Zero && rt.GetField<int>(choices, rt.GetClass(choices), "handedness") == 1;
            }
            catch (Exception) { Female = false; }
        var first = Female ? "Female" : "Male";
        Address = leftHanded ? -MathF.PI / 2 : MathF.PI / 2;
        foreach (var gender in new[] { first, first == "Male" ? "Female" : "Male" })
        {
            for (var i = 0; i < Tracks; i++)
                _clips[i] = profile.Clips[i].Select(n => names.GetValueOrDefault(n.Replace("{G}", gender))).FirstOrDefault(c => c != IntPtr.Zero);
            if (_clips[Idle] != IntPtr.Zero) break;
        }
        if (_clips[Idle] == IntPtr.Zero) throw new InvalidOperationException("Standing animations are not loaded");
        _gaitOnly = _clips[Walk] == IntPtr.Zero;
        if (_gaitOnly)
            for (var i = 0; i < Joints; i++)
            {
                _bones[i] = _e.Call("Animator", "GetBoneTransform", _animator, (IntPtr)(&i));
                if (_bones[i] == IntPtr.Zero && i is >= 1 and <= 4) throw new InvalidOperationException("The golfer has no legs to walk on");
            }
        for (var i = 0; i < Tracks; i++) if (_clips[i] == IntPtr.Zero) _clips[i] = _clips[Idle];

        try
        {
            _me = new Puppet(_e, _animator, _clips, new Puppet.Move(Idle, 0, 1, true));
            _me.Play(IdleMove);
            _e.Set("PlayerAnimation", _positioning, "DisableAutoPositioning", (byte)1);
            // The later games also bend the arms and plant the feet for the shot. Away from the tee that
            // keeps the golfer reaching for the ball.
            if (_profile.Fitted)
                foreach (var script in _e.ComponentsBelow(_bodyObject, "MonoBehaviour"))
                {
                    if (!_e.Alive(script) || !_e.Enabled(script)) continue;
                    var kind = rt.GetClassName(rt.GetClass(script));
                    if (!kind.Contains("IK") && !kind.Contains("FootStability")) continue;
                    _e.Enable(script, false);
                    _solvers.Add(script);
                }
            _managerWasOn = _e.Enabled(_manager);
            _shotCameraWasOn = _e.Enabled(_shotCamera);
            _e.Enable(_manager, false);
            _e.Enable(_shotCamera, false);
            // The aim line of the shot that is waiting.
            foreach (var line in rt.FindObjectsOfType(_e.Class("LineRenderer")))
            {
                if (!_e.Alive(line) || !_e.Flag("Renderer", "get_enabled", line)) continue;
                _e.Set("Renderer", line, "enabled", (byte)0);
                _lines.Add(line);
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private float Sample(IntPtr terrain, Vector3 at) => RoamEngine.Value<float>(_e.Call("Terrain", "SampleHeight", terrain, (IntPtr)(&at)));

    /// <summary>Height of the course under a point. The tee box is built up a little, which fades out a few steps away.</summary>
    internal float Ground(Vector3 at)
    {
        var lift = _teeLift * Math.Clamp(1 - Vector3.Distance(new(at.X, 0, at.Z), new(_origin.X, 0, _origin.Z)) / 6, 0, 1);
        return Sample(_terrain, at) + _terrainBase + lift;
    }

    /// <summary>A point given as metres to the right of the tee and metres down the hole.</summary>
    internal Vector3 Spot(float right, float ahead)
    {
        var p = _origin + RoamEngine.Right(_downrange) * right + RoamEngine.Forward(_downrange) * ahead;
        p.Y = Ground(p);
        return p;
    }

    // ---- people and props ----------------------------------------------------------------------------------

    private static readonly string[] Cosmetic = { "TransformCopy", "Hair", "Cloth" };
    private static readonly string[] Body = { "head", "eye", "mouth", "cornea", "arm", "leg", "brow", "lash", "teeth", "tongue", "skin", "hand", "glove", "shoe", "club", "ball", "teeh", "capsule" };
    private static readonly string[] Tops = { "shirt", "polo", "jacket", "hoodie", "sweater", "vest", "upperbody", "torso", "pullover", "tee", "top" };
    private static readonly string[] Bottoms = { "pants", "shorts", "skirt", "skort", "trouser", "lowerbody", "jogger", "slacks" };

    private void Colour(IntPtr material, uint rgb)
    {
        var colour = new Vector4((rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255, 255) / 255;
        foreach (var property in new[] { "_Color", "_BaseColor" })
        {
            var name = _e.Rt.NewString(property);
            if (!RoamEngine.Value<bool>(_e.Call("Material", "HasProperty(System.String)", material, name))) continue;
            _e.Call("Material", "SetColor(System.String,UnityEngine.Color)", material, name, (IntPtr)(&colour));
        }
    }

    private void Dress(IntPtr gameObject, NpcLook look)
    {
        foreach (var renderer in _e.ComponentsBelow(gameObject, "Renderer"))
        {
            var shared = _e.Call("Renderer", "get_sharedMaterial", renderer);
            if (shared == IntPtr.Zero) continue;
            var name = _e.Name(renderer).ToLowerInvariant();
            var hair = _e.Name(_e.Call("Material", "get_shader", shared)).Contains("hair", StringComparison.OrdinalIgnoreCase)
                && !name.Contains("brow") && !name.Contains("lash") && !name.Contains("cap");
            uint? colour = hair ? look.Hair
                : Body.Any(name.Contains) ? null
                : Tops.Any(name.Contains) ? look.Shirt
                : Bottoms.Any(name.Contains) ? look.Trousers : null;
            if (colour == null) continue;
            var own = _e.Call("Renderer", "get_material", renderer);
            _materials.Add(own);
            Colour(own, colour.Value);
        }
    }

    /// <summary>Adds a person at a spot, facing the tee unless told otherwise.</summary>
    internal Npc Add(string name, string role, float right, float ahead, NpcLook look, float? facing = null)
    {
        var copy = _e.Call("Object", "Instantiate(UnityEngine.Object)", IntPtr.Zero, _bodyObject);
        if (copy == IntPtr.Zero) throw new InvalidOperationException("The golfer model could not be copied");
        _objects.Add(copy);
        // The copy must not run the golfer's own logic: no swing, no auto placing, no aim.
        // Scripts that only keep hair and cloth on the body stay on.
        foreach (var script in _e.ComponentsBelow(copy, "MonoBehaviour"))
        {
            var kind = _e.Rt.GetClassName(_e.Rt.GetClass(script));
            if (!Cosmetic.Any(kind.Contains)) _e.Enable(script, false);
        }
        var npc = new Npc { Name = name, Role = role, Object = copy, Transform = _e.Call("GameObject", "get_transform", copy), Position = Spot(right, ahead) };
        var away = _origin - npc.Position;
        npc.Yaw = npc.HomeYaw = facing is { } offset ? _downrange + offset : MathF.Atan2(away.X, away.Z);
        _e.Set("Transform", npc.Transform, "localScale", new Vector3(look.Height));
        _e.Place(npc.Transform, npc.Position, npc.Yaw);
        Dress(copy, look);
        var animator = _e.Call("GameObject", "GetComponent(System.Type)", copy, _e.Type("Animator"));
        npc.Puppet = new Puppet(_e, animator, _clips, IdleMove);
        npc.Puppet.Seek((float)Random.NextDouble());
        _people.Add(npc);
        return npc;
    }

    private IntPtr Paint(uint rgb)
    {
        if (_paint.TryGetValue(rgb, out var material)) return material;
        // A plain copy of a material the game already lights correctly on this course.
        // Clothing, and only what is drawn: the golfer also carries hidden helper shapes with a blank material.
        IntPtr source = IntPtr.Zero, spare = IntPtr.Zero;
        foreach (var renderer in _e.ComponentsBelow(_bodyObject, "Renderer"))
        {
            if (!_e.Flag("Renderer", "get_enabled", renderer)) continue;
            var worn = _e.Call("Renderer", "get_sharedMaterial", renderer);
            var name = _e.Name(renderer).ToLowerInvariant();
            if (worn == IntPtr.Zero || Body.Any(name.Contains)) continue;
            if (spare == IntPtr.Zero) spare = worn;
            if (!Tops.Any(name.Contains) && !Bottoms.Any(name.Contains)) continue;
            source = worn;
            break;
        }
        if (source == IntPtr.Zero) source = spare;
        if (source == IntPtr.Zero) throw new InvalidOperationException("No material for props");
        material = _e.Rt.NewObject(_e.Class("Material"), ".ctor(UnityEngine.Material)", source);
        foreach (var texture in new[] { "_MainTex", "_BaseColorMap", "_BaseMap", "_BumpMap", "_NormalMap" })
        {
            var name = _e.Rt.NewString(texture);
            if (RoamEngine.Value<bool>(_e.Call("Material", "HasProperty(System.String)", material, name)))
                _e.Call("Material", "SetTexture(System.String,UnityEngine.Texture)", material, name, IntPtr.Zero);
        }
        Colour(material, rgb);
        _materials.Add(material);
        return _paint[rgb] = material;
    }

    /// <summary>A small solid object: 0 sphere, 3 cube. Collisions are removed so it cannot disturb the round.</summary>
    internal IntPtr Prop(int shape, Vector3 at, Vector3 size, uint rgb)
    {
        var prop = _e.Call("GameObject", "CreatePrimitive", IntPtr.Zero, (IntPtr)(&shape));
        _objects.Add(prop);
        _e.Destroy(_e.Call("GameObject", "GetComponent(System.Type)", prop, _e.Type("Collider")));
        _e.Set("GameObject", prop, "layer", _layer);
        var renderer = _e.Call("GameObject", "GetComponent(System.Type)", prop, _e.Type("Renderer"));
        _e.Call("Renderer", "set_sharedMaterial", renderer, Paint(rgb));
        var transform = _e.Call("GameObject", "get_transform", prop);
        _e.Set("Transform", transform, "position", at);
        _e.Set("Transform", transform, "localScale", size);
        return prop;
    }

    internal void Show(IntPtr prop, bool visible)
    {
        if (_e.Alive(prop)) _e.Call("GameObject", "SetActive", prop, (IntPtr)(&visible));
    }

    // ---- talking -------------------------------------------------------------------------------------------

    internal void Say(Npc? who, string text, params (string Label, Action? Then)[] options)
    {
        if (who != null) { who.Facing = true; Partner(who); }
        Dialog = new RoamDialog(who?.Name ?? "", who?.Role ?? "", text, options.Length > 0 ? options : new (string, Action?)[] { ("CONTINUE", null) });
        Version++;
    }

    internal void Choose(int option)
    {
        if (Dialog is not { } dialog || option < 0 || option >= dialog.Options.Length) return;
        Version++;
        if (_leaving)
        {
            // Back to whatever conversation the question interrupted.
            _leaving = false;
            Dialog = _stashed;
            _stashed = null;
            if (option == 1) dialog.Options[1].Then?.Invoke();
            return;
        }
        Dialog = null;
        foreach (var npc in _people) npc.Facing = false;
        dialog.Options[option].Then?.Invoke();
    }

    /// <summary>Asks whether to walk off the job. Asking again takes the question back.</summary>
    internal void AskToLeave(Action leave)
    {
        if (_leaving) { Choose(0); return; }
        _leaving = true;
        _stashed = Dialog;
        Dialog = new RoamDialog("", "", "Leave the shift? You are not paid and no day is spent. The round carries on from the tee.",
            new (string, Action?)[] { ("KEEP WORKING", null), ("LEAVE", leave) });
        Version++;
    }

    internal void Bump() => Version++;

    // ---- every frame ---------------------------------------------------------------------------------------

    internal bool Alive => !_disposed && _e.Alive(_body) && _e.Alive(_camera);

    internal void Update(float dt, Vector2 move, float look)
    {
        _view += look * 2.2f * dt;
        var walking = false;
        if (Dialog == null && move.Length() > .15f)
        {
            if (move.Length() > 1) move = Vector2.Normalize(move);
            var heading = RoamEngine.Right(_view) * move.X + RoamEngine.Forward(_view) * move.Y;
            var next = _position + heading * WalkSpeed * dt;
            // People are solid, and the job stays around the tee.
            next = Clear(next);
            var out_ = new Vector2(next.X - _origin.X, next.Z - _origin.Z);
            if (out_.Length() > Range) { out_ = Vector2.Normalize(out_) * Range; next = new(_origin.X + out_.X, 0, _origin.Z + out_.Y); }
            next.Y = Ground(next);
            _position = next;
            _yaw += Math.Clamp(RoamEngine.Turn(_yaw, MathF.Atan2(heading.X, heading.Z)), -9 * dt, 9 * dt);
            // The camera drifts round behind the golfer unless it is being steered.
            if (look == 0) _view += RoamEngine.Turn(_view, _yaw) * Math.Min(1, .9f * dt);
            walking = true;
        }
        if (_gaitOnly) Stride(dt, walking);
        else
        {
            var stride = _profile.Stride / (_profile.WalkTo - _profile.WalkFrom);
            _me.Play(walking ? new Puppet.Move(Walk, _profile.WalkFrom, _profile.WalkTo, true, WalkSpeed / stride)
                : _me.Current.Loop || _me.Finished ? IdleMove : _me.Current);
            _me.Update(dt);
            _e.Place(_body, _position, _yaw);
        }

        Npc? near = null;
        var nearest = Reach;
        foreach (var npc in _people)
        {
            var away = _position - npc.Position;
            var distance = new Vector2(away.X, away.Z).Length();
            if (distance < nearest) (nearest, near) = (distance, npc);
            var wanted = npc.Facing || distance < Reach ? MathF.Atan2(away.X, away.Z) : npc.HomeYaw;
            if (npc.Puppet.Current.Track is Swing) wanted = npc.HomeYaw;
            var turn = Math.Clamp(RoamEngine.Turn(npc.Yaw, wanted), -4 * dt, 4 * dt);
            if (turn != 0) { npc.Yaw += turn; _e.Place(npc.Transform, npc.Position, npc.Yaw); }
            npc.Puppet.Update(dt);
        }
        if (Dialog != null) near = null;
        if (near != Near) { Near = near; Version++; }

        // Third person: behind and above, never below the ground.
        var want = _position - RoamEngine.Forward(_view) * 4.4f + new Vector3(0, 2.15f, 0);
        var aim = _position + new Vector3(0, 1.35f, 0);
        if (Dialog != null && _partner is { } partner)
        {
            // Both in frame from the side, held high so the conversation panel is clear of them.
            var middle = (_position + partner.Position) / 2;
            want = middle + _talkSide * 3.7f + new Vector3(0, 1.7f, 0);
            aim = middle + new Vector3(0, .8f, 0);
        }
        else if (_partner != null)
        {
            _partner = null;
            var back = _position - _eye;
            _view = MathF.Atan2(back.X, back.Z);
        }
        want.Y = Math.Max(want.Y, Ground(want) + .5f);
        var jump = Vector3.Distance(_eye, want) > 12 || _focus == default;
        _eye = jump ? want : Vector3.Lerp(_eye, want, Math.Min(1, (_partner != null ? 4 : 9) * dt));
        _focus = jump ? aim : Vector3.Lerp(_focus, aim, Math.Min(1, 7 * dt));
        var cameraTransform = _e.TransformOf(_camera);
        var focus = _focus;
        _e.Set("Transform", cameraTransform, "position", _eye);
        _e.Call("Transform", "LookAt(UnityEngine.Vector3)", cameraTransform, (IntPtr)(&focus));

        _spin += dt * 2.4f;
        if (Target is { } target)
        {
            _marker = _e.Alive(_marker) ? _marker : Prop(3, target, new Vector3(.13f), 0xF2B632);
            Show(_marker, true);
            var transform = _e.Call("GameObject", "get_transform", _marker);
            _e.Set("Transform", transform, "position", target + new Vector3(0, .12f * MathF.Sin(_spin * 1.3f), 0));
            _e.Set("Transform", transform, "rotation", Quaternion.CreateFromYawPitchRoll(_spin, .6155f, MathF.PI / 4));
        }
        else if (_marker != IntPtr.Zero) Show(_marker, false);
    }

    /// <summary>Walks the golfer by turning the leg and arm joints on top of the standing pose. This runs after
    /// the game has animated the frame, so the animator keeps running and each frame starts from its pose.</summary>
    private void Stride(float dt, bool walking)
    {
        _me.Play(_me.Current.Loop || _me.Finished ? IdleMove : _me.Current);
        _me.Update(dt);
        _gait = walking ? Math.Min(1, _gait + 5 * dt) : Math.Max(0, _gait - 5 * dt);
        if (_gait <= 0)
        {
            _phase = 0;
            _e.Place(_body, _position, _yaw);
            return;
        }
        _phase = (_phase + dt * MathF.Tau * WalkSpeed / 1.38f) % MathF.Tau;
        var side = RoamEngine.Right(_yaw);
        var up = Vector3.UnitY;
        void Bend(int bone, Vector3 axis, float degrees)
        {
            if (_bones[bone] == IntPtr.Zero) return;
            // A frame the animator skipped still holds the last bend. Then the pose under it is the one kept.
            var now = RoamEngine.Value<Quaternion>(_e.Call("Transform", "get_localRotation", _bones[bone]));
            if (Quaternion.Dot(now, _bent[bone]) is > .999999f or < -.999999f) _e.Set("Transform", _bones[bone], "localRotation", _rest[bone]);
            else _rest[bone] = now;
            var (angle, world) = (degrees * _gait, 0);
            _e.Call("Transform", "Rotate(UnityEngine.Vector3,System.Single,UnityEngine.Space)", _bones[bone], (IntPtr)(&axis), (IntPtr)(&angle), (IntPtr)(&world));
            _bent[bone] = RoamEngine.Value<Quaternion>(_e.Call("Transform", "get_localRotation", _bones[bone]));
        }
        // Turning about the golfer's right side: a positive angle swings a hanging limb back. Only the legs
        // move. The arms carry the club, which the game fits to the hands before this runs.
        for (var leg = 0; leg < 2; leg++)
        {
            var phase = _phase + leg * MathF.PI;
            var thigh = -24 * MathF.Sin(phase) - 3;
            var lift = Math.Max(0, MathF.Cos(phase));
            var knee = 6 + 52 * lift * lift;
            Bend(1 + leg, side, thigh);
            Bend(3 + leg, side, knee);
            Bend(5 + leg, side, -.55f * (thigh + knee));
        }
        _e.Place(_body, _position + up * (.018f * MathF.Cos(2 * _phase) - .018f) * _gait, _yaw);
    }
    /// <summary>Turns the golfer and a person to each other, for a conversation.</summary>
    internal void Face(Npc npc)
    {
        var away = npc.Position - _position;
        _yaw = MathF.Atan2(away.X, away.Z);
        npc.Facing = true;
        Partner(npc);
    }

    /// <summary>Frames a conversation from the side the camera is already on.</summary>
    private void Partner(Npc npc)
    {
        if (_partner == npc) return;
        _partner = npc;
        var along = npc.Position - _position;
        var side = Vector3.Normalize(new Vector3(along.Z, 0, -along.X));
        _talkSide = Vector3.Dot(_eye - _position, side) < 0 ? -side : side;
    }

    internal void Jump(Vector3 to)
    {
        to = Clear(to);
        _position = new Vector3(to.X, Ground(to), to.Z);
    }

    /// <summary>The nearest spot to this one that is not inside a person.</summary>
    private Vector3 Clear(Vector3 spot)
    {
        foreach (var npc in _people)
        {
            var gap = new Vector2(spot.X - npc.Position.X, spot.Z - npc.Position.Z);
            if (gap.Length() >= .75f) continue;
            gap = gap.Length() > .001f ? Vector2.Normalize(gap) * .75f : new Vector2(.75f, 0);
            spot = new(npc.Position.X + gap.X, spot.Y, npc.Position.Z + gap.Y);
        }
        return spot;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        void Try(Action action) { try { action(); } catch (Exception) { } }
        foreach (var npc in _people) Try(() => npc.Puppet.Dispose());
        Try(() => _me?.Dispose());
        foreach (var o in _objects) Try(() => _e.Destroy(o));
        foreach (var m in _materials) Try(() => _e.Destroy(m));
        // Hand the golfer and the camera back. The game puts both where the shot needs them.
        foreach (var solver in _solvers) Try(() => { if (_e.Alive(solver)) _e.Enable(solver, true); });
        Try(() =>
        {
            if (!_e.Alive(_body)) return;
            _e.Set("Transform", _body, "position", _origin);
            _e.Set("Transform", _body, "rotation", _startTurn);
        });
        Try(() => { if (_e.Alive(_positioning)) _e.Set("PlayerAnimation", _positioning, "DisableAutoPositioning", (byte)0); });
        Try(() =>
        {
            // Back where the shot camera was, so the game does not have to glide there.
            var cameraTransform = _e.TransformOf(_camera);
            _e.Set("Transform", cameraTransform, "position", _startEye);
            _e.Set("Transform", cameraTransform, "rotation", _startAim);
        });
        foreach (var line in _lines) Try(() => { if (_e.Alive(line)) _e.Set("Renderer", line, "enabled", (byte)1); });
        Try(() => { if (_e.Alive(_shotCamera) && _shotCameraWasOn) _e.Enable(_shotCamera, true); });
        Try(() => { if (_e.Alive(_manager) && _managerWasOn) _e.Enable(_manager, true); });
    }
}

/// <summary>Keyboard and gamepad for roaming, read from the system because the game's own input is blocked.</summary>
internal static class RoamInput
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Pad { public uint Packet; public ushort Buttons; public byte LT, RT; public short X, Y, RX, RY; }
    [DllImport("xinput1_4.dll")] private static extern uint XInputGetState(uint index, out Pad state);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr window, out uint pid);

    private static bool _padMissing;

    /// <summary>Test hook for the developer console: "x,y,look,interact,choice" held until changed, empty to clear.</summary>
    internal static (Vector2 Move, float Look, bool Interact, int Choice)? Forced;

    internal static (Vector2 Move, float Look, bool Interact, int Choice) Read()
    {
        if (Forced is { } forced) return forced;
        GetWindowThreadProcessId(GetForegroundWindow(), out var pid);
        if (pid != Environment.ProcessId) return default;
        static int Key(int k) => (GetAsyncKeyState(k) & 0x8000) != 0 ? 1 : 0;
        var move = new Vector2(Key('D') - Key('A'), Key('W') - Key('S'));
        float look = Key(0x27) - Key(0x25);
        var interact = Key('E') + Key(0x0D) + Key(0x20) != 0;
        var choice = 0;
        for (var i = 1; i <= 4; i++) if (Key('0' + i) != 0 || Key(0x60 + i) != 0) choice = i;
        if (_padMissing) return (move, look, interact, choice);
        try
        {
            if (XInputGetState(0, out var pad) == 0)
            {
                var stick = new Vector2(pad.X, pad.Y) / 32767;
                if (stick.Length() > .23f) move += stick;
                if (Math.Abs(pad.RX) > 9000) look += pad.RX / 32767f;
                interact |= (pad.Buttons & 0x5000) != 0; // A or X
            }
        }
        catch (Exception e) when (e is DllNotFoundException or EntryPointNotFoundException) { _padMissing = true; }
        return (move, look, interact, choice);
    }
}
