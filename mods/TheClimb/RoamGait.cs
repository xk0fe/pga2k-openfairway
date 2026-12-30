using System;
using System.Linq;
using System.Numerics;

namespace OpenFairway.Mods.Climb;

/// <summary>Walking and running made in code, on top of the standing animation. Each foot is either planted on
/// the course or stepping to where the body will need it next, and the legs are solved to reach their foot, so
/// feet do not slide and follow slopes. Hips, spine, arms and the club move with the stride. This runs after
/// the game has animated the frame, so every frame starts from the animator's pose.</summary>
internal sealed unsafe class RoamGait
{
    // Unity's numbering of the bones of a human.
    private const int Hips = 0, Thigh = 1, Shin = 3, Ankle = 5, Toes = 19, Spine = 7, Chest = 8, Neck = 9, Head = 10, UpperArm = 13, Forearm = 15, Hand = 17;

    /// <summary>A bone this class turns. The animator may skip a frame, and then the bone still holds what
    /// was written last. The pose under it is the one kept from the last frame the animator did run.</summary>
    private sealed class Joint
    {
        internal IntPtr T;
        internal Quaternion Rest, Written;
        internal Vector3 RestAt, WrittenAt;
        internal bool Moves, Seen;
    }

    private struct Foot
    {
        internal Vector3 Plant;      // where the ankle stands over the ground, with the ground's height
        internal float Yaw, Pitch;   // way the foot points, and heel up (+) or toes up (-)
        internal float Tilt, Roll;   // the slope under it
        internal bool Stepping;
        internal float Swing, Time;  // progress of the step 0..1 and how long it takes
        internal Vector3 From;       // ankle when the foot left the ground
        internal float FromYaw, FromPitch, FromTilt, FromRoll;
        internal float Down;         // how long it has been on the ground
        internal Vector3 Reach;      // ankle this frame
    }

    private readonly RoamEngine _e;
    private readonly Func<Vector3, float> _ground;
    private readonly Joint[] _joints;
    private readonly Joint _hips, _spine, _chest;
    private readonly Joint? _neck, _head, _club;
    private bool _wasGoing;
    private readonly Joint[] _thigh = new Joint[2], _shin = new Joint[2], _ankle = new Joint[2], _upper = new Joint[2], _fore = new Joint[2];
    private readonly IntPtr[] _hand = new IntPtr[2], _toes = new IntPtr[2];
    private readonly Foot[] _feet = new Foot[2];
    private readonly Quaternion[] _flat = new Quaternion[2];
    private readonly (IntPtr Script, IntPtr Copy)[] _followers;
    private readonly Vector3 _clubEnd, _clubOther; // the two ends of the club, as its bone sees them
    private int _holder = -1;             // the hand the animation has the club in
    private float _thighLength, _shinLength, _ankleHeight, _size = 1;
    private bool _measured;
    private float _phase, _moving, _run, _drop, _lean, _lookYaw, _lookPitch, _sinceStep;
    private Vector3 _lastPosition;

    internal const float WalkSpeed = 1.55f, RunSpeed = 4.3f;

    /// <param name="animator">The character. Its skeleton has to be a human one.</param>
    /// <param name="clubBone">The bone a club hangs from, or nothing.</param>
    /// <param name="ground">Height of the course under a point.</param>
    internal RoamGait(RoamEngine e, IntPtr animator, IntPtr clubBone, Func<Vector3, float> ground)
    {
        _e = e;
        _ground = ground;
        _followers = e.Followers(e.ObjectOf(animator));
        IntPtr Bone(int index) => e.Keep(e.Call("Animator", "GetBoneTransform", animator, (IntPtr)(&index)));
        Joint Need(int index)
        {
            var t = Bone(index);
            if (t == IntPtr.Zero) throw new InvalidOperationException("The golfer's skeleton has no bone " + index);
            return new Joint { T = t };
        }
        Joint? Maybe(int index) => Bone(index) is var t && t != IntPtr.Zero ? new Joint { T = t } : null;

        _hips = Need(Hips);
        _hips.Moves = true;
        _spine = Need(Spine);
        _chest = Maybe(Chest) ?? _spine;
        _neck = Maybe(Neck);
        _head = Maybe(Head);
        for (var side = 0; side < 2; side++)
        {
            _thigh[side] = Need(Thigh + side);
            _shin[side] = Need(Shin + side);
            _ankle[side] = Need(Ankle + side);
            _upper[side] = Need(UpperArm + side);
            _fore[side] = Need(Forearm + side);
            _hand[side] = Bone(Hand + side);
            _toes[side] = Bone(Toes + side);
        }

        // The club hangs from a bone of its own, which the animation puts in one hand or the other.
        if (e.Alive(clubBone) && _hand[0] != IntPtr.Zero && _hand[1] != IntPtr.Zero)
            try
            {
                var parts = e.ComponentsBelow(e.ObjectOf(clubBone), "Renderer").Where(r => e.Flag("Renderer", "get_enabled", r)).Select(Middle).ToArray();
                if (parts.Length > 1)
                {
                    var from = e.Position(clubBone);
                    var back = Quaternion.Inverse(e.Rotation(clubBone));
                    var one = parts.MaxBy(p => Vector3.DistanceSquared(p, from));
                    var other = parts.MaxBy(p => Vector3.DistanceSquared(p, one));
                    _clubEnd = Vector3.Transform(one - from, back);
                    _clubOther = Vector3.Transform(other - from, back);
                    if (Vector3.Distance(one, other) is > .4f and < 1.6f) _club = new Joint { T = clubBone, Moves = true };
                }
            }
            catch (InvalidOperationException) { _club = null; }

        _joints = new[] { _hips, _spine, _chest, _neck, _head, _club }.Concat(_thigh).Concat(_shin).Concat(_ankle).Concat(_upper).Concat(_fore)
            .Where(j => j != null).Select(j => j!).Distinct().ToArray();
    }

    private Vector3 Middle(IntPtr renderer)
    {
        // Bounds is a centre and half a size.
        var box = _e.Call("Renderer", "get_bounds", renderer);
        return box == IntPtr.Zero ? default : *(Vector3*)(box + 16);
    }

    // ---- the skeleton ---------------------------------------------------------------------------------------

    private Vector3 At(IntPtr t) => _e.Position(t);
    private Quaternion Turned(IntPtr t) => _e.Rotation(t);
    private void Turn(IntPtr t, Quaternion world) => _e.Set("Transform", t, "rotation", Quaternion.Normalize(world));
    private void Move(IntPtr t, Vector3 world) => _e.Set("Transform", t, "position", world);
    private Quaternion Local(IntPtr t) => RoamEngine.Value<Quaternion>(_e.Call("Transform", "get_localRotation", t));
    private Vector3 LocalAt(IntPtr t) => RoamEngine.Value<Vector3>(_e.Call("Transform", "get_localPosition", t));

    private static bool Same(Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) > .9999995f;

    /// <summary>Puts every bone back in the animator's pose for this frame.</summary>
    private void Begin()
    {
        foreach (var j in _joints)
        {
            var now = Local(j.T);
            if (j.Seen && Same(now, j.Written)) _e.Set("Transform", j.T, "localRotation", j.Rest);
            else j.Rest = now;
            if (!j.Moves) continue;
            var at = LocalAt(j.T);
            if (j.Seen && Vector3.DistanceSquared(at, j.WrittenAt) < 1e-10f) _e.Set("Transform", j.T, "localPosition", j.RestAt);
            else j.RestAt = at;
        }
    }

    private void End()
    {
        foreach (var j in _joints)
        {
            j.Written = Local(j.T);
            if (j.Moves) j.WrittenAt = LocalAt(j.T);
            j.Seen = true;
        }
    }

    /// <summary>Hands the skeleton back as the animator left it.</summary>
    internal void Release()
    {
        foreach (var j in _joints)
        {
            if (!j.Seen || !_e.Alive(j.T)) continue;
            if (Same(Local(j.T), j.Written)) _e.Set("Transform", j.T, "localRotation", j.Rest);
            if (j.Moves && Vector3.DistanceSquared(LocalAt(j.T), j.WrittenAt) < 1e-10f) _e.Set("Transform", j.T, "localPosition", j.RestAt);
            j.Seen = false;
        }
    }

    private static Quaternion Between(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var dot = Vector3.Dot(from, to);
        if (dot > .999999f) return Quaternion.Identity;
        if (dot < -.999999f)
        {
            var side = Vector3.Cross(from, MathF.Abs(from.Y) < .9f ? Vector3.UnitY : Vector3.UnitX);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(side), MathF.PI);
        }
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + dot));
    }

    /// <summary>Swings a bone so that the line it had along one direction lies along another.</summary>
    private void Aim(IntPtr bone, Vector3 from, Vector3 to, float weight = 1)
    {
        if (from.LengthSquared() < 1e-8f || to.LengthSquared() < 1e-8f || weight <= 0) return;
        var turn = Between(from, to);
        if (weight < 1) turn = Quaternion.Slerp(Quaternion.Identity, turn, weight);
        Turn(bone, turn * Turned(bone));
    }

    private void Twist(IntPtr bone, Quaternion world) => Turn(bone, world * Turned(bone));

    private static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);
    private static Quaternion Facing(float yaw) => new(0, MathF.Sin(yaw / 2), 0, MathF.Cos(yaw / 2));
    private static float Smooth(float from, float to, float x) { x = Math.Clamp((x - from) / (to - from), 0, 1); return x * x * (3 - 2 * x); }
    private static float Mix(float a, float b, float t) => a + (b - a) * t;
    private static float Toward(float value, float target, float step) => value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);

    // ---- feet -----------------------------------------------------------------------------------------------

    /// <summary>Where the ankle is for a foot standing on a spot. A raised heel turns the foot about its ball,
    /// raised toes about the heel.</summary>
    private Vector3 AnkleOver(Vector3 plant, float yaw, float pitch)
    {
        var ahead = RoamEngine.Forward(yaw);
        float h = _ankleHeight, sin = MathF.Sin(MathF.Abs(pitch)), cos = MathF.Cos(pitch);
        if (pitch >= 0)
        {
            var ball = .135f * _size;
            return plant + ahead * (ball - ball * cos + h * sin) + Vector3.UnitY * (ball * sin + h * cos);
        }
        var heel = .055f * _size;
        return plant + ahead * (-heel + heel * cos - h * sin) + Vector3.UnitY * (heel * sin + h * cos);
    }

    private void Slope(Vector3 plant, float yaw, out float tilt, out float roll)
    {
        Vector3 ahead = RoamEngine.Forward(yaw), right = RoamEngine.Right(yaw);
        tilt = -MathF.Atan((_ground(plant + ahead * .14f) - _ground(plant - ahead * .08f)) / .22f);
        roll = MathF.Atan((_ground(plant + right * .06f) - _ground(plant - right * .06f)) / .12f);
        tilt = Math.Clamp(tilt, -.5f, .5f);
        roll = Math.Clamp(roll, -.4f, .4f);
    }

    private Vector3 Grounded(Vector3 at) => new(at.X, _ground(at), at.Z);

    /// <summary>The way a foot points in the animator's pose: from its ankle to its toes.</summary>
    private float Pointing(int side, float yaw)
    {
        if (_toes[side] == IntPtr.Zero) return yaw;
        var along = At(_toes[side]) - At(_ankle[side].T);
        return along.X * along.X + along.Z * along.Z < 1e-5f ? yaw : MathF.Atan2(along.X, along.Z);
    }

    private void Measure(Vector3 position, float yaw)
    {
        _thighLength = Vector3.Distance(At(_thigh[0].T), At(_shin[0].T));
        _shinLength = Vector3.Distance(At(_shin[0].T), At(_ankle[0].T));
        _size = Math.Clamp((_thighLength + _shinLength) / .86f, .6f, 1.5f);
        var height = 0f;
        for (var side = 0; side < 2; side++)
        {
            var ankle = At(_ankle[side].T);
            height += (ankle.Y - _ground(ankle)) / 2;
            var pointing = Pointing(side, yaw);
            _flat[side] = Quaternion.Inverse(Facing(pointing)) * Turned(_ankle[side].T);
            _feet[side] = new Foot { Plant = Grounded(ankle), Yaw = pointing, Down = 9 };
        }
        _ankleHeight = Math.Clamp(height, .05f * _size, .14f * _size);
        _lastPosition = position;
        _measured = true;
    }

    // ---- every frame ----------------------------------------------------------------------------------------

    /// <param name="position">Where the character stands, on the ground. Its root has been put there already.</param>
    /// <param name="velocity">How it is moving over the ground, metres a second.</param>
    /// <param name="look">Something to look at, or nothing.</param>
    internal void Update(float dt, Vector3 position, float yaw, Vector3 velocity, Vector3? look)
    {
        Begin();
        if (!_measured) Measure(position, yaw);
        // Put somewhere else at once: the feet come along.
        if (Vector3.Distance(position, _lastPosition) > 1.2f)
            for (var side = 0; side < 2; side++)
            {
                _feet[side].Stepping = false;
                _feet[side].Plant = Grounded(At(_ankle[side].T));
                _feet[side].Yaw = Pointing(side, yaw);
                _feet[side].Pitch = 0;
            }
        _lastPosition = position;

        Vector3 up = Vector3.UnitY, ahead = RoamEngine.Forward(yaw), right = RoamEngine.Right(yaw);
        // Where the animation has the club, and the hand that carries it: the one nearest to it.
        Vector3 clubAt = default, handAt = default;
        Quaternion clubTurned = default;
        var carried = false;
        if (_club != null)
        {
            clubAt = At(_club.T);
            clubTurned = Turned(_club.T);
            Vector3 one = clubAt + Vector3.Transform(_clubEnd, clubTurned), along = clubAt + Vector3.Transform(_clubOther, clubTurned) - one;
            var gap = stackalloc float[2];
            var hands = stackalloc Vector3[2];
            for (var side = 0; side < 2; side++)
            {
                hands[side] = At(_hand[side]);
                var t = Math.Clamp(Vector3.Dot(hands[side] - one, along) / along.LengthSquared(), 0, 1);
                gap[side] = Vector3.Distance(hands[side], one + along * t);
            }
            var nearest = gap[0] < gap[1] ? 0 : 1;
            // It changes hands only when the other one clearly has it.
            if (_holder < 0 || gap[nearest] < gap[_holder] - .04f) _holder = nearest;
            carried = gap[_holder] < .3f;
            handAt = hands[_holder];
        }
        velocity.Y = 0;
        var speed = velocity.Length();
        var going = speed > .25f;
        _moving = Toward(_moving, going ? 1 : 0, dt * (going ? 5 : 4));
        _run = Toward(_run, Smooth(2.3f, 3.5f, speed), dt * 3.5f);

        // The stride: how often a foot lands, and what part of a stride it stays down. Running has both feet
        // off the ground between steps.
        var root = MathF.Sqrt(_size);
        var cadence = Mix(1.45f + .4f * speed, 2.5f + .11f * speed, _run) / root;
        var stride = 2 / cadence;
        var down = Mix(.62f, .34f, _run);
        var lift = stride * (1 - down);
        if (going) _phase = (_phase + dt / stride) % 1;
        if (going && !_wasGoing)
        {
            // Setting off: the foot that is further back goes first, at once.
            var first = Vector3.Dot(_feet[0].Plant - _feet[1].Plant, velocity) < 0 ? 0 : 1;
            _phase = (down - first * .5f + 1) % 1;
        }
        _wasGoing = going;

        // Where the animation stands the feet. A step lands there, moved on by how far the body travels.
        var home = stackalloc Vector3[2];
        var hip = stackalloc Vector3[2];
        var toward = stackalloc float[2];
        for (var side = 0; side < 2; side++)
        {
            // Standing, where and which way the animation has the feet. Moving, either side of the way ahead.
            var out_ = side == 0 ? -1f : 1f;
            home[side] = going ? position + right * (out_ * Mix(.075f, .045f, _run) * _size) : At(_ankle[side].T);
            toward[side] = going ? yaw + out_ * .1f : Pointing(side, yaw);
            hip[side] = At(_thigh[side].T);
        }
        _sinceStep += dt;

        for (var side = 0; side < 2; side++)
        {
            ref var foot = ref _feet[side];
            var beat = (_phase + side * .5f) % 1;
            var rest = home[side];
            if (!foot.Stepping)
            {
                var begin = false;
                var time = lift;
                if (going)
                {
                    // The stride says when. A foot left far behind does not wait for it.
                    var behind = Vector3.Dot(position - foot.Plant, velocity / speed);
                    var late = behind > Mix(.62f, .8f, _run) * _size;
                    begin = late || beat >= down && foot.Down > stride * down * .5f;
                    if (late && beat < down) _phase = (down - side * .5f + 1) % 1;
                }
                else if (!_feet[1 - side].Stepping && _sinceStep > .08f)
                {
                    // Standing: a foot that is out of place, or left pointing the wrong way, is set down again.
                    var gap = rest - foot.Plant;
                    gap.Y = 0;
                    var other = home[1 - side] - _feet[1 - side].Plant;
                    other.Y = 0;
                    var off = gap.Length() + MathF.Abs(RoamEngine.Turn(foot.Yaw, toward[side])) * .2f;
                    var worse = other.Length() + MathF.Abs(RoamEngine.Turn(_feet[1 - side].Yaw, toward[1 - side])) * .2f;
                    begin = off > .09f * _size && off >= worse;
                    time = Math.Clamp(.2f + gap.Length() * .35f, .22f, .4f);
                }
                if (begin)
                {
                    foot.Stepping = true;
                    foot.Swing = 0;
                    foot.Time = time;
                    foot.From = foot.Reach == default ? AnkleOver(foot.Plant, foot.Yaw, foot.Pitch) : foot.Reach;
                    (foot.FromYaw, foot.FromPitch, foot.FromTilt, foot.FromRoll) = (foot.Yaw, foot.Pitch, foot.Tilt, foot.Roll);
                }
            }

            if (foot.Stepping)
            {
                foot.Swing = Math.Min(1, foot.Swing + dt / foot.Time);
                var s = foot.Swing;
                // It lands ahead of the body by half of what the body covers while the foot is down.
                var left = (1 - s) * foot.Time;
                var landing = Grounded(rest + velocity * (left + (going ? stride * down * Mix(.385f, .33f, _run) : 0)));
                var touch = going ? Mix(-.2f, -.04f, _run) * Math.Min(1, speed / WalkSpeed) : 0;
                var end = AnkleOver(landing, toward[side], touch);
                var along = Mix(s, Smooth(0, 1, s), .55f);
                var high = (going ? Mix(.045f + .03f * Math.Min(1, speed / WalkSpeed), .3f, _run) : .045f) * _size;
                foot.Reach = Vector3.Lerp(foot.From, end, along) + up * high * MathF.Sin(MathF.PI * MathF.Pow(s, .72f));
                foot.Yaw = foot.FromYaw + RoamEngine.Turn(foot.FromYaw, toward[side]) * along;
                // The heel stays up behind the leg early in the step, and the toes come up to land.
                var kick = going ? Mix(.12f, .75f, _run) : 0;
                foot.Pitch = Mix(foot.FromPitch + kick * MathF.Sin(MathF.PI * Math.Min(1, s / .8f)), touch, Smooth(.3f, 1, s));
                foot.Tilt = Mix(foot.FromTilt, 0, Math.Min(1, s * 3));
                foot.Roll = Mix(foot.FromRoll, 0, Math.Min(1, s * 3));
                if (s >= 1)
                {
                    foot.Stepping = false;
                    foot.Plant = landing;
                    foot.Yaw = toward[side];
                    foot.Down = 0;
                    Slope(landing, foot.Yaw, out foot.FromTilt, out foot.FromRoll);
                    _sinceStep = 0;
                    // The stride keeps time with the feet.
                    if (going) _phase = (1 - side * .5f) % 1;
                }
            }
            else
            {
                // Down: the foot rolls from the heel to flat, and late in the stride up onto its toes.
                foot.Down += dt;
                var wanted = going ? Mix(1f, 1.13f, _run) * Smooth(Mix(.42f, .3f, _run), 1, beat / down) * Math.Min(1, speed / WalkSpeed) : 0;
                foot.Pitch = Toward(foot.Pitch, wanted, dt * 7);
                foot.Tilt = Toward(foot.Tilt, foot.FromTilt, dt * 4);
                foot.Roll = Toward(foot.Roll, foot.FromRoll, dt * 4);
                foot.Reach = AnkleOver(foot.Plant, foot.Yaw, foot.Pitch);
            }
        }

        // The hips: they rise over the standing leg when walking and sink into it when running, lean into the
        // speed, turn with the leg that swings, and come down as far as the legs need to reach their feet.
        var wave = MathF.Cos(MathF.Tau * 2 * (_phase - down / 2));
        var bob = (Mix(.02f, -.035f, _run) * wave - Mix(.025f, .06f, _run)) * _size * _moving * Math.Min(1, speed / 1.2f);
        var sway = -Mix(.022f, .008f, _run) * _size * MathF.Cos(MathF.Tau * (_phase - down / 2)) * _moving;
        var swing = MathF.Cos(MathF.Tau * _phase) * _moving;
        var turn = Mix(.11f, .14f, _run) * swing;
        _lean = Toward(_lean, going ? Mix(.035f, .2f, _run) * Math.Min(1, speed / WalkSpeed) : 0, dt * .9f);
        var shift = bob * up + sway * right + ahead * (_lean * .12f * _size);
        var reach = (_thighLength + _shinLength) * .996f;
        var need = 0f;
        for (var side = 0; side < 2; side++)
        {
            var from = hip[side] + shift;
            var to = _feet[side].Reach;
            var flat = new Vector2(to.X - from.X, to.Z - from.Z).LengthSquared();
            var top = to.Y + (flat < reach * reach ? MathF.Sqrt(reach * reach - flat) : 0);
            need = Math.Max(need, from.Y - top);
        }
        need = Math.Min(need, .3f * _size);
        _drop += (need - _drop) * Math.Min(1, dt * (need > _drop ? 22 : 9));
        Move(_hips.T, At(_hips.T) + shift - up * _drop);
        Twist(_hips.T, About(up, turn) * About(right, _lean * .45f));

        // Shoulders turn against the hips, and the head stays on the way ahead.
        Twist(_spine.T, About(up, -turn * .9f) * About(right, _lean * .3f));
        if (_chest != _spine) Twist(_chest.T, About(up, -turn * .8f) * About(right, _lean * .25f));

        for (var side = 0; side < 2; side++) Leg(side, yaw);
        Arms(yaw, speed);
        if (carried)
        {
            // The club keeps the way it lies in the animation and goes where its hand has gone.
            Turn(_club!.T, clubTurned);
            Move(_club.T, clubAt + At(_hand[_holder]) - handAt);
        }
        Gaze(dt, position, yaw, look, turn * .7f, _lean * .55f);
        End();
        _e.Follow(_followers);
    }

    /// <summary>Bends hip and knee so the ankle is where the foot wants it, and sets the foot on the ground.</summary>
    private void Leg(int side, float yaw)
    {
        ref var foot = ref _feet[side];
        IntPtr thigh = _thigh[side].T, shin = _shin[side].T, ankle = _ankle[side].T;
        var hip = At(thigh);
        var to = foot.Reach - hip;
        var far = to.Length();
        if (far < .01f) return;
        var line = to / far;
        var d = Math.Clamp(far, (_thighLength + _shinLength) * .35f, (_thighLength + _shinLength) * .999f);
        var a = (_thighLength * _thighLength - _shinLength * _shinLength + d * d) / (2 * d);
        var h = MathF.Sqrt(Math.Max(0, _thighLength * _thighLength - a * a));
        // Knees point the way the body and the foot do.
        var hint = RoamEngine.Forward(yaw) + RoamEngine.Forward(foot.Yaw) * .6f + Vector3.UnitY * .15f;
        var bend = hint - line * Vector3.Dot(hint, line);
        bend = bend.LengthSquared() < 1e-6f ? RoamEngine.Forward(yaw) : Vector3.Normalize(bend);
        var knee = hip + line * a + bend * h;
        Aim(thigh, At(shin) - hip, knee - hip);
        var bent = At(shin);
        Aim(shin, At(ankle) - bent, hip + line * d - bent);
        Turn(ankle, Facing(foot.Yaw) * About(Vector3.UnitZ, foot.Roll) * About(Vector3.UnitX, foot.Pitch + foot.Tilt) * _flat[side]);
    }

    /// <summary>Arms swing against the legs. The arm with the club keeps the hold the animation gives it and
    /// swings a little, and bends like the other one for a run.</summary>
    private void Arms(float yaw, float speed)
    {
        if (_moving <= 0) return;
        var facing = Facing(yaw);
        var pace = Math.Min(1, speed / WalkSpeed);
        for (var side = 0; side < 2; side++)
        {
            var sign = side == 0 ? -1f : 1f;
            var holding = side == _holder && _club != null;
            // The left arm is back when the left foot lands. Positive swings back.
            var beat = MathF.Cos(MathF.Tau * _phase) * (side == 0 ? 1 : -1);
            var amount = Mix(.36f, .62f, _run) * pace * (holding ? .5f : 1);
            var back = beat * amount + Mix(.04f, -.1f, _run);
            var elbow = Mix(.3f, 1.5f, _run) - beat * Mix(.14f, .22f, _run);
            var upper = Swing(new Vector3(sign * Mix(.14f, .2f, _run), -1, 0), back);
            var fore = Swing(new Vector3(-sign * Mix(.04f, .32f, _run), -1, 0), back - elbow);
            IntPtr shoulder = _upper[side].T, joint = _fore[side].T, hand = _hand[side];
            var weight = holding ? _moving * .85f * _run : _moving;
            if (holding) Twist(shoulder, About(RoamEngine.Right(yaw), beat * .12f * pace * (_moving - weight)));
            Aim(shoulder, At(joint) - At(shoulder), Vector3.Transform(upper, facing), weight);
            if (hand != IntPtr.Zero) Aim(joint, At(hand) - At(joint), Vector3.Transform(fore, facing), weight);
        }
    }

    /// <summary>A direction turned about the line through the shoulders. Positive swings a hanging arm back.</summary>
    private static Vector3 Swing(Vector3 v, float angle)
    {
        float sin = MathF.Sin(angle), cos = MathF.Cos(angle);
        return Vector3.Normalize(new Vector3(v.X, v.Y * cos - v.Z * sin, v.Y * sin + v.Z * cos));
    }

    /// <summary>Keeps the head on the way ahead while the body turns and leans under it, and turns it to
    /// whatever there is to look at.</summary>
    private void Gaze(float dt, Vector3 position, float yaw, Vector3? look, float turned, float leaned)
    {
        if (_head is not { } head) return;
        float wantYaw = 0, wantPitch = 0;
        if (look is { } target)
        {
            var from = At(head.T);
            var to = target - from;
            var side = RoamEngine.Turn(yaw, MathF.Atan2(to.X, to.Z));
            if (MathF.Abs(side) < 1.9f)
            {
                wantYaw = Math.Clamp(side, -1.15f, 1.15f);
                wantPitch = Math.Clamp(MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()), -.45f, .45f);
            }
        }
        _lookYaw += (wantYaw - _lookYaw) * Math.Min(1, dt * 5);
        _lookPitch += (wantPitch - _lookPitch) * Math.Min(1, dt * 5);
        var right = RoamEngine.Right(yaw + _lookYaw);
        float y = _lookYaw + turned, p = -_lookPitch - leaned;
        if (MathF.Abs(y) < .002f && MathF.Abs(p) < .002f) return;
        if (_neck is { } neck) Twist(neck.T, About(Vector3.UnitY, y * .4f) * About(right, p * .4f));
        var rest = _neck != null ? .6f : 1;
        Twist(head.T, About(Vector3.UnitY, y * rest) * About(right, p * rest));
    }
}

/// <summary>Turns a standing person's head to the golfer when they come close.</summary>
internal sealed unsafe class RoamGaze
{
    private readonly RoamEngine _e;
    private readonly IntPtr _neck, _head;
    private readonly (IntPtr Script, IntPtr Copy)[] _followers;
    private Quaternion _neckRest, _neckWritten, _headRest, _headWritten;
    private bool _seen;
    private float _yaw, _pitch;

    internal RoamGaze(RoamEngine e, IntPtr animator)
    {
        _e = e;
        int neck = 9, head = 10;
        _neck = e.Keep(e.Call("Animator", "GetBoneTransform", animator, (IntPtr)(&neck)));
        _head = e.Keep(e.Call("Animator", "GetBoneTransform", animator, (IntPtr)(&head)));
        _followers = e.Followers(e.ObjectOf(animator));
    }

    private Quaternion Local(IntPtr t) => RoamEngine.Value<Quaternion>(_e.Call("Transform", "get_localRotation", t));

    private void Rest(IntPtr bone, ref Quaternion rest, Quaternion written)
    {
        if (bone == IntPtr.Zero) return;
        var now = Local(bone);
        if (_seen && MathF.Abs(Quaternion.Dot(now, written)) > .9999995f) _e.Set("Transform", bone, "localRotation", rest);
        else rest = now;
    }

    /// <param name="yaw">The way the person faces.</param>
    /// <param name="target">What to look at, or nothing to look ahead.</param>
    internal void Update(float dt, float yaw, Vector3? target)
    {
        if (_head == IntPtr.Zero) return;
        Rest(_neck, ref _neckRest, _neckWritten);
        Rest(_head, ref _headRest, _headWritten);
        float wantYaw = 0, wantPitch = 0;
        if (target is { } at)
        {
            var to = at - _e.Position(_head);
            var side = RoamEngine.Turn(yaw, MathF.Atan2(to.X, to.Z));
            if (MathF.Abs(side) < 1.8f)
            {
                wantYaw = Math.Clamp(side, -1.1f, 1.1f);
                wantPitch = Math.Clamp(MathF.Atan2(to.Y, new Vector2(to.X, to.Z).Length()), -.4f, .4f);
            }
        }
        _yaw += (wantYaw - _yaw) * Math.Min(1, dt * 4);
        _pitch += (wantPitch - _pitch) * Math.Min(1, dt * 4);
        if (MathF.Abs(_yaw) > .003f || MathF.Abs(_pitch) > .003f)
        {
            var right = RoamEngine.Right(yaw + _yaw);
            void Twist(IntPtr bone, float share)
            {
                if (bone == IntPtr.Zero) return;
                var turn = Quaternion.CreateFromAxisAngle(Vector3.UnitY, _yaw * share) * Quaternion.CreateFromAxisAngle(right, -_pitch * share);
                _e.Set("Transform", bone, "rotation", Quaternion.Normalize(turn * _e.Rotation(bone)));
            }
            Twist(_neck, .4f);
            Twist(_head, _neck != IntPtr.Zero ? .6f : 1);
            _e.Follow(_followers);
        }
        if (_neck != IntPtr.Zero) _neckWritten = Local(_neck);
        _headWritten = Local(_head);
        _seen = true;
    }
}
