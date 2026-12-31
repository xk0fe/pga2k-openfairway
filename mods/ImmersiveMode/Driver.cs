using System;
using System.Numerics;
using OpenFairway.Mods.Climb;

namespace OpenFairway.Mods.Immersive;

/// <summary>The golfer at the wheel. The clip sits them in the seat with both hands on the wheel, and this
/// class moves them as driving does, on top of the pose the animator has drawn for the frame: the hands go
/// round with the wheel, the body is thrown forward under the brake and out of a bend, and the head turns to
/// where the cart is going. The arms are fitted afterwards, so the hands stay on the wheel whatever the body
/// does.</summary>
internal sealed unsafe class Driver
{
    private struct Bone
    {
        internal IntPtr T;
        internal Quaternion Rest, Written;
    }

    private readonly RoamEngine _e;
    // Spine, chest, neck, head, then upper arm, forearm and hand of the left and of the right.
    private readonly Bone[] _bones = new Bone[10];
    private const int Spine = 0, Chest = 1, Neck = 2, Head = 3, Arms = 4;
    private bool _seen, _measured;

    /// <summary>True once it is known where the wheel is.</summary>
    internal bool Measured => _measured;
    private readonly Vector3[] _grip = new Vector3[2];
    private Vector3 _hub;
    private float _turn, _sway, _nod, _look;

    // The steering column, in the driver's own space: up and back, towards their chest.
    private static readonly Vector3 Column = Vector3.Normalize(new Vector3(0, .64f, -.77f));

    internal Driver(RoamEngine e, IntPtr animator)
    {
        _e = e;
        var ids = new[] { 7, 8, 9, 10, 13, 15, 17, 14, 16, 18 };
        for (var i = 0; i < ids.Length; i++)
        {
            var id = ids[i];
            var bone = e.Call("Animator", "GetBoneTransform", animator, (IntPtr)(&id));
            if (bone != IntPtr.Zero) _bones[i].T = e.Keep(bone);
            else if (i >= Arms || i == Spine) throw new InvalidOperationException("The skeleton has no arms to steer with");
        }
    }

    private Quaternion Local(IntPtr t) => RoamEngine.Value<Quaternion>(_e.Call("Transform", "get_localRotation", t));
    private Vector3 At(int bone) => _e.Position(_bones[bone].T);

    /// <summary>Puts every bone back as the animator drew it, if the animator did not draw this frame.</summary>
    private void Prepare()
    {
        for (var i = 0; i < _bones.Length; i++)
        {
            ref var bone = ref _bones[i];
            if (bone.T == IntPtr.Zero) continue;
            var now = Local(bone.T);
            if (_seen && MathF.Abs(Quaternion.Dot(now, bone.Written)) > .9999995f) _e.Set("Transform", bone.T, "localRotation", bone.Rest);
            else bone.Rest = now;
        }
    }

    /// <summary>Hands the skeleton back as the animator left it.</summary>
    internal void Release()
    {
        if (!_seen) return;
        _seen = false;
        foreach (var bone in _bones)
            if (bone.T != IntPtr.Zero && _e.Alive(bone.T) && MathF.Abs(Quaternion.Dot(Local(bone.T), bone.Written)) > .9999995f)
                _e.Set("Transform", bone.T, "localRotation", bone.Rest);
        (_turn, _sway, _nod, _look) = (0, 0, 0, 0);
    }

    /// <summary>Learns where the wheel is from the driving clip, drawn by itself: between the hands.</summary>
    /// <param name="root">Where the golfer's root is, and how it is turned.</param>
    internal void Measure(Vector3 root, Quaternion turn)
    {
        var back = Quaternion.Inverse(turn);
        _grip[0] = Vector3.Transform(At(Arms + 2) - root, back);
        _grip[1] = Vector3.Transform(At(Arms + 5) - root, back);
        _hub = (_grip[0] + _grip[1]) / 2;
        _measured = (_grip[0] - _grip[1]).Length() > .1f;
    }

    private void Twist(int index, Quaternion turn)
    {
        var bone = _bones[index].T;
        if (bone != IntPtr.Zero) _e.Set("Transform", bone, "rotation", Quaternion.Normalize(turn * _e.Rotation(bone)));
    }

    private static Quaternion Between(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var dot = Vector3.Dot(from, to);
        if (dot > .999999f) return Quaternion.Identity;
        if (dot < -.999999f) return Quaternion.CreateFromAxisAngle(Vector3.Normalize(Vector3.Cross(from, MathF.Abs(from.Y) < .9f ? Vector3.UnitY : Vector3.UnitX)), MathF.PI);
        return Quaternion.Normalize(new Quaternion(Vector3.Cross(from, to), 1 + dot));
    }

    private void Aim(int index, Vector3 from, Vector3 to)
    {
        if (from.LengthSquared() < 1e-8f || to.LengthSquared() < 1e-8f) return;
        Twist(index, Between(from, to));
    }

    /// <summary>To be called after the driving clip has been drawn for the frame.</summary>
    /// <param name="root">Where the golfer's root is, and how the cart has it turned.</param>
    /// <param name="steering">How far the wheel is turned, -1 to 1, to the right above zero.</param>
    /// <param name="pull">How hard the cart gains speed, metres a second squared: braking below zero.</param>
    /// <param name="side">How hard a bend pushes, to the right above zero.</param>
    internal void Update(float dt, Vector3 root, Quaternion turn, float steering, float pull, float side)
    {
        Prepare();
        _turn += (Math.Clamp(steering, -1, 1) * 1.05f - _turn) * Math.Min(1, dt * 12);
        _sway += (Math.Clamp(side * .0085f, -.06f, .06f) - _sway) * Math.Min(1, dt * 6);
        _nod += (Math.Clamp(-pull * .0065f, -.03f, .06f) - _nod) * Math.Min(1, dt * 7);
        _look += (Math.Clamp(steering, -1, 1) * .5f - _look) * Math.Min(1, dt * 4);
        Vector3 up = Vector3.Transform(Vector3.UnitY, turn), ahead = Vector3.Transform(Vector3.UnitZ, turn), right = Vector3.Transform(Vector3.UnitX, turn);

        // A bend to the right throws the body to the left, the brake throws it forward. The head goes less
        // far than the chest: people keep their eyes level.
        var thrown = Quaternion.CreateFromAxisAngle(ahead, _sway) * Quaternion.CreateFromAxisAngle(right, _nod);
        if (MathF.Abs(_sway) > .0005f || MathF.Abs(_nod) > .0005f)
        {
            Twist(Spine, Quaternion.Slerp(Quaternion.Identity, thrown, .6f));
            Twist(Chest, Quaternion.Slerp(Quaternion.Identity, thrown, .4f));
            Twist(Neck, Quaternion.Slerp(Quaternion.Identity, Quaternion.Inverse(thrown), .55f));
        }
        if (MathF.Abs(_look) > .002f)
        {
            Twist(Neck, Quaternion.CreateFromAxisAngle(up, _look * .4f));
            Twist(Head, Quaternion.CreateFromAxisAngle(up, _look * .6f));
        }

        if (_measured)
        {
            var column = Vector3.Transform(Column, turn);
            var round = Quaternion.CreateFromAxisAngle(Column, _turn);
            for (var side2 = 0; side2 < 2; side2++)
            {
                int upper = Arms + side2 * 3, lower = upper + 1, hand = upper + 2;
                var drawn = _e.Rotation(_bones[hand].T);
                var target = root + Vector3.Transform(_hub + Vector3.Transform(_grip[side2] - _hub, round), turn);
                Vector3 shoulder = At(upper), elbow = At(lower), wrist = At(hand);
                float a = (elbow - shoulder).Length(), b = (wrist - elbow).Length();
                var to = target - shoulder;
                var far = to.Length();
                if (far < .01f || a < .01f || b < .01f) continue;
                var line = to / far;
                var d = Math.Clamp(far, (a + b) * .25f, (a + b) * .999f);
                var x = (a * a - b * b + d * d) / (2 * d);
                var h = MathF.Sqrt(Math.Max(0, a * a - x * x));
                // The elbow keeps pointing the way the clip has it.
                var bend = elbow - shoulder - line * Vector3.Dot(elbow - shoulder, line);
                bend = bend.LengthSquared() < 1e-6f ? -up : Vector3.Normalize(bend);
                Aim(upper, elbow - shoulder, line * x + bend * h);
                var bent = At(lower);
                Aim(lower, At(hand) - bent, shoulder + line * d - bent);
                // The hand goes round with the rim it holds.
                _e.Set("Transform", _bones[hand].T, "rotation", Quaternion.Normalize(Quaternion.CreateFromAxisAngle(column, _turn) * drawn));
            }
        }

        for (var i = 0; i < _bones.Length; i++)
            if (_bones[i].T != IntPtr.Zero) _bones[i].Written = Local(_bones[i].T);
        _seen = true;
    }
}
