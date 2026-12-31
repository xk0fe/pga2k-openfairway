using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenFairway.API;
using OpenFairway.Mods.Climb;

namespace OpenFairway.Mods.Immersive;

/// <summary>Who stands at a ball, waiting to play.</summary>
internal readonly record struct Address(IntPtr Player, IntPtr Model, IntPtr Animator, IntPtr ShotCamera, Vector3 Position, bool Local, bool Online, int Hole);

/// <summary>What the mod reads of a round that is under way.</summary>
internal static class Rounds
{
    /// <summary>The camera that waits for a shot, while it is the one in use and nobody has borrowed it.</summary>
    internal static IntPtr ShotCamera(RoamEngine e, IntPtr manager)
    {
        if (!e.Alive(manager) || !e.Enabled(manager)) return IntPtr.Zero;
        var camera = e.Call("CameraManager", "get_CurrentCamera", manager);
        if (!e.Alive(camera) || !e.Enabled(camera)) return IntPtr.Zero;
        return e.Rt.GetClassName(e.Rt.GetClass(camera)).Contains("PreShot") ? camera : IntPtr.Zero;
    }

    internal static IntPtr Game(RoamEngine e) => e.Rt.FindObjectsOfType(e.Class("Game")).FirstOrDefault(e.Alive);

    /// <summary>The golfer whose turn it is, standing at their ball.</summary>
    internal static bool At(RoamEngine e, IntPtr shotCamera, out Address at)
    {
        at = default;
        var rt = e.Rt;
        var game = Game(e);
        var turn = IntPtr.Zero;
        var hole = -1;
        if (game != IntPtr.Zero)
        {
            var kind = rt.GetClass(game);
            var current = rt.FindMethod(kind, "get_CurrentPlayer", 0);
            if (current != IntPtr.Zero) turn = rt.Invoke(current, game);
            var index = rt.FindMethod(kind, "get_CurrentHoleIndex", 0);
            if (index != IntPtr.Zero) hole = RoamEngine.Value<int>(rt.Invoke(index, game));
        }
        var online = false;
        IntPtr chosen = IntPtr.Zero, model = IntPtr.Zero, animator = IntPtr.Zero, controller = IntPtr.Zero;
        foreach (var player in rt.FindObjectsOfType(e.Class("Player")))
        {
            if (!e.Alive(player)) continue;
            var kind = rt.GetClass(player);
            var driver = rt.GetField<IntPtr>(player, kind, "m_playerController");
            if (e.Alive(driver) && rt.GetClassName(rt.GetClass(driver)).Contains("Network")) online = true;
            if (chosen != IntPtr.Zero || (turn != IntPtr.Zero && driver != turn)) continue;
            var candidate = rt.GetField<IntPtr>(player, kind, "m_playerModel");
            if (!e.Alive(candidate) || !e.Flag("GameObject", "get_activeInHierarchy", e.ObjectOf(candidate))) continue;
            foreach (var a in e.ComponentsBelow(e.ObjectOf(candidate), "Animator"))
            {
                if (!e.Flag("Animator", "get_isHuman", a) || !e.Flag("GameObject", "get_activeInHierarchy", e.ObjectOf(a))) continue;
                (chosen, model, animator, controller) = (player, candidate, a, driver);
                break;
            }
        }
        if (chosen == IntPtr.Zero) return false;
        // Somebody at this keyboard or gamepad: not a recorded round, a made-up opponent or a player elsewhere.
        var local = e.Alive(controller) && rt.GetClassName(rt.GetClass(controller)).Contains("Local");
        at = new Address(chosen, model, animator, shotCamera, e.Position(e.TransformOf(animator)), local, online, hole);
        return true;
    }

    /// <summary>True once the game lets the golfer swing: the shot is set up.</summary>
    internal static bool CanHit(RoamEngine e, IntPtr player)
    {
        var can = e.Rt.FindMethod(e.Rt.GetClass(player), "get_CanHitBall", 0);
        return can == IntPtr.Zero || RoamEngine.Value<byte>(e.Rt.Invoke(can, player)) != 0;
    }
}

/// <summary>What the player asks for in one frame.</summary>
internal readonly record struct StrollInput(Vector2 Move, float Look, bool Use, bool Run);

/// <summary>Going to the ball. The round has moved on to the next shot and waits for it: here its golfer is put
/// back where the last shot was played from and goes to the ball on foot, or in a golf cart. The camera is
/// borrowed for that. Dispose hands the golfer and the camera back, and the game stands the golfer at the ball
/// as it had them.</summary>
internal sealed unsafe class Stroll : IDisposable
{
    private readonly RoamEngine _e;
    private readonly IntPtr _body, _bodyObject, _animator, _positioning, _manager, _shotCamera, _camera, _terrain, _grip, _game, _surface;
    private readonly List<IntPtr> _objects = new(), _materials = new(), _lines = new(), _club = new(), _solvers = new();
    private readonly (IntPtr Script, IntPtr Copy)[] _followers;
    private readonly RoamMoves _moves;
    private readonly Puppet _me;
    private RoamGait? _gait;            // nothing while the golfer sits in the cart
    private int _wake;
    private float _runSpeed = 4.5f;
    private readonly int _drive = -1, _sitDown = -1, _standUp = -1;
    private readonly float _driveLength = 1, _sitDownLength = 1.3f, _standUpLength = 1;
    private readonly Driver? _driver;

    /// <summary>Getting into the cart and out of it: walking up to the seat, stepping in and sitting down,
    /// putting the hands on the wheel; and the other way round.</summary>
    private enum Board { None, Approach, In, Hands, Out }
    private Board _board;
    private float _boardTime;
    private Vector3 _boardFrom;
    private bool _onFoot;               // the auto-pilot has given the cart up for this trip
    private readonly Vector3 _origin, _from;
    private readonly Quaternion _startTurn, _startAim;
    private readonly Vector3 _startEye;
    private readonly float _terrainBase, _liftTo, _liftFrom;
    private readonly int _layer, _mask;
    private readonly bool _managerWasOn, _shotCameraWasOn;
    private readonly IntPtr _ray;
    private readonly int _rayArgs;
    private readonly byte* _hit;
    private IntPtr _marker;
    private Vector3 _position, _eye, _focus;
    private Vector3 _heading;
    private float _yaw, _view, _speed, _spin, _clock;
    private bool _pivot, _disposed;
    private float _dip;                 // the screen goes dark for getting in and out: 0 clear, 1 dark
    private int _swap;                  // 1 getting in, -1 getting out, while the screen darkens
    private float _noted;

    /// <summary>Test hook: told each step of taking the golfer over.</summary>
    internal static Action<string>? Trace;

    internal Cart? Cart { get; }
    internal bool Riding { get; private set; }
    /// <summary>How dark the screen is asked to be, 0 to 1.</summary>
    internal float Dip => _dip;
    /// <summary>Metres to where the shot is played from.</summary>
    internal float Distance => Flat(Where - _origin);
    internal float CartDistance => Cart is { Alive: true } cart ? Flat(cart.Position - _position) : float.MaxValue;
    internal bool Arrived { get; private set; }
    /// <summary>What the player can do just now, for the screen: a key and what it does.</summary>
    internal string Prompt { get; private set; } = "";
    /// <summary>Why something did not happen, for the screen. Empty again after a moment.</summary>
    internal string Note { get; private set; } = "";
    internal Vector3 Where => Riding && Cart != null ? Cart.Position : _position;
    internal float Speed => Riding && Cart != null ? MathF.Abs(Cart.Speed) : _speed;

    /// <summary>Test hooks: a swing of the camera round the golfer, the way the camera looks, and the ball as
    /// somewhere to go without a hand on the controls.</summary>
    internal float Orbit;
    internal static float Zoom = 1;
    internal float View { get => _view; set => _view = value; }
    internal bool Auto, AutoRun, AutoCart;
    private float _stuck;

    internal const float Close = 1.6f, Reach = 3.4f;
    private const int Water = 0, Green = 2, Tee = 8;

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    /// <param name="at">The golfer at the ball, as the game has just stood them.</param>
    /// <param name="from">Where the last shot was played from: the golfer's spot there.</param>
    /// <param name="assets">The mod's assets folder, where the walking, running and sitting clips are.</param>
    /// <param name="cart">A cart from an earlier shot of this round, or nothing.</param>
    /// <param name="wantCart">False to go on foot only.</param>
    internal Stroll(IGameRuntime rt, Address at, IntPtr manager, Vector3 from, string assets, Cart? cart, bool wantCart, Action<string> note)
    {
        _e = new RoamEngine(rt);
        Trace?.Invoke("taking over");
        _moves = RoamMoves.Load(_e, assets);
        _animator = _e.Keep(at.Animator);
        _manager = _e.Keep(manager);
        _shotCamera = _e.Keep(at.ShotCamera);
        _bodyObject = _e.Keep(_e.ObjectOf(_animator));
        _body = _e.Keep(_e.TransformOf(_animator));
        try { _grip = _e.Keep(rt.GetField<IntPtr>(at.Model, rt.GetClass(at.Model), "propBone")); }
        catch (Exception) { _grip = IntPtr.Zero; }
        _layer = RoamEngine.Value<int>(_e.Call("GameObject", "get_layer", _bodyObject));
        _positioning = rt.FindObjectsOfType(_e.Class("PlayerAnimation")).FirstOrDefault(p => _e.Alive(p)
            && RoamEngine.Value<byte>(_e.Call("Transform", "IsChildOf", _body, _e.TransformOf(p))) != 0);
        if (_positioning == IntPtr.Zero) throw new InvalidOperationException("the golfer cannot be released");
        _e.Keep(_positioning);
        _camera = _e.ComponentsBelow(_e.ObjectOf(_manager), "Camera").FirstOrDefault(c => _e.Enabled(c));
        if (_camera == IntPtr.Zero) _camera = _e.Call("Camera", "get_main", IntPtr.Zero);
        if (!_e.Alive(_camera)) throw new InvalidOperationException("no camera to borrow");
        _e.Keep(_camera);

        _origin = _e.Position(_body);
        _startTurn = _e.Rotation(_body);
        var cameraTransform = _e.TransformOf(_camera);
        _startEye = _e.Position(cameraTransform);
        _startAim = _e.Rotation(cameraTransform);

        Trace?.Invoke("golfer and camera found");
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
        if (_terrain == IntPtr.Zero || best > 3) throw new InvalidOperationException("no ground to walk on");
        _e.Keep(_terrain);
        // A tee is built up a little over the ground it stands on.
        _liftTo = _origin.Y - (Sample(_terrain, _origin) + _terrainBase);
        _liftFrom = Math.Clamp(from.Y - (Sample(_terrain, from) + _terrainBase), -.2f, 1.5f);
        _from = from;

        // What the ground is where: the game knows water from grass.
        _game = _e.Keep(Rounds.Game(_e));
        if (_game != IntPtr.Zero) _surface = rt.FindMethod(rt.GetClass(_game), "GetSurfaceType(UnityEngine.Vector3)", 1);
        if (_game != IntPtr.Zero && _surface == IntPtr.Zero) _surface = rt.FindMethod(rt.GetClass(_game), "GetSurfaceType", 1);

        // Solid things in the way are found by looking along the path. Not the golfer's own body.
        // Nor what is only there for effects and water: the games lay an unseen sheet over a pond for the rain.
        _mask = ~((1 << 1) | (1 << 2) | (1 << 4));
        foreach (var collider in _e.ComponentsBelow(_bodyObject, "Collider"))
            _mask &= ~(1 << RoamEngine.Value<int>(_e.Call("GameObject", "get_layer", _e.ObjectOf(collider))));
        try
        {
            var physics = _e.Class("Physics");
            _ray = rt.FindMethod(physics, "Raycast(UnityEngine.Vector3,UnityEngine.Vector3,UnityEngine.RaycastHit&,System.Single,System.Int32,UnityEngine.QueryTriggerInteraction)", 6);
            _rayArgs = 6;
            if (_ray == IntPtr.Zero)
            {
                _ray = rt.FindMethod(physics, "Raycast(UnityEngine.Vector3,UnityEngine.Vector3,UnityEngine.RaycastHit&,System.Single,System.Int32)", 5);
                _rayArgs = 5;
            }
        }
        catch (InvalidOperationException) { _ray = IntPtr.Zero; }
        _hit = (byte*)System.Runtime.InteropServices.NativeMemory.AllocZeroed(128);

        Trace?.Invoke("ground found");
        try
        {
            var clips = _moves.Clips.ToList();
            try
            {
                var seat = RoamMoves.Other(_e, assets, "openfairway-seat", "Drive", "SitDown", "StandUp");
                (_drive, _sitDown, _standUp) = (clips.Count, clips.Count + 1, clips.Count + 2);
                (_driveLength, _sitDownLength, _standUpLength) = (Math.Max(.1f, seat.Lengths[0]), Math.Max(.5f, seat.Lengths[1]), Math.Max(.5f, seat.Lengths[2]));
                clips.AddRange(seat.Clips);
            }
            catch (Exception x) when (x is InvalidOperationException or System.IO.IOException or FormatException)
            {
                note("No sitting animation, walking only: " + x.Message);
                wantCart = false;
            }
            Trace?.Invoke("clips read: " + clips.Count);
            _me = new Puppet(_e, _animator, clips, new Puppet.Move(RoamMoves.Idle, 0, 1, true), fitFeet: true);
            Trace?.Invoke("puppet made");
            _followers = _e.Followers(_bodyObject);
            _position = new Vector3(from.X, 0, from.Z);
            _position.Y = Ground(_position);
            var to = _origin - _position;
            _yaw = _view = MathF.Atan2(to.X, to.Z);
            _heading = RoamEngine.Forward(_yaw);
            if (_drive >= 0)
            {
                // Where the wheel is: where the driving clip has the hands.
                try { _driver = new Driver(_e, _animator); }
                catch (InvalidOperationException) { _driver = null; }
                Trace?.Invoke("driver " + (_driver != null));
            }
            _gait = new RoamGait(_e, _animator, _me, _moves, Footing);
            _runSpeed = _gait.RunSpeed;
            // On the way the club is put away: the golfer walks and runs with both hands free.
            if (_e.Alive(_grip))
                foreach (var part in _e.ComponentsBelow(_e.ObjectOf(_grip), "Renderer"))
                    if (_e.Alive(part) && _e.Flag("Renderer", "get_enabled", part)) _club.Add(_e.Keep(part));
            ShowClub(false);
            _e.Set("PlayerAnimation", _positioning, "DisableAutoPositioning", (byte)1);
            // The games bend the arms and plant the feet themselves, for the shot. On the way that keeps the
            // golfer reaching for the ball, and it would undo the stride of the clips.
            foreach (var script in _e.ComponentsBelow(_bodyObject, "MonoBehaviour"))
            {
                if (!_e.Alive(script) || !_e.Enabled(script)) continue;
                var kind = rt.GetClassName(rt.GetClass(script));
                if (!kind.Contains("IK") && !kind.Contains("FootStability")) continue;
                _e.Enable(script, false);
                _solvers.Add(_e.Keep(script));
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
                _lines.Add(_e.Keep(line));
            }

            Trace?.Invoke("round's view put away");
            // The cart waits beside where the shot was played: where it was left, if that is near enough.
            if (wantCart)
            {
                Cart = cart is { Alive: true } ? cart : Cart.Make(_e, note);
                if (Cart != null)
                {
                    Cart.Show(true);
                    if (Flat(Cart.Position - _position) > 14 || !Parked(Cart.Position)) BringCart();
                    else Cart.Park(Cart.Position, Cart.Yaw, Ground);
                }
            }
            _e.Place(_body, _position, _yaw);
            Trace?.Invoke("ready");
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    private void ShowClub(bool visible)
    {
        foreach (var part in _club)
            if (_e.Alive(part)) _e.Set("Renderer", part, "enabled", (byte)(visible ? 1 : 0));
    }

    // ---- the ground ----------------------------------------------------------------------------------------

    private float Sample(IntPtr terrain, Vector3 at) => RoamEngine.Value<float>(_e.Call("Terrain", "SampleHeight", terrain, (IntPtr)(&at)));

    private float Course(Vector3 at)
    {
        float Near(Vector3 spot) => Math.Clamp(1 - Flat(at - spot) / 6, 0, 1);
        return Sample(_terrain, at) + _terrainBase + _liftTo * Near(_origin) + _liftFrom * Near(_from);
    }

    /// <summary>Height of what can be stood on at a point: the course, or something built on it that is no
    /// more than a step up from where the golfer is, such as a bridge.</summary>
    internal float Ground(Vector3 at)
    {
        var course = Course(at);
        var feet = Riding && Cart != null ? Cart.Position.Y : _position.Y;
        if (_ray == IntPtr.Zero || feet == 0) return course;
        if (Look(new Vector3(at.X, feet + 1.05f, at.Z), -Vector3.UnitY, 2.1f, out var top) && top.Y > course + .1f && top.Y < feet + .5f) return top.Y;
        return course;
    }

    /// <summary>What the golfer's feet stand on: the ground, or the floor of the cart while they get in and
    /// out of it.</summary>
    private float Footing(Vector3 at) =>
        _board is Board.In or Board.Hands or Board.Out && Cart is { Alive: true } cart && cart.Floor(at) is { } floor ? floor : Ground(at);

    private static float Smooth(float from, float to, float x) { x = Math.Clamp((x - from) / (to - from), 0, 1); return x * x * (3 - 2 * x); }

    /// <summary>Looks along a line for something solid. True if there is something, and where.</summary>
    private bool Look(Vector3 from, Vector3 along, float far, out Vector3 at, int only = -1)
    {
        at = default;
        if (_ray == IntPtr.Zero) return false;
        int mask = _mask & only, triggers = 1;
        RoamEngine.Doing = "Raycast";
        var found = _rayArgs == 6
            ? _e.Rt.Invoke(_ray, IntPtr.Zero, (IntPtr)(&from), (IntPtr)(&along), (IntPtr)_hit, (IntPtr)(&far), (IntPtr)(&mask), (IntPtr)(&triggers))
            : _e.Rt.Invoke(_ray, IntPtr.Zero, (IntPtr)(&from), (IntPtr)(&along), (IntPtr)_hit, (IntPtr)(&far), (IntPtr)(&mask));
        RoamEngine.Doing = null;
        if (RoamEngine.Value<byte>(found) == 0) return false;
        at = *(Vector3*)_hit;
        return true;
    }

    private int Surface(Vector3 at)
    {
        if (_surface == IntPtr.Zero) return -1;
        RoamEngine.Doing = "GetSurfaceType";
        var kind = RoamEngine.Value<int>(_e.Rt.Invoke(_surface, _game, (IntPtr)(&at)));
        RoamEngine.Doing = null;
        return kind;
    }

    /// <summary>True if a spot is water with nothing built over it.</summary>
    private bool Wet(Vector3 at) => Surface(at) == Water && Ground(at) < Course(at) + .1f;

    /// <summary>True if something solid stands between two spots, at about the height given over the ground.</summary>
    private bool Solid(Vector3 from, Vector3 to, float height)
    {
        var start = new Vector3(from.X, Ground(from) + height, from.Z);
        var end = new Vector3(to.X, Ground(to) + height, to.Z);
        var along = end - start;
        var far = along.Length();
        return far > .01f && Look(start, along / far, far, out _);
    }

    /// <summary>True if a cart may stand at a spot: not in water, and not on a green or a tee.</summary>
    private bool Parked(Vector3 at)
    {
        var surface = Surface(at);
        return surface != Water && surface != Green && surface != Tee;
    }

    /// <summary>Stands the cart beside the golfer, pointing at the ball, on ground a cart may be on.</summary>
    private void BringCart()
    {
        if (Cart == null) return;
        var to = _origin - _position;
        var bearing = MathF.Atan2(to.X, to.Z);
        foreach (var away in new[] { 2.6f, 4.5f, 7, 10, 14, 19, 25, 32 })
            foreach (var side in new[] { 1.35f, -1.35f, 2.2f, -2.2f, 3.14f, .6f, -.6f })
            {
                var spot = _position + RoamEngine.Forward(bearing + side) * away;
                var free = true;
                // All of the cart on such ground, not just its middle.
                foreach (var corner in new[] { 0f, 1.57f, 3.14f, 4.71f })
                    if (!Parked(spot + RoamEngine.Forward(bearing + corner) * 1.3f)) free = false;
                if (!free) continue;
                Cart.Park(spot, bearing, Ground);
                return;
            }
        // Nowhere near that a cart may stand: this time it stays out of sight.
        Cart.Show(false);
    }

    /// <summary>Before the shot: a cart left in front of the golfer is moved behind them, out of the picture
    /// and out of the way of the ball. Done while the screen is dark.</summary>
    private void ClearTheShot()
    {
        if (Cart is not { Alive: true } cart) return;
        var aim = Vector3.Transform(Vector3.UnitZ, _startAim);
        aim = new Vector3(aim.X, 0, aim.Z);
        if (aim.Length() < .1f) return;
        aim = Vector3.Normalize(aim);
        var gap = cart.Position - _origin;
        gap.Y = 0;
        if (gap.Length() > 30 || Vector3.Dot(gap, aim) < -1.5f) return;
        var bearing = MathF.Atan2(aim.X, aim.Z);
        var right = RoamEngine.Right(bearing);
        foreach (var back in new[] { 5f, 7, 9, 12, 16, 21 })
            foreach (var side in new[] { -3.5f, 3.5f, -6, 6, 0, -10, 10 })
            {
                var spot = _origin - aim * back + right * side;
                var free = !Wet(spot);
                foreach (var corner in new[] { 0f, 1.57f, 3.14f, 4.71f })
                    if (!Parked(spot + RoamEngine.Forward(bearing + corner) * 1.3f)) free = false;
                if (!free) continue;
                cart.Park(spot, bearing, Ground);
                return;
            }
        cart.Show(false);
    }

    // ---- every frame ---------------------------------------------------------------------------------------

    internal bool Alive => !_disposed && _e.Alive(_body) && _e.Alive(_camera);

    private void Tell(string note) => (Note, _noted) = (note, _clock + 2.5f);

    internal void Update(float dt, StrollInput input)
    {
        _clock += dt;
        if (Note.Length > 0 && _clock > _noted) Note = "";
        var move = input.Move;
        var run = input.Run;
        var use = input.Use;
        if (Auto)
        {
            // Without a hand on the controls: to the cart and into it for a long way, as near the ball as a
            // cart may go, out, and the rest on foot.
            var to = _origin - Where;
            var far = Flat(to);
            if (Riding && Cart != null)
            {
                var slowing = Cart.Speed * Cart.Speed / 6 + 7;
                _stuck = MathF.Abs(Cart.Speed) < .2f ? _stuck + dt : 0;
                if (far < slowing || _stuck > 1.2f)
                {
                    move = Vector2.Zero;
                    use = MathF.Abs(Cart.Speed) < .3f;
                    // Held up by something: the rest of this trip is walked.
                    if (use && far >= slowing) _onFoot = true;
                }
                else move = new Vector2(Math.Clamp(RoamEngine.Turn(Cart.Yaw, MathF.Atan2(to.X, to.Z)) * 2, -1, 1), 1);
            }
            else
            {
                _stuck = 0;
                if (AutoCart && !_onFoot && far > 60 && Cart is { Alive: true } cart && CartDistance < 45 && _drive >= 0)
                {
                    to = cart.Beside(-1.3f) - _position;
                    use = CartDistance < Reach && _board == Board.None;
                }
                var bearing = MathF.Atan2(to.X, to.Z) - _view;
                move = Flat(to) < .4f ? Vector2.Zero : new Vector2(MathF.Sin(bearing), MathF.Cos(bearing));
                run = AutoRun;
            }
        }
        _view += input.Look * 2.2f * dt;

        // A cart that stands still rides on its springs: somebody gets in, or has just got out.
        if (!Riding && Cart is { Alive: true } standing && MathF.Abs(standing.Speed) <= .02f && CartDistance < 40) standing.Rest(dt, Ground);
        if (_board != Board.None && !Boarding(dt, move, input.Look))
        {
            Prompt = "";
            Camera(dt);
            Marker(dt);
            return;
        }

        // Without the clips for it, getting in and out happens behind a blink of the screen.
        if (_swap != 0)
        {
            _dip = Math.Min(1, _dip + dt / .16f);
            if (_dip >= 1)
            {
                if (_swap > 0) Sit(); else Stand();
                _swap = 0;
            }
            move = Vector2.Zero;
        }
        else if (_dip > 0 && (Riding || _gait != null)) _dip = Math.Max(0, _dip - dt / .24f);

        if (Riding && Cart != null) Ride(dt, move, input.Look);
        else Walk(dt, move, run, input.Look);

        var near = !Riding && Cart is { Alive: true } && CartDistance < Reach;
        if (use && _swap == 0 && _dip <= 0)
        {
            if (Riding && Cart != null)
            {
                if (MathF.Abs(Cart.Speed) >= 1.2f) Tell("Stop the cart to get out");
                else if (_standUp >= 0 && Clear(Cart.Door, Cart)) Alight();
                else _swap = -1;
            }
            else if (near && _drive >= 0)
            {
                if (_sitDown >= 0 && _gait != null) (_board, _boardTime) = (Board.Approach, 0);
                else _swap = 1;
            }
        }
        Prompt = Riding ? (Cart != null && MathF.Abs(Cart.Speed) < 1.2f ? "GET OUT" : "") : near && _drive >= 0 ? "DRIVE THE CART" : "";
        if (!Riding && _swap == 0 && _board == Board.None && Flat(_position - _origin) < Close) Arrived = true;

        Camera(dt);
        Marker(dt);
    }

    private void Walk(float dt, Vector2 move, bool run, float look)
    {
        if (_gait is not { } gait)
        {
            // Just out of the cart: the animator draws the golfer standing before the legs are fitted again.
            _e.Place(_body, _position, _yaw);
            Pose(RoamMoves.Idle, 0);
            _e.Follow(_followers);
            if (--_wake > 0) return;
            _gait = new RoamGait(_e, _animator, _me, _moves, Footing);
            return;
        }
        var pace = 0f;
        var faced = _yaw;
        var lead = 0f;
        if (move.Length() > .15f)
        {
            // A stick pushed part of the way walks slowly.
            var push = Math.Min(1, move.Length());
            var to = RoamEngine.Right(_view) * move.X + RoamEngine.Forward(_view) * move.Y;
            var off = RoamEngine.Turn(_yaw, MathF.Atan2(to.X, to.Z));
            // Standing, and asked to go another way: the golfer turns round first, a foot at a time, and sets
            // off when the foot that leads the turn is down.
            _pivot = _speed <= .2f && (_pivot ? MathF.Abs(off) > .45f || gait.Stepping : gait.Standing && MathF.Abs(off) > 1);
            if (_pivot)
            {
                _yaw += Math.Clamp(off, -6.5f * dt, 6.5f * dt);
                lead = off - RoamEngine.Turn(faced, _yaw);
            }
            else
            {
                // The golfer goes the way they face and comes round to where the stick points, slower through
                // a sharp turn.
                pace = (run ? gait.RunSpeed : gait.WalkSpeed * Math.Max(.62f, push)) * (1 - .45f * Math.Clamp((MathF.Abs(off) - .7f) / 1.7f, 0, 1));
                var rate = (_speed > 2.6f ? 5.5f : 6.5f) * dt;
                _yaw += Math.Clamp(off, -rate, rate);
                _heading = RoamEngine.Forward(_yaw);
            }
        }
        else _pivot = false;
        // Asked to stop in the middle of a step, the golfer finishes the step.
        if (pace <= 0 && lead == 0 && _speed > .2f && _speed <= gait.WalkSpeed * 1.25f && gait.MidStride) pace = _speed;
        _speed = pace > _speed ? Math.Min(pace, _speed + (run ? 6.5f : 8) * dt) : Math.Max(pace, _speed - 10 * dt);
        if (_speed > 0)
        {
            var next = _position + _heading * _speed * dt;
            // Water, and whatever is solid: a tree, a wall, the cart.
            var ahead = _position + _heading * .55f;
            if (Wet(ahead)) { next = _position; Tell("Water: go round, or skip to the ball"); }
            else if (Solid(_position + _heading * .3f, _position + _heading * .75f, 1)) next = _position;
            else Boxed(ref next);
            next.Y = Ground(next);
            // Held up, the golfer goes no faster than they get on, so that the legs do not walk on the spot.
            if (dt > 0)
            {
                var made = (new Vector3(next.X - _position.X, 0, next.Z - _position.Z) / dt).Length();
                if (made < _speed - .05f) _speed = made < .12f ? 0 : made;
            }
            // Up and down a step the body takes a moment.
            next.Y = _position.Y + Math.Clamp(next.Y - _position.Y, -4 * dt - MathF.Abs(_speed) * dt, 2.5f * dt + MathF.Abs(_speed) * dt);
            _position = next;
            // The camera drifts round behind the golfer unless it is being steered.
            if (pace > 0 && look == 0) _view += RoamEngine.Turn(_view, _yaw) * Math.Min(1, .9f * dt);
        }
        _e.Place(_body, _position, _yaw);
        gait.Update(dt, _position, _yaw, _speed, dt > 0 ? RoamEngine.Turn(faced, _yaw) / dt : 0, lead, null);
    }

    /// <summary>Keeps the golfer out of the cart: a spot inside it is moved to its side.</summary>
    private void Boxed(ref Vector3 next)
    {
        if (Cart is not { Alive: true } cart) return;
        var gap = next - cart.Position;
        float along = Vector3.Dot(gap, RoamEngine.Forward(cart.Yaw)), across = Vector3.Dot(gap, RoamEngine.Right(cart.Yaw));
        const float length = 1.55f, width = .95f;
        if (MathF.Abs(along) >= length || MathF.Abs(across) >= width) return;
        // Out by the nearer side, so the golfer slides along the cart instead of stopping dead.
        if (length - MathF.Abs(along) < width - MathF.Abs(across)) along = MathF.CopySign(length, along);
        else across = MathF.CopySign(width, across);
        var moved = cart.Position + RoamEngine.Forward(cart.Yaw) * along + RoamEngine.Right(cart.Yaw) * across;
        next = new Vector3(moved.X, next.Y, moved.Z);
    }

    private void Ride(float dt, Vector2 move, float look)
    {
        var cart = Cart!;
        // Off the fairway a cart is slow: sand, long grass.
        var surface = Surface(cart.Position);
        var top = surface is 1 or 13 ? Cart.Slow : surface is 5 or 14 ? Cart.Rough : Cart.Fast;
        // A lawn is smooth, long grass and sand are not.
        cart.Roughness = surface switch { 4 => .002f, 2 or 3 or 6 or 8 => .004f, 7 => .011f, 1 or 13 => .012f, 5 or 14 => .02f, _ => .01f };
        var open = cart.Drive(dt, move.Y, move.X, top, Ground, (from, to) =>
        {
            if (Wet(to)) { Tell("Water: go round, or skip to the ball"); return false; }
            var onto = Surface(to);
            // Greens and tees are for feet. A cart that is on one already may drive off.
            if ((onto == Green || onto == Tee) && Parked(from)) { Tell(onto == Green ? "Carts stay off the green: walk from here" : "Carts stay off the tee"); return false; }
            return !Solid(from, to, .7f);
        });
        _position = cart.Driver;
        _yaw = cart.Yaw;
        _speed = 0;
        _e.Set("Transform", _body, "position", _position);
        _e.Set("Transform", _body, "rotation", cart.Turn);
        // The hands work the wheel a little faster the faster it goes.
        _spinDrive = (_spinDrive + dt * (.35f + .65f * Math.Clamp(MathF.Abs(cart.Speed) / Cart.Fast, 0, 1))) % _driveLength;
        Pose(_drive, _spinDrive);
        // Where the wheel is: where the driving clip has the hands, once the animator has drawn it.
        if (_driver is { Measured: false } && ++_seated > 3) _driver.Measure(_position, cart.Turn);
        var push = cart.Push;
        _driver?.Update(dt, _position, cart.Turn, cart.Steering, push.Ahead, push.Right);
        _e.Follow(_followers);
        if (look == 0 && MathF.Abs(cart.Speed) > .5f) _view += RoamEngine.Turn(_view, cart.Speed > 0 ? cart.Yaw : _view) * Math.Min(1, 1.6f * dt);
    }

    private float _spinDrive;
    private int _seated;

    /// <summary>All of one clip, at a time in it.</summary>
    private void Pose(int track, double time)
    {
        var count = _me.Lengths.Length;
        var weights = stackalloc float[count];
        var times = stackalloc double[count];
        new Span<float>(weights, count).Clear();
        new Span<double>(times, count).Clear();
        weights[track] = 1;
        times[track] = time;
        _me.Mix(new ReadOnlySpan<float>(weights, count), new ReadOnlySpan<double>(times, count));
    }

    private void Sit()
    {
        _gait?.Release();
        _gait = null;
        Riding = true;
        _speed = 0;
        _pivot = false;
        if (Cart != null) Cart.Aboard = true;
        _seated = 0;
    }

    /// <summary>True if somebody can stand at a spot beside the cart: no water there, nothing solid between.</summary>
    private bool Clear(Vector3 spot, Cart cart) => !Wet(spot) && !Solid(cart.Position, spot, 1);

    /// <summary>Begins getting out: the cart is brought to a stop first.</summary>
    private void Alight()
    {
        _driver?.Release();
        Riding = false;
        _gait = new RoamGait(_e, _animator, _me, _moves, Footing) { Free = true };
        _gait.Over[_drive] = 1;
        (_board, _boardTime) = (Board.Out, 0);
        _speed = 0;
    }

    /// <summary>One frame of getting in or out.</summary>
    /// <returns>True if it was called off and the golfer walks on as usual this frame.</returns>
    private bool Boarding(float dt, Vector2 move, float look)
    {
        if (Cart is not { Alive: true } cart || _gait is not { } gait)
        {
            _board = Board.None;
            return true;
        }
        _boardTime += dt;
        switch (_board)
        {
            case Board.Approach:
            {
                // A push on the stick calls it off.
                if (!Auto && move.Length() > .5f && _boardTime > .4f)
                {
                    _board = Board.None;
                    return true;
                }
                var door = cart.Door;
                var far = Flat(door - _position);
                if (far < .28f || _boardTime > 10)
                {
                    (_board, _boardTime, _boardFrom, _speed, _pivot) = (Board.In, 0, _position, 0, false);
                    break;
                }
                // Round the end of the cart if it is in the way, then to the seat.
                var gap = _position - cart.Position;
                float along = Vector3.Dot(gap, RoamEngine.Forward(cart.Yaw)), across = Vector3.Dot(gap, RoamEngine.Right(cart.Yaw));
                var goal = door;
                if (across > -.9f)
                    goal = cart.Position + RoamEngine.Forward(cart.Yaw) * (along >= 0 ? 2.15f : -2.15f)
                        + RoamEngine.Right(cart.Yaw) * (MathF.Abs(along) < 1.9f ? Math.Max(across, 1.1f) : Cart.Seat.X - .8f);
                var to = goal - _position;
                var bearing = MathF.Atan2(to.X, to.Z) - _view;
                // The last step is a short one.
                Walk(dt, new Vector2(MathF.Sin(bearing), MathF.Cos(bearing)) * (goal == door && far < .9f ? .55f : 1), false, look);
                return false;
            }
            case Board.In:
            {
                // A side step into the cart and down onto the seat, facing the way the cart does. The hips
                // come down as they arrive over the seat, the way anybody gets into one. The feet are put
                // down where the body goes: first on the floor of the cart, then the other after it.
                const float time = 1.45f;
                var u = Math.Min(1, _boardTime / time);
                var p = Smooth(0, 1, Math.Min(1, u / .86f));
                var seat = cart.Driver;
                var at = Vector3.Lerp(_boardFrom, seat, p);
                at.Y = _boardFrom.Y + (seat.Y - _boardFrom.Y) * Smooth(.15f, .75f, p);
                var faced = _yaw;
                var lead = RoamEngine.Turn(_yaw, cart.Yaw);
                _yaw += Math.Clamp(lead, -5.5f * dt, 5.5f * dt);
                (_position, _heading) = (at, RoamEngine.Forward(_yaw));
                gait.Over[_sitDown] = Smooth(.1f, .3f, u);
                // The clip begins with a step that has been taken here already.
                gait.OverAt[_sitDown] = .42f + Smooth(.12f, 1, u) * (_sitDownLength - .42f);
                gait.Free = u > .9f;
                if (u > .6f) cart.Aboard = true;
                _e.Place(_body, _position, _yaw);
                gait.Update(dt, _position, _yaw, 0, dt > 0 ? RoamEngine.Turn(faced, _yaw) / dt : 0, lead - RoamEngine.Turn(faced, _yaw), null);
                if (u >= 1) (_board, _boardTime) = (Board.Hands, 0);
                return false;
            }
            case Board.Hands:
            {
                // Seated: the hands go up to the wheel.
                var w = Smooth(0, 1, _boardTime / .42f);
                (_position, _yaw) = (cart.Driver, cart.Yaw);
                _e.Set("Transform", _body, "position", _position);
                _e.Set("Transform", _body, "rotation", cart.Turn);
                (gait.Over[_sitDown], gait.OverAt[_sitDown]) = (1 - w, _sitDownLength);
                (gait.Over[_drive], gait.OverAt[_drive]) = (w, 0);
                gait.Free = true;
                gait.Update(dt, _position, _yaw, 0, 0, 0, null);
                if (w >= 1)
                {
                    Sit();
                    (_board, _spinDrive) = (Board.None, 0);
                }
                return false;
            }
            default:
            {
                // Out: the cart stops, the hands come off the wheel, and the golfer stands up out of the seat
                // and steps down beside it.
                if (MathF.Abs(cart.Speed) > .02f)
                {
                    cart.Drive(dt, 0, 0, Cart.Fast, Ground, (_, _) => true);
                    _boardTime = 0;
                }
                const float off = .28f, time = 1.3f;
                var seat = cart.Driver;
                var u = Math.Clamp((_boardTime - off) / time, 0, 1);
                var w = Smooth(0, 1, _boardTime / off);
                (gait.Over[_drive], gait.OverAt[_drive]) = (1 - w, 0);
                (gait.Over[_standUp], gait.OverAt[_standUp]) = (w * (1 - Smooth(.86f, 1, u)), Math.Min(_standUpLength, u / .8f * _standUpLength));
                var door = cart.Door;
                door.Y = Ground(door);
                var p = Smooth(.22f, 1, u);
                var at = Vector3.Lerp(seat, door, p);
                at.Y = seat.Y + (door.Y - seat.Y) * Smooth(.3f, .85f, p);
                (_position, _yaw) = (at, cart.Yaw);
                _heading = RoamEngine.Forward(_yaw);
                gait.Free = u < .2f;
                if (u > .35f) cart.Aboard = false;
                if (u < .2f)
                {
                    _e.Set("Transform", _body, "position", _position);
                    _e.Set("Transform", _body, "rotation", cart.Turn);
                }
                else _e.Place(_body, _position, _yaw);
                gait.Update(dt, _position, _yaw, 0, 0, 0, null);
                if (u >= 1)
                {
                    gait.Over[_drive] = gait.Over[_standUp] = 0;
                    gait.Free = false;
                    _board = Board.None;
                }
                return false;
            }
        }
        return false;
    }


    private void Stand()
    {
        var cart = Cart!;
        Riding = false;
        cart.Aboard = false;
        _driver?.Release();
        // Out on the driver's side, or the other when that is no place to stand.
        var spot = cart.Beside(-1);
        if (Wet(spot) || Solid(cart.Position, spot, 1)) spot = cart.Beside(1);
        _position = new Vector3(spot.X, cart.Position.Y, spot.Z);
        _position.Y = Ground(_position);
        _yaw = cart.Yaw;
        _heading = RoamEngine.Forward(_yaw);
        _e.Place(_body, _position, _yaw);
        Pose(RoamMoves.Idle, 0);
        _wake = 3;
    }

    private static float Mix(float a, float b, float t) => a + (b - a) * Math.Clamp(t, 0, 1);

    private void Camera(float dt)
    {
        // Third person: behind and above, never below the ground.
        Vector3 want, aim;
        if (Riding && Cart != null)
        {
            var fast = MathF.Abs(Cart.Speed) / Cart.Fast;
            want = Cart.Position - RoamEngine.Forward(_view + Orbit) * Mix(6.2f, 7.4f, fast) * Zoom + new Vector3(0, 1.3f + 1.6f * Zoom, 0);
            aim = Cart.Position + new Vector3(0, 1.3f, 0);
        }
        else
        {
            want = _position - RoamEngine.Forward(_view + Orbit) * Mix(4.4f, 5.3f, _speed / _runSpeed) * Zoom + new Vector3(0, 1.35f + .8f * Zoom, 0);
            aim = _position + new Vector3(0, 1.35f, 0);
        }
        want.Y = Math.Max(want.Y, Course(want) + .5f);
        var jump = Vector3.Distance(_eye, want) > 14 || _focus == default;
        _eye = jump ? want : Vector3.Lerp(_eye, want, Math.Min(1, 9 * dt));
        _focus = jump ? aim : Vector3.Lerp(_focus, aim, Math.Min(1, 7 * dt));
        var cameraTransform = _e.TransformOf(_camera);
        var focus = _focus;
        _e.Set("Transform", cameraTransform, "position", _eye);
        _e.Call("Transform", "LookAt(UnityEngine.Vector3)", cameraTransform, (IntPtr)(&focus));
    }

    // ---- the mark over the ball ----------------------------------------------------------------------------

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

    private IntPtr Paint(uint rgb)
    {
        // A plain copy of a material the game already lights correctly on this course: something the golfer wears.
        IntPtr source = IntPtr.Zero;
        foreach (var renderer in _e.ComponentsBelow(_bodyObject, "Renderer"))
        {
            if (!_e.Flag("Renderer", "get_enabled", renderer)) continue;
            var worn = _e.Call("Renderer", "get_sharedMaterial", renderer);
            var name = _e.Name(renderer).ToLowerInvariant();
            if (worn == IntPtr.Zero) continue;
            if (source == IntPtr.Zero) source = worn;
            if (!new[] { "shirt", "polo", "pants", "shorts", "trouser", "upperbody", "lowerbody", "top" }.Any(name.Contains)) continue;
            source = worn;
            break;
        }
        if (source == IntPtr.Zero) throw new InvalidOperationException("no material for the mark");
        var material = _e.Keep(_e.Rt.NewObject(_e.Class("Material"), ".ctor(UnityEngine.Material)", source));
        foreach (var texture in new[] { "_MainTex", "_BaseColorMap", "_BaseMap", "_BumpMap", "_NormalMap" })
        {
            var name = _e.Rt.NewString(texture);
            if (RoamEngine.Value<bool>(_e.Call("Material", "HasProperty(System.String)", material, name)))
                _e.Call("Material", "SetTexture(System.String,UnityEngine.Texture)", material, name, IntPtr.Zero);
        }
        Colour(material, rgb);
        _materials.Add(material);
        return material;
    }

    private bool _noMarker;
    private IntPtr _cap;

    private IntPtr Shape(int shape, uint rgb)
    {
        var made = _e.Keep(_e.Call("GameObject", "CreatePrimitive", IntPtr.Zero, (IntPtr)(&shape)));
        _objects.Add(made);
        _e.Destroy(_e.Call("GameObject", "GetComponent(System.Type)", made, _e.Type("Collider")));
        _e.Set("GameObject", made, "layer", _layer);
        _e.Call("Renderer", "set_sharedMaterial", _e.Call("GameObject", "GetComponent(System.Type)", made, _e.Type("Renderer")), _gold != IntPtr.Zero ? _gold : _gold = Paint(rgb));
        return made;
    }

    private IntPtr _gold;

    /// <summary>A slim gold staff where the shot is played from, with a point that turns on top. It is taller
    /// and thicker from further away so it can be made out, and gone when the golfer is nearly there.</summary>
    private void Marker(float dt)
    {
        if (_noMarker) return;
        try
        {
            if (!_e.Alive(_marker)) _marker = Shape(2, 0xF2B632);
            if (!_e.Alive(_cap)) _cap = Shape(3, 0xF2B632);
            _spin += dt * 2.4f;
            var away = Vector3.Distance(_eye, _origin);
            var near = Math.Clamp((Flat(Where - _origin) - 3) / 5, 0, 1);
            var thick = Math.Clamp(away * .0032f, .025f, .7f) * near;
            var tall = Math.Clamp(away * .06f, 2.2f, 26);
            var staff = _e.Call("GameObject", "get_transform", _marker);
            // A cylinder of the engine is two units tall.
            _e.Set("Transform", staff, "position", _origin + new Vector3(0, tall / 2, 0));
            _e.Set("Transform", staff, "localScale", new Vector3(thick, tall / 2, thick));
            var cap = _e.Call("GameObject", "get_transform", _cap);
            _e.Set("Transform", cap, "position", _origin + new Vector3(0, tall + thick * 2.2f, 0));
            _e.Set("Transform", cap, "rotation", Quaternion.CreateFromYawPitchRoll(_spin, .6155f, MathF.PI / 4));
            _e.Set("Transform", cap, "localScale", new Vector3(thick * 2.6f));
        }
        catch (InvalidOperationException) { _noMarker = true; }
    }

    /// <summary>Test hook: puts the golfer or the cart a few steps short of the ball.</summary>
    internal void Jump(float shortBy)
    {
        var to = _origin - Where;
        if (Flat(to) <= shortBy) return;
        var spot = _origin - Vector3.Normalize(new Vector3(to.X, 0, to.Z)) * shortBy;
        if (Riding && Cart != null) Cart.Park(spot, Cart.Yaw, Ground);
        else { _position = new Vector3(spot.X, 0, spot.Z); _position.Y = Course(_position); _position.Y = Ground(_position); }
    }

    /// <summary>Test hook: puts the golfer next to the cart.</summary>
    internal void JumpToCart()
    {
        if (Riding || Cart is not { Alive: true } cart) return;
        var spot = cart.Beside(-1.6f);
        _position = new Vector3(spot.X, cart.Position.Y, spot.Z);
        _position.Y = Ground(_position);
    }

    /// <summary>Test hook: finds the nearest ground of a kind, by the game's number for it, or with "solid" the
    /// nearest thing that stands in the way, and puts the golfer a few steps short of it, facing it.</summary>
    internal string Scout(string what)
    {
        var best = float.MaxValue;
        Vector3 found = default;
        var solid = what == "solid";
        var kind = solid ? -1 : int.Parse(what, System.Globalization.CultureInfo.InvariantCulture);
        // Not the ground itself: what is on it.
        var things = ~(1 << RoamEngine.Value<int>(_e.Call("GameObject", "get_layer", _e.ObjectOf(_terrain))));
        for (var x = -400f; x <= 400; x += 4)
            for (var z = -400f; z <= 400; z += 4)
            {
                var far = MathF.Sqrt(x * x + z * z);
                if (far >= best || far < 8) continue;
                var spot = Where + new Vector3(x, 0, z);
                if (solid)
                {
                    spot.Y = Course(spot) + 1;
                    if (!Look(spot, Vector3.UnitX, 4, out spot, things)) continue;
                }
                else if (Surface(spot) != kind) continue;
                (best, found) = (Flat(spot - Where), spot);
            }
        if (best == float.MaxValue) return "nothing like that within 400 m";
        var name = "";
        if (solid)
        {
            Look(new Vector3(found.X - 1, found.Y, found.Z), Vector3.UnitX, 4, out _, things);
            name = " " + Seen();
        }
        var to = Vector3.Normalize(new Vector3(found.X - Where.X, 0, found.Z - Where.Z));
        _view = MathF.Atan2(to.X, to.Z);
        if (Riding && Cart != null)
        {
            Cart.Park(new Vector3(found.X, 0, found.Z) - to * 12, _view, Ground);
            return FormattableString.Invariant($"{what} at {found.X:0.0},{found.Y:0.0},{found.Z:0.0}, {best:0} m off{name}");
        }
        _position = new Vector3(found.X, 0, found.Z) - to * 5;
        _position.Y = Course(_position);
        _yaw = _view;
        _heading = RoamEngine.Forward(_yaw);
        return FormattableString.Invariant($"{what} at {found.X:0.0},{found.Y:0.0},{found.Z:0.0}, {best:0} m off{name}");
    }

    /// <summary>Test hook: what the last look along a line found, where the engine will say.</summary>
    private string Seen()
    {
        try
        {
            var id = *(int*)(_hit + 40);
            var thing = _e.Call("Object", "FindObjectFromInstanceID", IntPtr.Zero, (IntPtr)(&id));
            return _e.Alive(thing) ? _e.Name(thing) + " layer " + RoamEngine.Value<int>(_e.Call("GameObject", "get_layer", _e.ObjectOf(thing))) : "";
        }
        catch (Exception) { return ""; }
    }

    private string Under()
    {
        var feet = new Vector3(Where.X, Where.Y + 1.05f, Where.Z);
        return Look(feet, -Vector3.UnitY, 30, out var top) ? FormattableString.Invariant($"{Seen()} at {top.Y:0.00}") : "nothing";
    }

    internal string State() => FormattableString.Invariant(
        $"at {Where.X:0.0},{Where.Y:0.00},{Where.Z:0.0} yaw {(Riding && Cart != null ? Cart.Yaw : _yaw):0.00} speed {Speed:0.00} to ball {Distance:0.0} riding {Riding} cart {(Cart is { Alive: true } c ? $"{c.Position.X:0.0},{c.Position.Y:0.00},{c.Position.Z:0.0} away {CartDistance:0.0} facing {c.Yaw:0.00}" : "none")} surface {Surface(Where)} ground {Ground(Where):0.00} course {Course(Where):0.00} rays {(_ray != IntPtr.Zero ? _rayArgs : 0)} under '{Under()}' prompt '{Prompt}' note '{Note}' arrived {Arrived}");

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        void Try(Action action) { try { action(); } catch (Exception) { } }
        Try(ClearTheShot);
        Try(() => _driver?.Release());
        Try(() => _gait?.Release());
        Try(() => _me?.Dispose());
        foreach (var o in _objects) Try(() => _e.Destroy(o));
        foreach (var m in _materials) Try(() => _e.Destroy(m));
        Try(() => ShowClub(true));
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
        if (_hit != null) System.Runtime.InteropServices.NativeMemory.Free(_hit);
    }
}
