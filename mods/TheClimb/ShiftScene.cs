using System;
using System.Collections.Generic;
using System.Numerics;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

/// <summary>A small stage in the running Unity scene. All geometry is made from engine primitives.
/// A dedicated camera sees just the stage. The game's cameras and lights are left alone.</summary>
internal sealed unsafe class ShiftScene : IDisposable
{
    private readonly IGameRuntime _rt;
    private readonly Dictionary<string, IntPtr> _classes = new();
    private readonly Dictionary<(IntPtr, string, int), IntPtr> _methods = new();
    private readonly Dictionary<int, IntPtr> _paint = new();
    private IntPtr _root, _stage, _shader;
    private IntPtr _colliderClass;
    private bool _unlit;
    internal IntPtr Player, Left, Right, Marker, Parcel, Ball;
    internal readonly List<IntPtr> Targets = new();
    internal readonly List<IntPtr> Clubs = new();
    internal IntPtr Aim, Rings, Caddy;
    private const int Layer = 28;
    private const int Pine = 0x175449, Spruce = 0x287462, White = 0xFFF5DC, Gold = 0xFFB536,
        Coral = 0xEB6143, Ink = 0x172D43, Wood = 0x965338;
    public ShiftScene(IGameRuntime rt) => _rt = rt;

    private IntPtr Class(string name)
    {
        if (!_classes.TryGetValue(name, out var k))
        {
            k = _rt.FindClass("UnityEngine.CoreModule", "UnityEngine", name);
            if (k == IntPtr.Zero) throw new InvalidOperationException(name + " unavailable");
            _classes[name] = k;
        }
        return k;
    }

    private IntPtr Call(string type, string method, IntPtr obj, params IntPtr[] args)
    {
        var key = (Class(type), method, args.Length);
        if (!_methods.TryGetValue(key, out var m))
        {
            m = _rt.FindMethod(key.Item1, method, args.Length);
            if (m == IntPtr.Zero) throw new InvalidOperationException(type + "." + method + " unavailable");
            _methods.Add(key, m);
        }
        return _rt.Invoke(m, obj, args);
    }

    private void Set<T>(string type, IntPtr obj, string field, T value) where T : unmanaged =>
        Call(type, "set_" + field, obj, (IntPtr)(&value));
    internal void Move(IntPtr t, Vector3 p) => Set("Transform", t, "localPosition", p);
    internal void Turn(IntPtr t, float yaw, float pitch = 0, float roll = 0) =>
        Set("Transform", t, "localRotation", Quaternion.CreateFromYawPitchRoll(yaw, pitch, roll));
    private IntPtr Empty() => _rt.NewObject(Class("GameObject"), ".ctor(System.String)", _rt.NewString("OpenFairway Shift"));
    private IntPtr Place(IntPtr go, IntPtr parent, Vector3 position)
    {
        var t = Call("GameObject", "get_transform", go);
        byte keep = 0;
        Call("Transform", "SetParent(UnityEngine.Transform,System.Boolean)", t, parent, (IntPtr)(&keep));
        Set("GameObject", go, "layer", Layer);
        Move(t, position);
        return t;
    }
    private IntPtr Material(int rgb)
    {
        if (_paint.TryGetValue(rgb, out var mat)) return mat;
        mat = _rt.NewObject(Class("Material"), ".ctor(UnityEngine.Shader)", _shader);
        _paint.Add(rgb, mat);
        var color = new Vector4(rgb >> 16, rgb >> 8 & 255, rgb & 255, 255) / 255;
        if (_unlit)
        {
            Set("Material", mat, "color", color);
            int write = 1;
            Call("Material", "SetInt(System.String,System.Int32)", mat, _rt.NewString("_ZWrite"), (IntPtr)(&write));
            Set("Material", mat, "renderQueue", 3000);
            return mat;
        }
        Set("Material", mat, "color", color * new Vector4(.76f,.76f,.76f,1));
        float gloss = .08f;
        Call("Material", "SetFloat(System.String,System.Single)", mat, _rt.NewString("_Glossiness"), (IntPtr)(&gloss));
        // A little self illumination keeps the palette legible at dusk in the host menu.
        var glow = color * color * .22f;
        Call("Material", "EnableKeyword(System.String)", mat, _rt.NewString("_EMISSION"));
        Call("Material", "SetColor(System.String,UnityEngine.Color)", mat, _rt.NewString("_EmissionColor"), (IntPtr)(&glow));
        return mat;
    }

    private IntPtr Part(int primitive, IntPtr parent, Vector3 pos, Vector3 size, int color)
    {
        var go = Call("GameObject", "CreatePrimitive", IntPtr.Zero, (IntPtr)(&primitive));
        if (go == IntPtr.Zero) throw new InvalidOperationException("Primitive creation failed");
        var t = Place(go, parent, pos);
        Set("Transform", t, "localScale", size);
        // No physics queries or collisions from the host should hit the practice grounds.
        var collider = _colliderClass == IntPtr.Zero ? IntPtr.Zero : Call("GameObject", "GetComponent(System.Type)", go, _rt.GetTypeObject(_colliderClass));
        if (collider != IntPtr.Zero) Call("Object", "Destroy(UnityEngine.Object)", IntPtr.Zero, collider);
        var renderer = Call("GameObject", "GetComponent(System.Type)", go, _rt.GetTypeObject(Class("Renderer")));
        Call("Renderer", "set_sharedMaterial", renderer, Material(color));
        return t;
    }

    private IntPtr Box(Vector3 p, Vector3 size, int color) => Part(3, _stage, p, size, color);
    private void Shadow(float x, float z, float size) =>
        Part(2, _stage, new(x + .14f, .028f, z + .12f), new(size, .01f, size * .72f), 0x32674A);

    private IntPtr Person(Vector3 at, int shirt, int skin, bool player = false)
    {
        var body = Place(Empty(), _stage, at);
        if (!player) Shadow(at.X, at.Z, 1.2f);
        Part(3, body, new(0, 1, 0), new(.55f, .64f, .36f), shirt);
        Part(3, body, new(0, .75f, 0), new(.56f, .08f, .38f), Ink);
        Part(0, body, new(0, 1.57f, 0), new(.5f, .55f, .49f), skin);
        Part(0, body, new(0, 1.77f, 0), new(.56f, .29f, .55f), player ? Gold : White);
        Part(3, body, new(0, 1.72f, .22f), new(.48f, .06f, .33f), player ? Gold : White);
        foreach (var side in new[] { -1, 1 })
        {
            Part(0, body, new(side * .10f, 1.58f, .224f), new(.045f, .064f, .045f), Ink);
            Part(3, body, new(side * .35f, 1.16f, 0), new(.16f, .25f, .28f), shirt);
            Part(3, body, new(side * .35f, .87f, .04f), new(.14f, .37f, .18f), skin);
            var hip = Place(Empty(), body, new(side * .15f, .73f, 0));
            Part(3, hip, new(0, -.32f, 0), new(.22f, .62f, .25f), Ink);
            Part(3, hip, new(0, -.63f, .06f), new(.24f, .16f, .4f), White);
            if (player) { if (side < 0) Left = hip; else Right = hip; }
        }
        if (!player) Turn(body, MathF.PI);
        return body;
    }

    private IntPtr Club(IntPtr parent, int tier, int kind)
    {
        var grip = Place(Empty(), parent, new(.36f,.86f,.09f));
        int trim = tier switch { 1 => 0x51CBC1, 2 => 0xEB8950, 3 => Gold, _ => 0xADB6BC };
        Part(3, grip, new(0,-.36f,0), new(.055f,.81f,.055f), White);
        Part(3, grip, new(0,-.1f,0), new(.09f,.26f,.09f), Ink);
        Part(kind == 0 ? 0 : 3, grip, new(.10f,-.75f,0),
            kind switch { 0 => new(.38f,.22f,.31f), 3 => new(.37f,.12f,.10f), _ => new(.30f,.17f,.12f) }, trim);
        Part(3, grip, new(0,-.25f,0), new(.10f,.09f,.10f), trim);
        return grip;
    }

    internal void PreparePractice(int[] tiers)
    {
        Set("Transform", Marker, "localScale", new Vector3(.52f,.018f,.52f));
        Move(Player, new(-.48f,0,-5.1f));
        for (int i = 0; i < 4; i++) Clubs.Add(Club(Player, tiers[i], i));
        Aim = Place(Empty(), _stage, new(0,0,-5));
        for (int i = 1; i <= 9; i++)
            Part(2, Aim, new(0,.05f,i*.38f), new(.10f,.01f,.10f), White);
        Rings = Place(Empty(), _stage, Vector3.Zero);
        for (int i = 0; i < 3; i++)
        {
            float width = 3.6f - i * 1.2f;
            Part(2, Rings, new(0,.04f+i*.025f,0), new(width,.01f,width), i == 0 ? Coral : i == 1 ? White : Gold);
        }
        Caddy = Person(new(-2,0,-5), Coral, 0x854831);
    }

    internal void Build(string job, Vector2[] stops, string game)
    {
        // The HDRP menu cameras do not light Standard materials. Use an unlit,
        // depth-writing pass there so the stage needs no changes to the host lights.
        _unlit = game != "pga2k21";
        _shader = Call("Shader", "Find", IntPtr.Zero, _rt.NewString(_unlit ? "Hidden/Internal-Colored" : "Standard"));
        if (_shader == IntPtr.Zero) throw new InvalidOperationException("No supported scene material");
        _colliderClass = _rt.FindClass("UnityEngine.PhysicsModule", "UnityEngine", "Collider");
        _root = Empty();
        _stage = Call("GameObject", "get_transform", _root);
        Move(_stage, new(350, 140, 350));
        var eye = Empty();
        var mount = Place(eye, _stage, new(0, 18, -15.3f));
        Turn(mount, 0, MathF.PI / 4);
        var camera = Call("GameObject", "AddComponent(System.Type)", eye, _rt.GetTypeObject(Class("Camera")));
        Set("Camera", camera, "orthographic", (byte)1);
        Set("Camera", camera, "orthographicSize", 8.9f);
        Set("Camera", camera, "depth", 1000f);
        Set("Camera", camera, "cullingMask", 1 << Layer);
        Set("Camera", camera, "clearFlags", 2);
        Set("Camera", camera, "farClipPlane", 64f);
        Set("Camera", camera, "backgroundColor", new Vector4(.15f,.33f,.30f,1));

        Box(new(0,-.24f,0), new(40,.4f,32), Pine);
        for (int i = -6; i <= 6; i++)
            Box(new(i * 2,-.1f,0), new(2,.2f,17), i % 2 == 0 ? 0x3D7C51 : 0x346F49);
        Box(new(0,.01f,7.8f), new(26,.02f,1.45f), 0xD9BE8D);
        for (int i = -6; i <= 6; i++)
        {
            var z = i % 2 == 0 ? 10 : 11;
            Tree(2 * i, z, i % 3 == 0 ? 1.3f : 1);
            if (i % 2 == 0) { Tree(-13, i * 1.5f, 1); Tree(13, i * 1.5f, 1.2f); }
        }
        // Timber clubhouse, glass frontage, striped awning and starter's desk.
        Box(new(0,1.25f,8.7f), new(8,2.5f,2), Wood);
        Box(new(0,2.65f,8.6f), new(8.8f,.35f,3.2f), Ink);
        for (int i = -3; i <= 3; i++)
        {
            Box(new(i,1.25f,7.65f), new(.85f,1.55f,.13f), 0x89C3C5);
            Box(new(i,2.24f,7), new(1,.14f,1.55f), i % 2 == 0 ? White : Coral);
        }
        Box(new(0,.52f,5.9f), new(4,1,1), Wood);
        Box(new(0,1.05f,5.9f), new(4.2f,.1f,1.1f), White);
        Person(new(0,0,6.8f), Coral, 0xA76748);
        for (int i = 0; i < stops.Length; i++)
        {
            var p = new Vector3(stops[i].X,0,stops[i].Y);
            if (job == "practice") break;
            if (job == "range")
            {
                Shadow(p.X, p.Z, .85f);
                Targets.Add(Part(0, _stage, p + new Vector3(0,.32f,0), new(.62f), White));
            }
            else
            {
                Box(p + new Vector3(0,.015f,0), new(2,.03f,1.2f), Spruce);
                Targets.Add(Person(p, i % 2 == 0 ? Coral : 0x3979CC, i == 0 ? 0x854831 : 0xE5A471));
                if (job == "coach")
                {
                    Clubs.Add(Club(Targets[i], i + 1, 1));
                    Turn(Targets[i], 0);
                    var flag = p + new Vector3(0,0,5);
                    Part(2, _stage, flag + new Vector3(0,.04f,0), new(2,.02f,2), 0xAACF66);
                    Box(flag + new Vector3(0,1,0), new(.06f,2,.06f), White);
                    Box(flag + new Vector3(.35f,1.8f,0), new(.68f,.44f,.07f), Coral);
                }
            }
        }
        // Painted practice lines, distance markers and a split rail fence.
        foreach (var side in new[] { -1, 1 })
        {
            for (int i = -3; i <= 3; i++)
            {
                Box(new(side * 11.85f,.46f,i*2.4f), new(.16f,.92f,.16f), Wood);
                Box(new(side * 11.85f,.96f,i*2.4f), new(.19f,.12f,.19f), White);
                Box(new(side * 10.9f,.021f,i*2.4f), new(.5f,.03f,.08f), White);
            }
            Box(new(side * 11.85f,.56f,0), new(.1f,.18f,14.6f), Wood);
            Box(new(side * 10.65f,.021f,0), new(.05f,.03f,14.4f), White);
            for (int i = 0; i < 3; i++)
            {
                var x = side * (3.1f + i * 2.8f);
                Box(new(x,.021f,-6), new(2.2f,.04f,1.6f), Pine);
                Box(new(x,.05f,-6.62f), new(1.9f,.03f,.07f), White);
                Part(2, _stage, new(x+.82f,.24f,-5.7f),new(.4f,.22f,.4f),Ink);
                for(int j=0;j<3;j++) Part(0,_stage,new(x+.7f+j*.115f,.49f,-5.7f),new(.15f),White);
            }
            Person(new(side*9,0,6.6f),side==1 ? Gold : White,0xBE815A);
        }
        Player = Person(new(0,0,-4), 0x177797, 0xC47A51, true);
        Marker = Part(2, _stage, new(0,.06f,0), new(1.5f,.018f,1.5f), Gold);
        Parcel = Part(3, Player, new(0,-10,0), new(.66f,.45f,.42f), Gold);
        Ball = Part(0, _stage, new(0,-10,0), new(.34f), White);
    }

    private void Tree(float x, float z, float scale)
    {
        Box(new(x,1,z), new(.38f,2,.38f), Wood);
        Part(0, _stage, new(x,2,z), new Vector3(2.1f,2.9f,2.1f) * scale, Pine);
        Part(0, _stage, new(x-.35f,2.8f,z), new Vector3(1.65f,2,1.65f) * scale, Spruce);
    }

    public void Dispose()
    {
        if (_root != IntPtr.Zero && _rt.IsAlive(_root)) Call("Object", "Destroy(UnityEngine.Object)", IntPtr.Zero, _root);
        _root = IntPtr.Zero;
        foreach (var mat in _paint.Values)
            if (_rt.IsAlive(mat)) Call("Object", "Destroy(UnityEngine.Object)", IntPtr.Zero, mat);
        _paint.Clear();
    }
}
