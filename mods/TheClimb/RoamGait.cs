using System;
using System.Numerics;

namespace OpenFairway.Mods.Climb;

/// <summary>How the golfer moves on foot. Standing, walking and running are animation clips (see
/// <see cref="RoamMoves"/>) that the game's own animator plays and blends: this class decides how much of each
/// and keeps them in step with the speed over the ground. After the animator has drawn a frame the legs are
/// fitted to the ground (see <see cref="RoamLegs"/>), the body leans into a bend, and the head turns to
/// whoever is near.</summary>
internal sealed unsafe class RoamGait
{
    private readonly RoamEngine _e;
    private readonly Puppet _puppet;
    private readonly RoamMoves _moves;
    private readonly RoamLegs _legs;
    private readonly RoamGaze? _gaze;
    private readonly (IntPtr Script, IntPtr Copy)[] _followers;
    private float _size;                        // how much more ground the clips cover on this body than on their own
    private float _walkPace, _runPace;          // what the clips cover on this body, metres a second
    private readonly float[] _back = new float[2];
    private readonly bool[] _down = new bool[2];
    private float _stepped, _covered, _due;
    private float _phase = Passing, _idle, _going, _run;

    internal static System.Text.StringBuilder? Trace;

    /// <summary>Other clips of the puppet laid over standing, walking and running: how much of each, by its
    /// track, and where in it. What they leave of the pose is shared out as usual. Sitting down is one.</summary>
    internal readonly float[] Over;
    internal readonly double[] OverAt;

    /// <summary>True to leave the feet where the clips have them, for a pose that is not standing on the
    /// ground: held feet are let go gently.</summary>
    internal bool Free;

    /// <summary>Where in a stride one foot passes the other: one is on the ground under the body, the other
    /// in the air beside it. Half a stride on, the feet have changed places. It is the pose nearest to
    /// standing, so a walk begins and ends there: the foot on the ground stays where it is, and the other
    /// lifts off or is put down.</summary>
    private const float Passing = .26f;

    /// <summary>True in the part of a stride where the feet are far apart. Stopping then would drag them
    /// together, so the golfer finishes the step first.</summary>
    internal bool MidStride
    {
        get
        {
            if (_going < 1 || _run > .3f) return false;
            var from = MathF.Abs((_phase - Passing + 1) % .5f);
            return Math.Min(from, .5f - from) > .09f;
        }
    }

    /// <summary>True while a foot is being put somewhere else, standing.</summary>
    internal bool Stepping => _legs.Stepping >= 0;

    /// <summary>True when nothing of the pose is walking or running any more.</summary>
    internal bool Standing => _going <= 0;

    /// <summary>The speeds this body walks and runs at with a natural stride, metres a second.</summary>
    internal readonly float WalkSpeed, RunSpeed;

    /// <param name="animator">The character. Its skeleton has to be a human one.</param>
    /// <param name="puppet">Plays the clips of <paramref name="moves"/> on it, in their order.</param>
    /// <param name="ground">Height of the course under a point.</param>
    internal RoamGait(RoamEngine e, IntPtr animator, Puppet puppet, RoamMoves moves, Func<Vector3, float> ground)
    {
        _e = e;
        _puppet = puppet;
        _moves = moves;
        _followers = e.Followers(e.ObjectOf(animator));
        Over = new float[puppet.Lengths.Length];
        OverAt = new double[puppet.Lengths.Length];
        _legs = new RoamLegs(e, animator, ground);
        try { _gaze = new RoamGaze(e, animator); } catch (InvalidOperationException) { }

        // A clip covers ground in proportion to the legs it plays on.
        Size(Math.Clamp(_legs.Length / moves.Legs, .7f, 1.4f) * .95f);
        // The walk in the library is a stroll: played a third faster it is the walk of somebody with a job to
        // do. The run is fast, and is held back a little.
        WalkSpeed = _walkPace * 1.36f;
        RunSpeed = _runPace * .92f;
    }

    private void Size(float size)
    {
        _size = size;
        _walkPace = _moves.Speeds[RoamMoves.Walk] * size;
        _runPace = _moves.Speeds[RoamMoves.Run] * size;
    }

    /// <summary>Hands the skeleton back as the animator left it.</summary>
    internal void Release()
    {
        _legs.Release();
        _gaze?.Release();
    }

    private static float Smooth(float from, float to, float x) { x = Math.Clamp((x - from) / (to - from), 0, 1); return x * x * (3 - 2 * x); }
    private static float Mix(float a, float b, float t) => a + (b - a) * t;
    private static float Toward(float value, float target, float step) => value < target ? Math.Min(target, value + step) : Math.Max(target, value - step);

    // ---- every frame ----------------------------------------------------------------------------------------

    /// <param name="position">Where the character stands, on the ground. Its root has been put there already.</param>
    /// <param name="speed">How fast it moves over the ground, metres a second.</param>
    /// <param name="turning">How fast it turns, radians a second to the right.</param>
    /// <param name="lead">How far it is still going to turn where it stands, radians to the right.</param>
    /// <param name="look">Something to look at, or nothing.</param>
    internal void Update(float dt, Vector3 position, float yaw, float speed, float turning, float lead, Vector3? look)
    {
        var stepped = _stepped;
        _legs.Prepare();
        Blend(dt, position, yaw, speed);
        Fit(position, yaw, turning, stepped);
        // Running round a bend the body leans into it.
        var lean = Math.Clamp(turning * Math.Max(0, speed - 1.6f) * .014f, -.12f, .12f) * Smooth(0, 1, _going);
        _legs.Stand(dt, position, yaw, _going, lead, MathF.Abs(lean) < .004f ? 0 : lean, keep: !Free, free: Free);
        if (Trace != null)
        {
            Vector3 l = _legs.AnkleAt(0), r = _legs.AnkleAt(1), tl = _legs.ToesAt(0), tr = _legs.ToesAt(1);
            Trace.AppendLine(FormattableString.Invariant($"{dt:0.#####} {_phase:0.####} {speed:0.###} {position.X:0.####} {position.Y:0.####} {position.Z:0.####} {l.X:0.####} {l.Y:0.####} {l.Z:0.####} {r.X:0.####} {r.Y:0.####} {r.Z:0.####} {_going:0.###} {_run:0.###} {_size:0.####} {(_legs.Held(0) ? 1 : 0)} {(_legs.Held(1) ? 1 : 0)} {yaw:0.####} {_legs.Rise(0):0.####} {_legs.Rise(1):0.####} {_legs.Off(0):0.####} {_legs.Off(1):0.####} {tl.X:0.####} {tl.Y:0.####} {tl.Z:0.####} {tr.X:0.####} {tr.Y:0.####} {tr.Z:0.####} {_legs.Over(0).Ankle:0.####} {_legs.Over(0).Toes:0.####} {_legs.Over(1).Ankle:0.####} {_legs.Over(1).Toes:0.####}"));
        }
        _gaze?.Update(dt, yaw, look);
        _e.Follow(_followers);
    }

    /// <summary>Sets how much of each clip the animator plays, and where in the stride they are. Walk and run
    /// share one stride, so a foot that is down in one is down in the other while they blend.</summary>
    private void Blend(float dt, Vector3 position, float yaw, float speed)
    {
        var going = speed > .2f;
        if (going && _going <= 0)
        {
            // Setting off, one foot lifts at once and the other stays where it is. After a turn it is the foot
            // that was left behind, otherwise the one that stands further back.
            var ahead = RoamEngine.Forward(yaw);
            var left = Vector3.Dot(_legs.AnkleAt(0) - position, ahead) < Vector3.Dot(_legs.AnkleAt(1) - position, ahead);
            if (MathF.Abs(_legs.Off(0) - _legs.Off(1)) > .06f) left = _legs.Off(0) > _legs.Off(1);
            _phase = Passing + (left ? .5f : 0);
        }
        _going = Toward(_going, going ? 1 : 0, dt / (going ? .2f : .26f));
        _run = Toward(_run, Smooth(WalkSpeed * 1.25f, RunSpeed * .8f, speed), dt * 3.5f);

        // A stride takes as long as the speed needs for the feet to stay where they land.
        var walk = Math.Clamp(speed / _walkPace, .75f, 1.65f);
        var run = Math.Clamp(speed / _runPace, .8f, 1.15f);
        var strides = Mix(walk / _moves.Lengths[RoamMoves.Walk], run / _moves.Lengths[RoamMoves.Run], _run);
        // Coming to a stop the stride stands still and fades into standing: the lifted foot is put down.
        _stepped = going ? dt * strides : 0;
        _phase = (_phase + _stepped) % 1;
        _idle = (_idle + dt) % _moves.Lengths[RoamMoves.Idle];

        var move = Smooth(0, 1, _going);
        // The character may have more clips than the ones blended here: those stay out of the pose.
        var count = _puppet.Lengths.Length;
        var weights = stackalloc float[count];
        var times = stackalloc double[count];
        new Span<float>(weights, count).Clear();
        new Span<double>(times, count).Clear();
        weights[RoamMoves.Run] = move * _run;
        weights[RoamMoves.Walk] = move * (1 - _run);
        weights[RoamMoves.Idle] = Math.Max(0, 1 - move);
        times[RoamMoves.Idle] = _idle;
        times[RoamMoves.Walk] = _phase * _moves.Lengths[RoamMoves.Walk];
        times[RoamMoves.Run] = _phase * _moves.Lengths[RoamMoves.Run];
        var over = 0f;
        for (var i = 0; i < count; i++) over += Over[i];
        if (over > 0)
        {
            var rest = 1 - Math.Min(1, over);
            for (var i = 0; i < count; i++)
            {
                weights[i] *= rest;
                if (Over[i] <= 0) continue;
                weights[i] += Over[i] / Math.Max(1, over);
                times[i] = OverAt[i];
            }
        }
        _puppet.Mix(new ReadOnlySpan<float>(weights, count), new ReadOnlySpan<double>(times, count));
    }

    /// <summary>Learns how much ground a stride covers on this body. A foot on the ground goes back under the
    /// body exactly as fast as the body should go forward. How far it went since the last frame, against how
    /// far the clip says, is the size of this body next to the one the clips were made on. With that the
    /// stride keeps time with the speed, and feet stay where they land.</summary>
    /// <param name="stepped">The part of a stride the pose on screen has moved on by.</param>
    private void Fit(Vector3 position, float yaw, float turning, float stepped)
    {
        var steady = _going >= 1 && (_run <= 0 || _run >= 1) && MathF.Abs(turning) < .3f && stepped > 0;
        var clip = _run > .5f ? RoamMoves.Run : RoamMoves.Walk;
        var ahead = RoamEngine.Forward(yaw);
        for (var side = 0; side < 2; side++)
        {
            var back = -Vector3.Dot(_legs.AnkleAt(side) - position, ahead);
            var down = steady && _legs.Down(side, position);
            if (down && _down[side])
            {
                _covered += back - _back[side];
                _due += stepped * _moves.Lengths[clip] * _moves.Speeds[clip];
            }
            (_back[side], _down[side]) = (back, down);
        }
        // Over a few steps of both feet, part of the way to what was seen, and never far from what the legs say.
        if (_due < 1.6f) return;
        var seen = _covered / _due;
        if (seen > _size * .85f && seen < _size * 1.15f) Size(Mix(_size, seen, .4f));
        _covered = _due = 0;
    }
}

/// <summary>Turns a head to somebody: a standing person's to the golfer coming close, the golfer's to whoever
/// they talk to.</summary>
internal sealed unsafe class RoamGaze
{
    private readonly RoamEngine _e;
    private readonly IntPtr _neck, _head;
    private Quaternion _neckRest, _neckWritten, _headRest, _headWritten;
    private bool _seen;
    private float _yaw, _pitch;

    internal RoamGaze(RoamEngine e, IntPtr animator)
    {
        _e = e;
        int neck = 9, head = 10;
        _neck = e.Keep(e.Call("Animator", "GetBoneTransform", animator, (IntPtr)(&neck)));
        _head = e.Keep(e.Call("Animator", "GetBoneTransform", animator, (IntPtr)(&head)));
        if (_head == IntPtr.Zero) throw new InvalidOperationException("The skeleton has no head");
    }

    private Quaternion Local(IntPtr t) => RoamEngine.Value<Quaternion>(_e.Call("Transform", "get_localRotation", t));

    private void Rest(IntPtr bone, ref Quaternion rest, Quaternion written)
    {
        if (bone == IntPtr.Zero) return;
        var now = Local(bone);
        if (_seen && MathF.Abs(Quaternion.Dot(now, written)) > .9999995f) _e.Set("Transform", bone, "localRotation", rest);
        else rest = now;
    }

    /// <summary>Hands the head back as the animator left it.</summary>
    internal void Release()
    {
        if (!_seen) return;
        _seen = false;
        void Back(IntPtr bone, Quaternion rest, Quaternion written)
        {
            if (bone != IntPtr.Zero && _e.Alive(bone) && MathF.Abs(Quaternion.Dot(Local(bone), written)) > .9999995f) _e.Set("Transform", bone, "localRotation", rest);
        }
        Back(_neck, _neckRest, _neckWritten);
        Back(_head, _headRest, _headWritten);
    }

    /// <param name="yaw">The way the person faces.</param>
    /// <param name="target">What to look at, or nothing to look ahead.</param>
    /// <returns>True if the skeleton was changed.</returns>
    internal bool Update(float dt, float yaw, Vector3? target)
    {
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
        var turned = MathF.Abs(_yaw) > .003f || MathF.Abs(_pitch) > .003f;
        if (turned)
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
        }
        if (_neck != IntPtr.Zero) _neckWritten = Local(_neck);
        _headWritten = Local(_head);
        _seen = true;
        return turned;
    }
}
