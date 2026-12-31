using System;
using System.Linq;
using System.Numerics;

namespace OpenFairway.Mods.Climb;

/// <summary>Keeps a character's feet on the ground. It works on the pose the animator has drawn for the frame
/// and bends the legs to it.
/// <para>Walking, a foot that is down stays exactly where it landed, and points the way it landed, until the
/// stride lifts it: whatever the clip, the speed and a turn disagree about by then.</para>
/// <para>Standing, feet do not slide either. When the body turns, or stands somewhere else than the feet, a
/// foot is picked up and put down where it belongs, one foot at a time.</para>
/// <para>On a slope each foot goes up or down with the ground under it, the hips come down for the lower foot,
/// and a foot on the ground lies along the slope.</para></summary>
internal sealed unsafe class RoamLegs
{
    // Unity's numbering of the bones of a human.
    private const int Hips = 0, Thigh = 1, Shin = 3, Ankle = 5, Toes = 19;

    /// <summary>A bone this class turns. The animator may skip a frame, and then the bone still holds what
    /// was written last. The pose under it is the one kept from the last frame the animator did run.</summary>
    private sealed class Joint
    {
        internal IntPtr T;
        internal Quaternion Rest, Written;
        internal Vector3 RestAt, WrittenAt;
        internal bool Moves;
    }

    private readonly RoamEngine _e;
    private readonly Func<Vector3, float>? _ground;
    private readonly Joint[] _joints;
    private readonly Joint _hips;
    private readonly Joint[] _thigh = new Joint[2], _shin = new Joint[2], _ankle = new Joint[2];
    private readonly IntPtr[] _toes = new IntPtr[2];
    private bool _seen, _fresh;

    // A foot is drawn away from where the animator has it by a shift over the ground and a turn.
    private readonly Vector2[] _shift = new Vector2[2];
    private readonly float[] _twist = new float[2];
    // Held: kept at a place in the world, pointing a way in the world.
    private readonly bool[] _held = new bool[2];
    private readonly Vector2[] _plant = new Vector2[2];
    private readonly float[] _plantYaw = new float[2];
    // Stepping: on its way from where it was held to where it belongs.
    private readonly float[] _step = { -1, -1 }, _stepTime = new float[2], _stepHigh = new float[2], _rise = new float[2], _fromYaw = new float[2];
    private readonly Vector2[] _from = new Vector2[2];
    // Walking, a foot that ends up too far from where the stride has it is picked up and put down again.
    private readonly float[] _hop = new float[2], _hopTwist = new float[2];
    private readonly Vector2[] _hopFrom = new Vector2[2];
    private int _stepped = -1;
    private float _pause;
    // Where the feet were drawn last frame.
    private readonly Vector2[] _shown = new Vector2[2];
    private readonly float[] _shownYaw = new float[2];
    private bool _known;
    private float _lastYaw;
    private Vector2 _lastHere;

    private readonly float[] _lift = new float[2];
    private readonly float[] _over = { 1, 1 }, _tips = { 1, 1 };
    // True while a held foot is held by the ball of the foot, with the heel off the ground, and not by the ankle.
    private readonly bool[] _ball = new bool[2];
    private readonly Vector3[] _slope = { Vector3.UnitY, Vector3.UnitY };
    // How high an ankle and the toes are over the ground with the foot flat on it: the lowest they get.
    private readonly float[] _ankleFloor = { float.MaxValue, float.MaxValue }, _toeFloor = { float.MaxValue, float.MaxValue };
    private float _thighLength, _shinLength, _age, _sink, _lean;

    /// <summary>Thigh and shin together, metres.</summary>
    internal float Length { get; }

    /// <summary>True once the heights of the feet on the ground are known.</summary>
    internal bool Measured => _age > .3f;

    /// <param name="animator">The character. Its skeleton has to be a human one.</param>
    /// <param name="ground">Height of the course under a point, for a character that walks over slopes.
    /// Without it the ground is taken to be level where the character stands.</param>
    internal RoamLegs(RoamEngine e, IntPtr animator, Func<Vector3, float>? ground = null)
    {
        _e = e;
        _ground = ground;
        IntPtr Bone(int index) => e.Keep(e.Call("Animator", "GetBoneTransform", animator, (IntPtr)(&index)));
        Joint Need(int index)
        {
            var t = Bone(index);
            if (t == IntPtr.Zero) throw new InvalidOperationException("The skeleton has no bone " + index);
            return new Joint { T = t };
        }

        _hips = Need(Hips);
        _hips.Moves = true;
        for (var side = 0; side < 2; side++)
        {
            _thigh[side] = Need(Thigh + side);
            _shin[side] = Need(Shin + side);
            _ankle[side] = Need(Ankle + side);
            _toes[side] = Bone(Toes + side);
        }
        _joints = new[] { _hips }.Concat(_thigh).Concat(_shin).Concat(_ankle).ToArray();
        _thighLength = Vector3.Distance(At(_thigh[0].T), At(_shin[0].T));
        _shinLength = Vector3.Distance(At(_shin[0].T), At(_ankle[0].T));
        Length = _thighLength + _shinLength;
    }

    // ---- the skeleton ---------------------------------------------------------------------------------------

    private Vector3 At(IntPtr t) => _e.Position(t);
    private Quaternion Turned(IntPtr t) => _e.Rotation(t);
    private void Turn(IntPtr t, Quaternion world) => _e.Set("Transform", t, "rotation", Quaternion.Normalize(world));
    private Quaternion Local(IntPtr t) => RoamEngine.Value<Quaternion>(_e.Call("Transform", "get_localRotation", t));
    private Vector3 LocalAt(IntPtr t) => RoamEngine.Value<Vector3>(_e.Call("Transform", "get_localPosition", t));

    private static bool Same(Quaternion a, Quaternion b) => MathF.Abs(Quaternion.Dot(a, b)) > .9999995f;

    /// <summary>Puts every bone back in the animator's pose for this frame. To be called before anything reads
    /// the skeleton.</summary>
    internal void Prepare()
    {
        _fresh = _seen;
        if (!_seen) return;
        foreach (var j in _joints)
        {
            var now = Local(j.T);
            if (Same(now, j.Written)) _e.Set("Transform", j.T, "localRotation", j.Rest);
            else j.Rest = now;
            if (!j.Moves) continue;
            var at = LocalAt(j.T);
            if (Vector3.DistanceSquared(at, j.WrittenAt) < 1e-10f) _e.Set("Transform", j.T, "localPosition", j.RestAt);
            else j.RestAt = at;
        }
    }

    /// <summary>Notes the animator's pose before the first bone is turned.</summary>
    private void Note()
    {
        if (_fresh) return;
        _fresh = true;
        foreach (var j in _joints)
        {
            j.Rest = Local(j.T);
            if (j.Moves) j.RestAt = LocalAt(j.T);
        }
    }

    private void Wrote()
    {
        foreach (var j in _joints)
        {
            j.Written = Local(j.T);
            if (j.Moves) j.WrittenAt = LocalAt(j.T);
        }
        _seen = true;
    }

    /// <summary>Hands the skeleton back as the animator left it.</summary>
    internal void Release()
    {
        _known = false;
        if (!_seen) return;
        _seen = false;
        foreach (var j in _joints)
        {
            if (!_e.Alive(j.T)) continue;
            if (Same(Local(j.T), j.Written)) _e.Set("Transform", j.T, "localRotation", j.Rest);
            if (j.Moves && Vector3.DistanceSquared(LocalAt(j.T), j.WrittenAt) < 1e-10f) _e.Set("Transform", j.T, "localPosition", j.RestAt);
        }
    }

    /// <summary>Where the toes are.</summary>
    internal Vector3 ToesAt(int side) => _toes[side] != IntPtr.Zero ? At(_toes[side]) : default;

    /// <summary>How high the animator has an ankle and the toes over where they are with the foot flat on the
    /// ground, as of the last frame.</summary>
    internal (float Ankle, float Toes) Over(int side) => (_over[side], _tips[side]);

    /// <summary>Where the animator has an ankle.</summary>
    internal Vector3 AnkleAt(int side) => At(_ankle[side].T);

    /// <summary>The way the hips face, as the animator has them: a compass direction like the yaw of the
    /// character, which it differs from when a clip stands the body at an angle.</summary>
    internal float Facing()
    {
        var across = At(_thigh[1].T) - At(_thigh[0].T);
        return MathF.Atan2(-across.Z, across.X);
    }

    /// <summary>True while the animator has this foot on the ground.</summary>
    internal bool Down(int side, Vector3 position) => Measured && At(_ankle[side].T).Y - position.Y < _ankleFloor[side] + .012f;

    /// <summary>True while this foot is held where it landed.</summary>
    internal bool Held(int side) => _held[side];

    /// <summary>How high a foot is lifted over where the animator has it, on its way somewhere else.</summary>
    internal float Rise(int side) => _rise[side];

    /// <summary>The foot that is being put somewhere else just now, or -1.</summary>
    internal int Stepping => _step[0] >= 0 ? 0 : _step[1] >= 0 ? 1 : -1;

    /// <summary>How far a foot is from where the animator has it: metres, with a turn counted in.</summary>
    internal float Off(int side) => _shift[side].Length() + MathF.Abs(_twist[side]) * .25f;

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
    private void Aim(IntPtr bone, Vector3 from, Vector3 to)
    {
        if (from.LengthSquared() < 1e-8f || to.LengthSquared() < 1e-8f) return;
        Turn(bone, Between(from, to) * Turned(bone));
    }

    private static Quaternion About(Vector3 axis, float angle) => Quaternion.CreateFromAxisAngle(axis, angle);
    private static float Smooth(float from, float to, float x) { x = Math.Clamp((x - from) / (to - from), 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>A point on the ground turned about another, the way a body turns to the right.</summary>
    private static Vector2 Round(Vector2 point, Vector2 about, float angle)
    {
        var d = point - about;
        float sin = MathF.Sin(angle), cos = MathF.Cos(angle);
        return about + new Vector2(d.X * cos + d.Y * sin, -d.X * sin + d.Y * cos);
    }

    // ---- every frame ----------------------------------------------------------------------------------------

    /// <summary>Fits the legs to the ground for this frame. <see cref="Prepare"/> comes first.</summary>
    /// <param name="position">Where the character stands, on the ground. Its root has been put there already.</param>
    /// <param name="going">How much of the pose is walking or running: 0 standing, 1 all of it.</param>
    /// <param name="lead">How far the body is still going to turn where it stands, radians to the right. A
    /// foot that steps is put down where it will belong after that.</param>
    /// <param name="lean">How far the body leans into a bend, radians to the right.</param>
    /// <param name="keep">True to hold the feet of somebody standing wherever they are. Otherwise they are
    /// held through a turn and then left to the animator again, which suits people whose clips move the feet.</param>
    /// <param name="free">True to leave the feet to the animator altogether, for a clip that moves the
    /// character about by itself.</param>
    /// <returns>True if the skeleton was changed.</returns>
    internal bool Stand(float dt, Vector3 position, float yaw, float going, float lead, float lean, bool keep, bool free = false)
    {
        var ankle = stackalloc Vector3[2];
        var flat = stackalloc Vector2[2];
        // From the ankle to the ball of the foot, over the ground, as the animator has the foot.
        var reach = stackalloc Vector2[2];
        for (var side = 0; side < 2; side++)
        {
            ankle[side] = At(_ankle[side].T);
            flat[side] = new Vector2(ankle[side].X, ankle[side].Z);
            if (_toes[side] == IntPtr.Zero) continue;
            var ball = At(_toes[side]);
            reach[side] = new Vector2(ball.X, ball.Z) - flat[side];
        }
        _age += dt;
        Vector3 up = Vector3.UnitY, ahead = RoamEngine.Forward(yaw), right = RoamEngine.Right(yaw);
        var walking = going > 0;
        lead = Math.Clamp(lead, -1.75f, 1.75f);
        var here = new Vector2(position.X, position.Z);
        // Turning, or being moved, where it stands.
        var turning = MathF.Abs(lead) > .01f || _known && (MathF.Abs(RoamEngine.Turn(_lastYaw, yaw)) > 1e-4f || (here - _lastHere).LengthSquared() > 1e-8f);
        var rate = _known && dt > 0 ? MathF.Abs(RoamEngine.Turn(_lastYaw, yaw)) / dt : 0;
        (_lastYaw, _lastHere) = (yaw, here);
        var level = true;

        for (var side = 0; side < 2; side++)
        {
            var high = ankle[side].Y - position.Y;
            float over = 1, toes = 1;
            if (walking || keep)
            {
                // Not in the first moments: the golfer is still coming out of the stance of the shot.
                // It creeps up, so that one odd low pose does not stay the measure for good.
                var tip = _toes[side] != IntPtr.Zero ? At(_toes[side]).Y - position.Y : float.MaxValue;
                if (Measured)
                {
                    _ankleFloor[side] = Math.Min(_ankleFloor[side] + dt * .004f, high);
                    _toeFloor[side] = Math.Min(_toeFloor[side] + dt * .004f, tip);
                    (over, toes) = (high - _ankleFloor[side], tip - _toeFloor[side]);
                }
            }
            (_over[side], _tips[side]) = (over, toes);

            if (walking)
            {
                // A step that was under way when the walk began comes down with the stride.
                _step[side] = -1;
                if (_hop[side] <= 0) _rise[side] = _rise[side] < .001f ? 0 : _rise[side] * MathF.Exp(-dt * 16);
                // Held where it landed: from the heel coming down, or the ball of the foot at a run, until
                // the toes leave the ground.
                var heel = over < .015f;
                var down = heel || toes < (_held[side] ? .035f : .03f) && over < .1f;
                if (!down) _held[side] = false;
                else if (!_held[side] && _hop[side] <= 0) Hold(side, flat[side] + _shift[side], yaw + _twist[side]);
                if (_held[side])
                {
                    // Turned further than an ankle goes, the foot turns on the spot it stands on. A foot
                    // that begins further round than that, after a turn on the spot, stays as it is: it is
                    // the next one to be picked up.
                    var twist = RoamEngine.Turn(yaw, _plantYaw[side]);
                    var most = MathF.Abs(_twist[side]) > .56f ? 1.6f : .55f;
                    if (MathF.Abs(twist) > most)
                    {
                        twist = MathF.CopySign(most, twist);
                        _plantYaw[side] = yaw + twist;
                    }
                    _twist[side] = twist;
                    // With the heel up the foot rolls over the ball of the foot, so that is what stays put.
                    var turned = Round(reach[side], default, twist);
                    _shift[side] = _plant[side] - flat[side] - (_ball[side] ? turned : default);
                    if (_ball[side] == heel && (heel || _toes[side] != IntPtr.Zero))
                    {
                        _ball[side] = !heel;
                        _plant[side] = flat[side] + _shift[side] + (_ball[side] ? turned : default);
                    }
                    // Too far from where the stride has it, in a tight turn: it is picked up and put down
                    // again. For the first step feet are where standing left them, which can be well away.
                    // So is a foot on its toes behind the body that the leg can no longer reach.
                    var apart = _shift[side].Length();
                    var far = _ball[side] && apart > .1f
                        && (ankle[side] + new Vector3(_shift[side].X, _lift[side], _shift[side].Y) - At(_thigh[side].T) - up * _sink).Length() > (_thighLength + _shinLength) * .999f;
                    if (far || apart > (going >= 1 ? .2f : .34f))
                    {
                        _held[side] = false;
                        (_hop[side], _hopFrom[side], _hopTwist[side]) = (1, _shift[side], _twist[side]);
                    }
                }
                if (_hop[side] > 0)
                {
                    _hop[side] = Math.Max(0, _hop[side] - dt / .13f);
                    var left = Smooth(0, 1, _hop[side]);
                    _shift[side] = _hopFrom[side] * left;
                    _twist[side] = _hopTwist[side] * left;
                    _rise[side] = .022f * MathF.Sin(MathF.PI * _hop[side]);
                    // Down again: it stays where it has landed from this frame on.
                    if (_hop[side] <= 0 && down) Hold(side, flat[side] + _shift[side], yaw + _twist[side]);
                }
            }
            else if (free)
            {
                (_hop[side], _step[side], _held[side]) = (0, -1, false);
                _rise[side] = _rise[side] < .001f ? 0 : _rise[side] * MathF.Exp(-dt * 16);
            }
            else
            {
                _hop[side] = 0;
                if (_held[side] && _ball[side]) Hold(side, _shown[side], _shownYaw[side]);
                var away = _shift[side].Length() > .025f || MathF.Abs(_twist[side]) > .06f;
                if (_step[side] < 0 && !_held[side] && (keep || turning || away))
                {
                    // Where it was drawn a moment ago: the body may have turned since.
                    if (_known) Hold(side, _shown[side], _shownYaw[side]);
                    else Hold(side, flat[side] + _shift[side], yaw + _twist[side]);
                }
                if (_held[side])
                {
                    _shift[side] = _plant[side] - flat[side];
                    _twist[side] = RoamEngine.Turn(yaw, _plantYaw[side]);
                    // Put somewhere else altogether: nothing to walk back from.
                    if (_shift[side].Length() > .7f) { _held[side] = false; _shift[side] = default; _twist[side] = 0; }
                    // Back where the animator has it: its to move again.
                    else if (!keep && !turning && !away) _held[side] = false;
                }
            }
        }

        if (!walking && !free) Step(dt, flat, here, yaw, lead, rate, keep || turning);

        for (var side = 0; side < 2; side++)
        {
            if (!_held[side] && _step[side] < 0 && _hop[side] <= 0)
            {
                _shift[side] = _shift[side].Length() < .001f ? default : _shift[side] * MathF.Exp(-dt * 11);
                _twist[side] = MathF.Abs(_twist[side]) < .002f ? 0 : _twist[side] * MathF.Exp(-dt * 11);
            }
            if (_shift[side] != default || _twist[side] != 0 || _rise[side] != 0) level = false;
            _shown[side] = flat[side] + _shift[side];
            _shownYaw[side] = yaw + _twist[side];

            if (_ground == null) continue;
            var under = _ground(ankle[side]);
            var lift = Math.Clamp(under - position.Y, -.45f, .45f);
            _lift[side] += (lift - _lift[side]) * Math.Min(1, dt * 18);
            // The slope under the foot, and how much the foot is on it: a foot in the air stays as drawn.
            var along = (_ground(ankle[side] + ahead * .13f) - _ground(ankle[side] - ahead * .09f)) / .22f;
            var across = (_ground(ankle[side] + right * .07f) - _ground(ankle[side] - right * .07f)) / .14f;
            var normal = Vector3.Normalize(up - ahead * Math.Clamp(along, -.5f, .5f) - right * Math.Clamp(across, -.4f, .4f));
            var over = Measured ? ankle[side].Y - position.Y - _ankleFloor[side] : 1;
            var grounded = 1 - Smooth(.03f, .16f, over);
            normal = Vector3.Normalize(Vector3.Lerp(up, normal, grounded));
            _slope[side] = Vector3.Normalize(Vector3.Lerp(_slope[side], normal, Math.Min(1, dt * 14)));
            if (MathF.Abs(_lift[side]) > .002f || _slope[side].Y < .9999f) level = false;
        }
        _known = true;
        var sink = Math.Min(0, Math.Min(_lift[0], _lift[1]));
        _sink += (sink - _sink) * Math.Min(1, dt * 10);
        _lean += (lean - _lean) * Math.Min(1, dt * 6);
        if (MathF.Abs(_lean) < .003f && lean == 0) _lean = 0;

        // Level ground and nothing to hold: the animator's pose is right as it is.
        if (level && MathF.Abs(_sink) < .002f && _lean == 0)
        {
            _seen = false;
            return false;
        }

        Note();
        if (MathF.Abs(_sink) >= .002f) _e.Set("Transform", _hips.T, "position", At(_hips.T) + up * _sink);
        // Leaning, the body tips over at the hips and the feet stay where they are.
        if (_lean != 0) Turn(_hips.T, About(ahead, -_lean) * Turned(_hips.T));
        for (var side = 0; side < 2; side++)
        {
            IntPtr thigh = _thigh[side].T, shin = _shin[side].T, foot = _ankle[side].T;
            var drawn = Turned(foot);
            Vector3 hip = At(thigh), knee = At(shin);
            var to = ankle[side] + new Vector3(_shift[side].X, _lift[side] + _rise[side], _shift[side].Y) - hip;
            var far = to.Length();
            if (far < .01f) continue;
            var line = to / far;
            var most = _thighLength + _shinLength;
            var d = Math.Clamp(far, most * .3f, most * .999f);
            var a = (_thighLength * _thighLength - _shinLength * _shinLength + d * d) / (2 * d);
            var h = MathF.Sqrt(Math.Max(0, _thighLength * _thighLength - a * a));
            // The knee keeps pointing the way the animator has it, and goes part of the way with a turned foot.
            var bend = knee - hip - line * Vector3.Dot(knee - hip, line);
            bend = bend.LengthSquared() < 1e-6f ? ahead : Vector3.Normalize(bend);
            if (_twist[side] != 0)
            {
                bend = Vector3.Transform(bend, About(up, _twist[side] * .5f));
                bend -= line * Vector3.Dot(bend, line);
                bend = bend.LengthSquared() < 1e-6f ? ahead : Vector3.Normalize(bend);
            }
            Aim(thigh, knee - hip, line * a + bend * h);
            var bent = At(shin);
            Aim(shin, At(foot) - bent, hip + line * d - bent);
            Turn(foot, About(up, _twist[side]) * Between(up, _slope[side]) * drawn);
        }
        Wrote();
        return true;
    }

    private void Hold(int side, Vector2 at, float facing)
    {
        _held[side] = true;
        _ball[side] = false;
        _plant[side] = at;
        _plantYaw[side] = facing;
    }

    /// <summary>Standing: moves a foot that is on its way, and picks the next one up when a foot is too far
    /// from where it belongs.</summary>
    private void Step(float dt, Vector2* flat, Vector2 here, float yaw, float lead, float rate, bool wide)
    {
        _pause -= dt;
        for (var side = 0; side < 2; side++)
        {
            if (_step[side] < 0) continue;
            _step[side] = Math.Min(1, _step[side] + dt / _stepTime[side]);
            // It comes down where the stand has the foot once the body has turned all the way.
            var land = Round(flat[side], here, lead);
            var facing = yaw + lead;
            var s = Smooth(0, 1, _step[side]);
            _shift[side] = Vector2.Lerp(_from[side], land, s) - flat[side];
            _twist[side] = RoamEngine.Turn(yaw, _fromYaw[side] + RoamEngine.Turn(_fromYaw[side], facing) * s);
            _rise[side] = _stepHigh[side] * MathF.Sin(MathF.PI * _step[side]);
            if (_step[side] < 1) continue;
            _step[side] = -1;
            _rise[side] = 0;
            _pause = .03f;
            Hold(side, land, facing);
        }
        if (_step[0] >= 0 || _step[1] >= 0 || _pause > 0) return;

        // The foot further from its place goes first. Level, the one on the side of the turn opens the way,
        // and after that they take turns. A small step is not worth taking while nothing else moves.
        var pick = -1;
        var worst = 1f;
        var gap = 0f;
        for (var side = 0; side < 2; side++)
        {
            if (!_held[side]) continue;
            var land = Round(flat[side], here, lead);
            var apart = (land - _plant[side]).Length();
            var off = apart / (wide ? .1f : .025f) + MathF.Abs(RoamEngine.Turn(_plantYaw[side], yaw + lead)) / (wide ? .32f : .06f);
            if (off < 1) continue;
            if (_stepped >= 0 ? side != _stepped : (lead > 0) == (side == 1)) off += .25f;
            if (off > worst) (pick, worst, gap) = (side, off, apart);
        }
        if (pick < 0)
        {
            if (!_held[0] || !_held[1] || MathF.Abs(lead) < .01f) _stepped = -1;
            return;
        }
        _held[pick] = false;
        _step[pick] = 0;
        _from[pick] = _plant[pick];
        _fromYaw[pick] = _plantYaw[pick];
        // Quicker in a quick turn, higher for a long step.
        _stepTime[pick] = Math.Clamp(.27f - rate * .022f, .14f, .27f);
        _stepHigh[pick] = Math.Clamp(.028f + gap * .16f, .028f, .07f);
        _stepped = pick;
    }
}
