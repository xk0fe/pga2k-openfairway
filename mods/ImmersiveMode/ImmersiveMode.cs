using System;
using System.Threading;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Text.Json;
using OpenFairway.API;
using OpenFairway.Mods.Climb;

namespace OpenFairway.Mods.Immersive;

/// <summary>
/// Immersive Mode: after a shot the golfer goes to the ball, on foot or in a golf cart, instead of appearing
/// beside it. The game plays the round exactly as it always does. When it has moved on to the next shot, this
/// mod puts the golfer back where the last one was hit from and hands the way there to the player. At the ball
/// the game's own view of the shot comes back and the round carries on.
/// </summary>
public sealed class ImmersiveMode : IFairwayMod
{
    public string Id => "openfairway.immersivemode";

    private sealed class Settings
    {
        /// <summary>False turns the mod off without removing it.</summary>
        public bool Enabled { get; set; } = true;
        /// <summary>False to go on foot only.</summary>
        public bool Cart { get; set; } = true;
        /// <summary>The ball has to be at least this far off, in metres, for the golfer to go there. Nearer than
        /// that the game stands the golfer at the ball as usual: a tap-in is not a walk.</summary>
        public double MinDistance { get; set; } = 8;
        /// <summary>Whether the way from a green to the next tee is travelled too.</summary>
        public bool BetweenHoles { get; set; } = true;
    }

    private enum Phase { Watching, Covering, Going, Leaving, Showing }

    /// <summary>Parts of the names of the game's screens for play that is not a round on the course.</summary>
    private static readonly string[] Stationed = { "Scenario", "Topgolf", "Lesson", "Practice", "Calibration", "CourseCreator", "DivotDerby" };
    private bool _stationed;

    private IModContext _ctx = null!;
    private RoamEngine _e = null!;
    private Settings _settings = new();
    private IUiScreen? _screen;
    private Phase _phase;
    private double _since, _last, _looked;
    private float _dark;
    private IntPtr _manager;
    private bool _waiting, _held = true, _skip, _debug;
    private int _failures, _drawn = -1;
    private readonly Dictionary<IntPtr, (Vector3 Spot, int Hole)> _spots = new();
    private (IntPtr Player, Vector3 From, bool Tee) _next;
    private Stroll? _stroll;
    private Cart? _cart;
    private string _shown = "";

    public void OnLoad(IModContext ctx)
    {
        _ctx = ctx;
        _e = new RoamEngine(ctx.Runtime);
        _settings = LoadSettings();
        _debug = File.Exists(Path.Combine(ctx.DataDirectory, "debug.txt"));
        if (_debug)
        {
            RegisterDebug();
            new Thread(Guard) { IsBackground = true, Name = "ImmersiveMode.Guard" }.Start();
        }
        if (!_settings.Enabled)
        {
            ctx.Log.Info("Immersive Mode is switched off in data\\settings.json.");
            return;
        }
        ctx.Actions.Register("immersive.skip", () => _skip = true);
        ctx.MainThread.Update += Tick;
        ctx.Log.Info($"Immersive Mode: going to the ball from {_settings.MinDistance:0.#} m{(_settings.Cart ? ", with a golf cart" : ", on foot")}{(_settings.BetweenHoles ? ", and on to the next tee" : "")}.");
    }

    private Settings LoadSettings()
    {
        var path = Path.Combine(_ctx.DataDirectory, "settings.json");
        try
        {
            if (File.Exists(path))
            {
                var loaded = JsonSerializer.Deserialize<Settings>(File.ReadAllText(path));
                if (loaded != null)
                {
                    loaded.MinDistance = Math.Clamp(loaded.MinDistance, 3, 500);
                    return loaded;
                }
            }
            Directory.CreateDirectory(_ctx.DataDirectory);
            File.WriteAllText(path, JsonSerializer.Serialize(new Settings(), new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            _ctx.Log.Warn("Immersive Mode settings unreadable, using the usual ones: " + e.Message);
        }
        return new Settings();
    }

    private static float Flat(Vector3 v) => new Vector2(v.X, v.Z).Length();

    // Test hook: says in the log where a frame stopped, if one ever does.
    private volatile int _ticks;
    private volatile bool _inTick;

    private void Guard()
    {
        int seen = -1, still = 0;
        var told = false;
        while (true)
        {
            Thread.Sleep(1000);
            var ticks = _ticks;
            if (ticks != seen) { if (told) _ctx.Log.Info("Immersive: frames again"); (seen, still, told) = (ticks, 0, false); continue; }
            if (++still < 4 || told) continue;
            told = true;
            _ctx.Log.Warn($"Immersive: no frame for {still} s, {(_inTick ? "inside the mod" : "outside the mod")}, phase {_phase}, engine call {RoamEngine.Doing ?? "none"}");
        }
    }

    private void Tick()
    {
        _ticks++;
        _inTick = true;
        try
        {
            switch (_phase)
            {
                case Phase.Watching: Watch(); break;
                case Phase.Covering: Cover(); break;
                case Phase.Going: Go(); break;
                case Phase.Leaving: Leave(); break;
                case Phase.Showing: Show(); break;
            }
        }
        catch (Exception e)
        {
            // Whatever went wrong, the round is handed back as it was.
            _ctx.Log.Warn("Immersive Mode stopped on the way to the ball: " + e);
            Drop();
            if (++_failures >= 3)
            {
                _ctx.Log.Warn("Immersive Mode is off until the game is started again.");
                _ctx.MainThread.Update -= Tick;
            }
        }
        _inTick = false;
    }

    /// <summary>Hands everything back at once.</summary>
    private void Drop()
    {
        _stroll?.Dispose();
        _stroll = null;
        _screen?.Close();
        (_phase, _dark, _waiting) = (Phase.Watching, 0, false);
        _spots.Clear();
    }

    private IntPtr[] _popups = Array.Empty<IntPtr>();
    private double _popupsAt = -10;
    private bool _noPopups;

    /// <summary>True while the game has something of its own up over the round that wants an answer: a tip
    /// for a new player, a question.</summary>
    private bool Busy()
    {
        if (_noPopups) return false;
        try
        {
            var now = _ctx.MainThread.Time;
            if (_popups.Any(p => !_e.Alive(p)) || (_popups.Length == 0 && now - _popupsAt > 2))
            {
                _popupsAt = now;
                _popups = _e.Rt.FindObjectsOfType(_e.Class("PopupContainer")).Where(_e.Alive).Select(_e.Keep).ToArray();
            }
            // Read, not asked: nothing of the game's runs for this.
            foreach (var popups in _popups)
                if (_e.Rt.GetField<IntPtr>(popups, _e.Rt.GetClass(popups), "topPopup") != IntPtr.Zero) return true;
        }
        catch (Exception e) when (e is InvalidOperationException or ArgumentException or KeyNotFoundException)
        {
            _noPopups = true;
        }
        return false;
    }

    // ---- between shots: waiting for the golfer to turn up at a ball -----------------------------------------

    private void Watch()
    {
        var now = _ctx.MainThread.Time;
        if (!_e.Alive(_manager))
        {
            // No round, or a new one: nothing is known of where anybody stood.
            if (now - _looked < 1) return;
            _looked = now;
            _spots.Clear();
            _waiting = false;
            _stationed = false;
            _manager = _e.Rt.FindObjectsOfType(_e.Class("CameraManager")).FirstOrDefault(_e.Alive);
            if (_manager == IntPtr.Zero) return;
            _e.Keep(_manager);
        }
        var shotCamera = Rounds.ShotCamera(_e, _manager);
        if (shotCamera == IntPtr.Zero) { _waiting = false; return; }
        // The moment the shot camera comes on, and a few times a second while it stays.
        if (_waiting && _ctx.MainThread.Frame % 8 != 0) return;
        _waiting = true;
        if (!Rounds.At(_e, shotCamera, out var at) || !at.Local) return;
        if (at.Online) { _spots.Clear(); return; }
        // Topgolf, challenges, lessons and the practice ground stand the golfer where each shot is played from.
        // There is no way to the ball to travel there, so those are left alone for as long as they last.
        if (!_stationed && _ctx.Ui.IdleScreen is { } screen && Stationed.Any(part => screen.Contains(part, StringComparison.OrdinalIgnoreCase)))
        {
            _stationed = true;
            if (_debug) _ctx.Log.Info("Immersive: not a round on the course (" + screen + "), left alone.");
        }
        if (_stationed) { _spots.Clear(); return; }
        // The game is saying something: the way to the ball waits until it has been read.
        if (Busy()) return;
        if (_spots.TryGetValue(at.Player, out var last))
        {
            var away = Flat(at.Position - last.Spot);
            var sameHole = at.Hole == last.Hole || at.Hole < 0 || last.Hole < 0;
            if (away >= _settings.MinDistance && away < 1500 && (sameHole || _settings.BetweenHoles))
            {
                // The screen goes dark at once, and the golfer is taken back behind it.
                _next = (at.Player, last.Spot, !sameHole);
                if (_debug) _ctx.Log.Info("Immersive: covering");
                (_phase, _since, _dark) = (Phase.Covering, now, 1);
                OpenScreen();
                return;
            }
        }
        _spots[at.Player] = (at.Position, at.Hole);
    }

    private void OpenScreen()
    {
        _screen ??= _ctx.Ui.CreateScreen();
        _screen.HideGameUi = true;
        _screen.Render = Draw;
        _screen.OnBack = () => _skip = true;
        _skip = false;
        _held = true;
        _drawn = -1;
        _screen.Open();
    }

    /// <summary>Behind the dark screen: waits for the game to finish setting the shot up, then takes the
    /// golfer back to where the last one was played.</summary>
    private void Cover()
    {
        var now = _ctx.MainThread.Time;
        if (now - _since < .45) return;
        var shotCamera = Rounds.ShotCamera(_e, _manager);
        if (shotCamera == IntPtr.Zero || !Rounds.At(_e, shotCamera, out var at) || at.Player != _next.Player)
        {
            // The game went on to something else: a look at the hole, another golfer. Try again when it is back.
            _screen?.Close();
            (_phase, _dark, _waiting) = (Phase.Watching, 0, false);
            return;
        }
        if (Busy())
        {
            _screen?.Close();
            (_phase, _dark, _waiting) = (Phase.Watching, 0, false);
            return;
        }
        if (!Rounds.CanHit(_e, at.Player) && now - _since < 4) return;
        _spots[at.Player] = (at.Position, at.Hole);
        if (_debug) Stroll.Trace = step => _ctx.Log.Info("Immersive: " + step);
        try
        {
            _stroll = new Stroll(_ctx.Runtime, at, _manager, _next.From, Path.Combine(_ctx.ModDirectory, "assets"), _cart, _settings.Cart, note => _ctx.Log.Info(note));
            _cart = _stroll.Cart ?? _cart;
        }
        catch (InvalidOperationException e)
        {
            _ctx.Log.Warn("Going to the ball is unavailable here: " + e.Message);
            _screen?.Close();
            (_phase, _dark) = (Phase.Watching, 0);
            if (++_failures >= 3) _ctx.MainThread.Update -= Tick;
            return;
        }
        _failures = 0;
        Pilot();
        _roundScreen = _ctx.Ui.IdleScreen;
        (_phase, _since, _last) = (Phase.Going, now, now);
        if (_debug) _ctx.Log.Info(FormattableString.Invariant($"Immersive: going {Flat(at.Position - _next.From):0} m, hole {at.Hole}, {_stroll.State()}"));
    }

    // ---- on the way ------------------------------------------------------------------------------------------

    private StrollInput Read()
    {
        var input = RoamInput.Read();
        var use = input.Interact && !_held;
        _held = input.Interact;
        return new StrollInput(input.Move, input.Look, use, input.Run);
    }

    private float Step()
    {
        var now = _ctx.MainThread.Time;
        var dt = (float)Math.Clamp(now - _last, 0, .05);
        _last = now;
        return dt * _slow;
    }

    private void Go()
    {
        var stroll = _stroll!;
        if (!stroll.Alive || _screen is not { IsOpen: true }) { Drop(); return; }
        var dt = Step();
        _dark = Math.Max(0, _dark - dt / .35f);
        stroll.Update(dt, Read());
        // Something of the game's has come up: it gets the screen, and the golfer is stood at the ball.
        if (_ctx.MainThread.Frame % 10 == 0 && (Busy() || LeftTheRound())) _skip = true;
        if (stroll.Arrived || _skip)
        {
            (_phase, _since) = (Phase.Leaving, _ctx.MainThread.Time);
            _skip = false;
        }
        Redraw();
    }

    private string? _roundScreen;

    /// <summary>True once the game has put another screen in front of the round: its results, a menu. The round
    /// can end while the golfer is still on the way (a conceded match, a round given up), and what comes next
    /// must not be left waiting behind the walk.</summary>
    private bool LeftTheRound()
    {
        if (_ctx.Ui.IdleScreen is not { } screen) return false;
        // Every kind of round is played on a screen the game calls "...Gameplay"; one that is not is measured
        // against the screen the walk began on.
        if (screen.Contains("Gameplay", StringComparison.OrdinalIgnoreCase)) return false;
        if (_roundScreen == null) { _roundScreen = screen; return false; }
        if (screen == _roundScreen) return false;
        if (_debug) _ctx.Log.Info("Immersive: the game went from " + _roundScreen + " to " + screen + ", handing back.");
        return true;
    }

    private void Leave()
    {
        var stroll = _stroll!;
        var dt = Step();
        _dark = Math.Min(1, _dark + dt / .22f);
        if (stroll.Alive) stroll.Update(dt, default);
        Redraw();
        if (_dark < 1) return;
        stroll.Dispose();
        _stroll = null;
        (_phase, _since) = (Phase.Showing, _ctx.MainThread.Time);
    }

    /// <summary>The game has its golfer and camera back: a moment for it to stand them at the ball, then the
    /// screen clears.</summary>
    private void Show()
    {
        var dt = Step();
        if (_ctx.MainThread.Time - _since > .2) _dark = Math.Max(0, _dark - dt / .3f);
        Redraw();
        if (_dark > 0) return;
        _screen?.Close();
        (_phase, _waiting) = (Phase.Watching, false);
    }

    // ---- the screen ------------------------------------------------------------------------------------------

    private const uint Ink = 0xFFFFFFFF, Gold = 0xF2B632FF, Soft = 0xD6DEE6FF, Dim = 0xAEBAC6FF, Panel = 0x112133EE;

    private void Redraw()
    {
        // Darkness in steps fine enough to look smooth, the distance to the metre, and whatever else is written.
        var stroll = _stroll;
        var dark = Math.Max(_dark, stroll?.Dip ?? 0);
        var text = stroll == null ? "" : $"{(int)stroll.Distance}|{stroll.Riding}|{stroll.Prompt}|{stroll.Note}";
        var key = (int)(dark * 60);
        if (key == _drawn && text == _shown) return;
        (_drawn, _shown) = (key, text);
        _screen?.Invalidate();
    }

    private void Draw(IUiCanvas c)
    {
        var stroll = _stroll;
        var dark = Math.Clamp(Math.Max(_dark, stroll?.Dip ?? 0), 0, 1);
        if (stroll != null && _phase == Phase.Going && dark < 1)
        {
            using (c.TextShadow())
            {
                var metres = stroll.Distance;
                c.Panel(48, 48, 620, 108, Panel, 10);
                c.Label(74, 60, 570, 30, "IMMERSIVE MODE", 18, Gold, UiAlign.Left, true);
                c.Label(74, 94, 570, 40, (stroll.Riding ? "Drive to " : "Walk to ") + (_next.Tee ? "the next tee" : "your ball") + FormattableString.Invariant($"     {metres * 1.09361f:0} YD  ·  {metres:0} M"), 26, Ink, UiAlign.Left, true);
                c.Panel(48, 992, 1300, 44, 0x112133C8, 8);
                c.Label(70, 992, 1260, 44, (stroll.Riding
                    ? "W S / LEFT STICK  DRIVE      A D  STEER      ARROWS / RIGHT STICK  LOOK      E / A  GET OUT"
                    : "WASD / LEFT STICK  WALK      SHIFT / RT  RUN      ARROWS / RIGHT STICK  LOOK" + (stroll.Cart is { Alive: true } ? "      E / A  CART" : ""))
                    + (_next.Tee ? "      ESC / B  SKIP TO THE TEE" : "      ESC / B  SKIP TO THE BALL"),
                    16, Dim, UiAlign.Left, true);
                if (stroll.Prompt.Length > 0)
                {
                    c.Panel(660, 880, 600, 64, Panel, 10);
                    c.Label(660, 880, 600, 64, "E   " + stroll.Prompt, 24, Ink, UiAlign.Center, true);
                }
                if (stroll.Note.Length > 0)
                {
                    c.Panel(560, 800, 800, 56, Panel, 10);
                    c.Label(560, 800, 800, 56, stroll.Note, 22, Soft, UiAlign.Center);
                }
            }
        }
        if (dark > 0) c.Rect(0, 0, 1920, 1080, (uint)(dark * 255));
    }

    private string? _auto;
    private float _slow = 1;            // test hook: the way to the ball in slow motion

    private void Pilot()
    {
        if (_stroll != null) (_stroll.Auto, _stroll.AutoRun, _stroll.AutoCart) = (_auto != null, _auto is "run" or "cart", _auto == "cart");
    }

    // ---- developer tools -------------------------------------------------------------------------------------

    /// <summary>Console actions for testing without a hand on the controls. They exist only with a file named
    /// debug.txt in the mod's data folder.</summary>
    private void RegisterDebug()
    {
        var actions = _ctx.Actions;
        var inv = CultureInfo.InvariantCulture;
        // Plays the shot that is waiting, as it is set up, or with the power given: "0.4".
        actions.Register("immersive.hit", arg => Hit(float.Parse(arg, inv)));
        actions.Register("immersive.hit", () => Hit(0));

        // Holds the controls: "x,y,look,use,run", empty to let go.
        actions.Register("immersive.input", arg =>
        {
            var p = arg.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(v => float.Parse(v, inv)).ToArray();
            RoamInput.Forced = p.Length < 2 ? null : (new Vector2(p[0], p[1]), p.Length > 2 ? p[2] : 0, p.Length > 3 && p[3] != 0, 0, p.Length > 4 && p[4] != 0);
            _held = false;
        });
        // Goes to the ball by itself, now and after every shot until "off": "walk", "run", or "cart" to drive
        // the long ways.
        actions.Register("immersive.auto", arg => { _auto = arg == "off" ? null : arg; Pilot(); });
        actions.Register("immersive.jump", arg => _stroll?.Jump(float.Parse(arg, inv)));
        // To the nearest ground of a kind, by the game's number for it, or to the nearest thing in the way: "solid".
        actions.Register("immersive.scout", arg => _ctx.Log.Info("Immersive: scout " + (_stroll?.Scout(arg) ?? "not on the way")));
        // Slow motion, for looking at a movement frame by frame: "0.1".
        actions.Register("immersive.slow", arg => _slow = Math.Clamp(float.Parse(arg, inv), .01f, 1));
        // The camera nearer or further: "0.6".
        actions.Register("immersive.zoom", arg => Stroll.Zoom = Math.Clamp(float.Parse(arg, inv), .3f, 3));
        // Writes what the cart's springs do each frame to springs.txt in the data folder, from "on" to "off".
        actions.Register("immersive.springs", arg =>
        {
            if (arg == "on") { Cart.Trace = new System.Text.StringBuilder(); return; }
            if (Cart.Trace is { } trace) File.WriteAllText(Path.Combine(_ctx.DataDirectory, "springs.txt"), trace.ToString());
            Cart.Trace = null;
        });
        actions.Register("immersive.tocart", () => _stroll?.JumpToCart());
        actions.Register("immersive.view", arg => { if (_stroll != null) _stroll.View = float.Parse(arg, inv) * MathF.PI / 180; });
        actions.Register("immersive.orbit", arg => { if (_stroll != null) _stroll.Orbit = float.Parse(arg, inv) * MathF.PI / 180; });
        actions.Register("immersive.seat", arg =>
        {
            var p = arg.Split(',').Select(v => float.Parse(v, inv)).ToArray();
            Cart.Seat = new Vector3(p[0], p[1], p[2]);
        });
        actions.Register("immersive.state", () => _ctx.Log.Info($"Immersive: {_phase} dark {_dark:0.00} spots {_spots.Count} busy {Busy()} {(_stroll?.State() ?? "")}"));
        // Writes what the legs do each frame to trace.txt in the data folder, from "on" to "off".
        actions.Register("immersive.trace", arg =>
        {
            if (arg == "on") { RoamGait.Trace = new System.Text.StringBuilder(); return; }
            if (RoamGait.Trace is { } trace) File.WriteAllText(Path.Combine(_ctx.DataDirectory, "trace.txt"), trace.ToString());
            RoamGait.Trace = null;
        });
    }

    private void Hit(float power)
    {
        var shotCamera = Rounds.ShotCamera(_e, _manager);
        if (shotCamera == IntPtr.Zero || !Rounds.At(_e, shotCamera, out var at)) { _ctx.Log.Info("Immersive: nobody is at a ball"); return; }
        var rt = _ctx.Runtime;
        var kind = rt.GetClass(at.Player);
        unsafe
        {
            if (power > 0) rt.Invoke(rt.FindMethod(kind, "set_DesiredNormalizedSwingPower", 1), at.Player, (IntPtr)(&power));
            var shot = rt.Invoke(rt.FindMethod(kind, "get_CurrentShotParams", 0), at.Player);
            byte faked = 0;
            rt.Invoke(rt.FindMethod(kind, "HitBall(ShotParams,System.Boolean)", 2), at.Player, shot, (IntPtr)(&faked));
        }
    }
}
