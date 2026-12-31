using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenFairway.Mods.Climb;

namespace OpenFairway.Mods.Immersive;

/// <summary>A golf cart to drive between shots. The model is one of the game's own: the carts that course
/// designers place as scenery. It is taken from the game's data in memory, as the game does for a course that
/// has one, and driven here as a four-wheeled vehicle: the wheels follow the ground, and the body rides on
/// springs over them. It dips when the brake goes on, sits back when it pulls away, leans out of a bend, rocks
/// when somebody gets in, and shakes over rough ground.</summary>
internal sealed unsafe class Cart
{
    private readonly RoamEngine _e;
    private readonly IntPtr _object, _transform;
    private float _steer;
    private bool _placed;
    // The wheels: the plane through where the four stand. Height of its middle, nose up, left side up.
    private float _wheelHeight, _wheelPitch, _wheelRoll;
    // The body on its springs, the same three measures, and how fast each changes.
    private float _height, _pitch, _roll, _heightRate, _pitchRate, _rollRate;
    private float _shown;               // the height the model is drawn at
    private float _pull, _side;         // what the driver feels: metres a second squared ahead, and to the right

    /// <summary>How rough the ground under the wheels is: metres of bump, 0 for a lawn.</summary>
    internal float Roughness;
    /// <summary>True with somebody on the driver's seat: their weight is on the springs of that side.</summary>
    internal bool Aboard;
    /// <summary>How hard the wheel is turned, -1 to 1 of all the way, to the right above zero.</summary>
    internal float Steering => _steer / Lock;
    /// <summary>What a body in the cart is pushed by: metres a second squared ahead and to the right. Braking
    /// is below zero ahead, a bend to the right is above zero to the right.</summary>
    internal (float Ahead, float Right) Push => (_pull, _side);

    private const float Lock = .55f;

    /// <summary>Test hook: what the springs do each frame. Seconds, speed, wheel, pull, push, then how far the
    /// body is off the wheels: degrees nose up, degrees left side up, centimetres up; and the slope.</summary>
    internal static System.Text.StringBuilder? Trace;

    /// <summary>The middle of the cart, on the ground.</summary>
    internal Vector3 Position { get; private set; }
    internal float Yaw { get; private set; }
    /// <summary>Metres a second, backwards below zero.</summary>
    internal float Speed { get; private set; }
    internal Quaternion Turn { get; private set; } = Quaternion.Identity;

    internal const float Wheelbase = 1.62f, Track = .96f, Nose = 1.35f, Fast = 9.5f, Rough = 6.2f, Slow = 4.2f, Back = 2.6f;

    /// <summary>Where the driver's root goes, in the cart's own space: right, up, ahead. The numbers can be
    /// changed from the developer tools to fit a model.</summary>
    internal static Vector3 Seat = new(-.30f, .20f, .12f);

    internal bool Alive => _e.Alive(_object) && _e.Alive(_transform);

    private Cart(RoamEngine e, IntPtr cart)
    {
        _e = e;
        _object = e.Keep(cart);
        _transform = e.Keep(e.Call("GameObject", "get_transform", cart));
    }

    // The game's name for the bundle its course scenery is in, and the cart in it that was found.
    private const string Scenery = "coursegenerator";
    private static string? _asset;
    private static bool _none;
    private static int _failed;

    // Roofed and plain first: the kind most courses hire out.
    private static readonly string[] Known =
    {
        "GolfCart02_WhitePrefab", "GolfCart02_CreamPrefab", "GolfCart02_GreenPrefab", "GolfCart01_WhitePrefab", "GolfCart01_CreamPrefab",
        "GolfCart01_GreenPrefab", "GolfCartPrefab",
    };
    private static readonly string[] Liked = { "golfcart02_white", "golfcart02", "golfcart01_white", "golfcart01", "golfcartprefab", "golfcart" };

    /// <summary>The game's name for a cart in its scenery: one of those its games are known to have, or
    /// failing that whatever it lists that is called a golf cart.</summary>
    private static string Find(RoamEngine e, IntPtr bundle)
    {
        if (e.Has("AssetBundle", "Contains", 1))
            foreach (var known in Known)
                if (RoamEngine.Value<byte>(e.Call("AssetBundle", "Contains", bundle, e.Rt.NewString(known))) != 0) return known;
        if (e.Has("AssetBundle", "GetAllAssetNames", 0))
        {
            var names = e.Rt.ReadArray(e.Call("AssetBundle", "GetAllAssetNames", bundle))
                .Select(n => e.Rt.ReadString(n) ?? "").Where(n => n.Contains("golfcart") && !n.Contains("sign")).ToList();
            var found = Liked.Select(like => names.FirstOrDefault(n => System.IO.Path.GetFileName(n).StartsWith(like, StringComparison.Ordinal))).FirstOrDefault(n => n != null);
            if (found != null) return found;
        }
        throw new NotSupportedException("the game has no golf cart");
    }

    /// <summary>A cart of the game's, or nothing when this game or build has none to give.</summary>
    internal static Cart? Make(RoamEngine e, Action<string> note)
    {
        if (_none) return null;
        try
        {
            var bundle = IntPtr.Zero;
            foreach (var open in e.Rt.ReadArray(e.Call("Resources", "FindObjectsOfTypeAll(System.Type)", IntPtr.Zero, e.Type("AssetBundle"))))
                if (e.Alive(open) && e.Name(open) == Scenery) { bundle = open; break; }
            if (bundle == IntPtr.Zero) throw new InvalidOperationException("the course scenery is not loaded");
            _asset ??= Find(e, bundle);
            var asset = e.Has("AssetBundle", "LoadAsset_Internal", 2)
                ? e.Call("AssetBundle", "LoadAsset_Internal", bundle, e.Rt.NewString(_asset), e.Type("Object"))
                : e.Call("AssetBundle", "LoadAsset(System.String,System.Type)", bundle, e.Rt.NewString(_asset), e.Type("Object"));
            if (!e.Alive(asset)) throw new InvalidOperationException("the cart could not be read");
            // Scenery is described by a small record that names the model.
            var prefab = asset;
            var kind = e.Rt.GetClass(asset);
            if (!e.Rt.GetClassName(kind).EndsWith("GameObject", StringComparison.Ordinal))
            {
                try { prefab = e.Rt.GetField<IntPtr>(asset, kind, "prefab"); }
                catch (Exception) { prefab = IntPtr.Zero; }
            }
            if (!e.Alive(prefab)) throw new InvalidOperationException("the cart has no model");
            var made = e.Call("Object", "Instantiate(UnityEngine.Object)", IntPtr.Zero, prefab);
            if (!e.Alive(made)) throw new InvalidOperationException("the cart could not be made");
            // Nothing of the cart may get in the way of a ball, or run logic meant for the course designer.
            foreach (var collider in e.ComponentsBelow(made, "Collider")) e.Destroy(collider);
            foreach (var script in e.ComponentsBelow(made, "MonoBehaviour"))
                if (e.Alive(script)) e.Enable(script, false);
            _failed = 0;
            note("Golf cart: " + System.IO.Path.GetFileNameWithoutExtension(_asset));
            return new Cart(e, made);
        }
        catch (Exception x)
        {
            // A game without a cart will not grow one. Anything else may be this course or this moment.
            _none = x is NotSupportedException || ++_failed >= 3;
            note("No golf cart this time, walking: " + x.Message);
            return null;
        }
    }

    internal void Remove() => _e.Destroy(_object);

    internal void Show(bool visible)
    {
        if (Alive) _e.Call("GameObject", "SetActive", _object, (IntPtr)(&visible));
    }

    /// <summary>Stands the cart somewhere, still.</summary>
    internal void Park(Vector3 at, float yaw, Func<Vector3, float> ground)
    {
        (Position, Yaw, Speed, _steer, _placed) = (at, yaw, 0, 0, false);
        Settle(0, 0, 0, ground);
    }

    /// <summary>Where somebody getting out on one side stands: -1 the driver's side, 1 the other.</summary>
    internal Vector3 Beside(float side) => Position + RoamEngine.Right(Yaw) * (1.25f * side) + RoamEngine.Forward(Yaw) * -.2f;

    /// <summary>Where the driver's root is, in the world.</summary>
    internal Vector3 Driver => Vector3.Transform(Seat, Turn) + new Vector3(Position.X, _shown, Position.Z);

    /// <summary>Where the driver stands on the ground to get in, and comes to stand getting out: beside the
    /// seat, a step away from the cart.</summary>
    internal Vector3 Door => Position + RoamEngine.Right(Yaw) * (Seat.X - .8f) + RoamEngine.Forward(Yaw) * Seat.Z;

    /// <summary>The height of the cart's floor if a point is over it, or nothing.</summary>
    internal float? Floor(Vector3 at)
    {
        var gap = at - Position;
        float along = Vector3.Dot(gap, RoamEngine.Forward(Yaw)), across = Vector3.Dot(gap, RoamEngine.Right(Yaw));
        if (MathF.Abs(across) > .64f || along < -.3f || along > .85f) return null;
        // The floor tips with the body.
        return _shown + Seat.Y + along * MathF.Tan(_pitch) - across * MathF.Tan(_roll);
    }

    /// <param name="throttle">1 ahead, -1 back.</param>
    /// <param name="wheel">1 hard right, -1 hard left.</param>
    /// <param name="free">True if the cart may be at a spot.</param>
    /// <returns>False if the cart was stopped by something in its way.</returns>
    internal bool Drive(float dt, float throttle, float wheel, float top, Func<Vector3, float> ground, Func<Vector3, Vector3, bool> free)
    {
        var before = Speed;
        var want = throttle > .05f ? top * throttle : throttle < -.05f ? Back * throttle : 0;
        // Pulling against the way it rolls is braking.
        var rate = want == 0 ? 3.2f : MathF.Sign(want) != MathF.Sign(Speed) && MathF.Abs(Speed) > .3f ? 8 : MathF.Abs(want) < MathF.Abs(Speed) ? 4 : 3.4f;
        Speed = Speed < want ? Math.Min(want, Speed + rate * dt) : Math.Max(want, Speed - rate * dt);
        // The faster it goes the less the wheel is turned: no more than the tyres hold in a bend.
        var most = Math.Min(Lock, MathF.Atan(Grip * Wheelbase / Math.Max(1, Speed * Speed)));
        var aim = Math.Clamp(wheel, -1, 1) * most;
        _steer = _steer < aim ? Math.Min(aim, _steer + 1.7f * dt) : Math.Max(aim, _steer - 1.7f * dt);
        _steer = Math.Clamp(_steer, -most - .02f, most + .02f);
        var open = true;
        var turned = 0f;
        if (MathF.Abs(Speed) > .01f)
        {
            // A cart turns about its back axle.
            var ahead = RoamEngine.Forward(Yaw);
            var axle = Position - ahead * (Wheelbase / 2) + ahead * Speed * dt;
            var yaw = Yaw + Speed * MathF.Tan(_steer) / Wheelbase * dt;
            var next = axle + RoamEngine.Forward(yaw) * (Wheelbase / 2);
            var probe = next + RoamEngine.Forward(yaw) * (Speed > 0 ? Nose : -Nose);
            if (free(Position, probe)) (Position, Yaw, turned) = (new Vector3(next.X, 0, next.Z), yaw, yaw - Yaw);
            else (Speed, open) = (0, false);
        }
        var pull = dt > 0 ? Math.Clamp((Speed - before) / dt, -14, 14) : 0;
        var side = dt > 0 ? Math.Clamp(Speed * turned / dt, -Grip * 1.2f, Grip * 1.2f) : 0;
        Settle(dt, pull, side, ground);
        return open;
    }

    private const float Grip = 5.2f;

    /// <summary>Bumps of rough ground: a number from -1 to 1 that changes smoothly from place to place.</summary>
    private static float Bumps(float x, float z)
    {
        static float Knot(int ix, int iz)
        {
            var h = unchecked((uint)(ix * 73856093) ^ (uint)(iz * 19349663));
            h ^= h >> 13; h *= 0x5bd1e995; h ^= h >> 15;
            return (h & 0xFFFF) / 32767.5f - 1;
        }
        static float Layer(float x, float z)
        {
            int ix = (int)MathF.Floor(x), iz = (int)MathF.Floor(z);
            float fx = x - ix, fz = z - iz;
            fx = fx * fx * (3 - 2 * fx);
            fz = fz * fz * (3 - 2 * fz);
            float near = Knot(ix, iz) + (Knot(ix + 1, iz) - Knot(ix, iz)) * fx, far = Knot(ix, iz + 1) + (Knot(ix + 1, iz + 1) - Knot(ix, iz + 1)) * fx;
            return near + (far - near) * fz;
        }
        // Ruts a stride apart, and long swells.
        return Layer(x / .55f, z / .55f) * .45f + Layer(x / 2.3f + 31, z / 2.3f + 17) * .8f;
    }

    /// <summary>Stands the wheels on the ground and moves the body on its springs.</summary>
    /// <param name="pull">How hard the cart gains speed, metres a second squared.</param>
    /// <param name="side">How hard it is pushed sideways by a bend, to the right above zero.</param>
    private void Settle(float dt, float pull, float side, Func<Vector3, float> ground)
    {
        Vector3 ahead = RoamEngine.Forward(Yaw) * (Wheelbase / 2), right = RoamEngine.Right(Yaw) * (Track / 2);
        float Under(Vector3 at) => ground(at) + (Roughness > 0 ? Roughness * Bumps(at.X, at.Z) : 0);
        float fl = Under(Position + ahead - right), fr = Under(Position + ahead + right), bl = Under(Position - ahead - right), br = Under(Position - ahead + right);
        var height = (fl + fr + bl + br) / 4;
        var pitch = MathF.Atan2((fl + fr - bl - br) / 2, Wheelbase);
        var roll = MathF.Atan2((fl + bl - fr - br) / 2, Track);
        if (!_placed || dt <= 0)
        {
            (_wheelHeight, _wheelPitch, _wheelRoll) = (height, pitch, roll);
            (_height, _pitch, _roll, _heightRate, _pitchRate, _rollRate) = (height, pitch, roll, 0, 0, 0);
            (_pull, _side) = (0, 0);
        }
        else
        {
            // What the driver feels follows what the cart does a moment late: nothing in it is rigid.
            _pull += (pull - _pull) * Math.Min(1, dt * 9);
            _side += (side - _side) * Math.Min(1, dt * 7);
            // The wheels go where the ground is. The body is pulled after them by the springs and held back
            // by the dampers, and thrown about by its own weight: back when the cart pulls away, forward
            // under the brake, out of a bend. In small steps, so that stiff springs stay steady.
            float wasHeight = _wheelHeight, wasPitch = _wheelPitch, wasRoll = _wheelRoll;
            float heightRate = Math.Clamp((height - wasHeight) / dt, -4, 4), pitchRate = Math.Clamp((pitch - wasPitch) / dt, -4, 4), rollRate = Math.Clamp((roll - wasRoll) / dt, -4, 4);
            // Somebody on the driver's seat: the body sits lower and over to that side.
            float load = Aboard ? 1 : 0;
            var steps = Math.Clamp((int)MathF.Ceiling(dt / .004f), 1, 16);
            var step = dt / steps;
            for (var i = 1; i <= steps; i++)
            {
                var t = (float)i / steps;
                float h = wasHeight + (height - wasHeight) * t, p = wasPitch + (pitch - wasPitch) * t, r = wasRoll + (roll - wasRoll) * t;
                _heightRate += (Bounce * Bounce * (h - Sag * load - _height) + 2 * .42f * Bounce * (heightRate - _heightRate)) * step;
                _pitchRate += (Nod * Nod * (p + Squat * _pull - _pitch) + 2 * .34f * Nod * (pitchRate - _pitchRate)) * step;
                _rollRate += (Sway * Sway * (r + Lean * _side + Tilt * load - _roll) + 2 * .36f * Sway * (rollRate - _rollRate)) * step;
                _height += _heightRate * step;
                _pitch += _pitchRate * step;
                _roll += _rollRate * step;
            }
            (_wheelHeight, _wheelPitch, _wheelRoll) = (height, pitch, roll);
            // Springs have stops.
            _height = Math.Clamp(_height, height - .07f, height + .07f);
            _pitch = Math.Clamp(_pitch, pitch - .085f, pitch + .085f);
            _roll = Math.Clamp(_roll, roll - .1f, roll + .1f);
        }
        _placed = true;
        Trace?.AppendLine(FormattableString.Invariant($"{dt:0.####} {Speed:0.###} {_steer:0.###} {_pull:0.##} {_side:0.##} {(_pitch - pitch) * 57.3f:0.##} {(_roll - roll) * 57.3f:0.##} {(_height - height) * 100:0.##} {pitch * 57.3f:0.#} {roll * 57.3f:0.#}"));
        // The wheels are part of the model, so it is drawn only part of the way up and down with the body:
        // enough to see it ride, not enough to see a wheel leave the ground.
        _shown = height + (_height - height) * .55f;
        Position = new Vector3(Position.X, height, Position.Z);
        // Nose up is a turn back about the axle, left side up a turn over to the right.
        Turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, Yaw) * Quaternion.CreateFromAxisAngle(Vector3.UnitX, -_pitch) * Quaternion.CreateFromAxisAngle(Vector3.UnitZ, -_roll);
        if (!Alive) return;
        _e.Set("Transform", _transform, "position", new Vector3(Position.X, _shown, Position.Z));
        _e.Set("Transform", _transform, "rotation", Turn);
    }

    // How fast the body bounces, nods and sways on its springs, as turns of a circle a second; and how far a
    // push moves it: radians of nose-up for each metre a second squared of pull, radians of left-side-up for
    // each of push to the right, and what a driver's weight does.
    private const float Bounce = 2 * MathF.PI * 1.9f, Nod = 2 * MathF.PI * 2.1f, Sway = 2 * MathF.PI * 1.8f;
    private const float Squat = .0075f, Lean = -.0145f, Sag = .022f, Tilt = -.02f;

    /// <summary>Lets the springs work while the cart stands: somebody getting in or out.</summary>
    internal void Rest(float dt, Func<Vector3, float> ground) => Settle(dt, 0, 0, ground);
}
