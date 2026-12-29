using System;
using System.Numerics;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

public sealed partial class TheClimb
{
    /// <summary>A four-shot practice game using the clubs in this career. The gold spot previews carry.</summary>
    private sealed class BagTest
    {
        private static readonly Vector3 Tee = new(0,.18f,-5);
        private static readonly Vector3[] Pins = { new(-4,0,3.8f), new(4,0,2), new(-3,0,-.5f), new(1.5f,0,-2) };
        private static readonly float[] Carry = { 11, 9.5f, 7, 4.5f };
        private static readonly float[] Loft = { 2.4f, 2.7f, 3.1f, 0 };
        private readonly ShiftScene _scene;
        private readonly int[] _tiers;
        private int _shot;
        private float _angle, _charge, _flight = -1;
        private bool _charging;
        private Vector3 _landing;
        internal int Points { get; private set; }
        internal string Status => _flight >= 0 ? "Watching the ball" : _charging ? "Release to hit" : "Aim for the bullseye";

        internal BagTest(ShiftScene scene, CareerState state)
        {
            _scene = scene;
            _tiers = Array.ConvertAll(Rules.Gear, g => state.GearTier(g.Key));
            scene.PreparePractice(_tiers);
            Setup();
        }

        private void Setup()
        {
            _flight = -1;
            _angle = _charge = 0;
            _scene.Move(_scene.Rings, Pins[_shot]);
            _scene.Move(_scene.Ball, Tee);
            for (int i = 0; i < _scene.Clubs.Count; i++)
                _scene.Move(_scene.Clubs[i], i == _shot ? new(.36f,.86f,.09f) : new(0,-10,0));
            Aim(0);
        }

        internal void CancelCharge() { _charging = false; _charge = 0; }

        private void Aim(float power)
        {
            var direction = new Vector3(MathF.Sin(_angle), 0, MathF.Cos(_angle));
            _landing = Tee + direction * (Carry[_shot] * power);
            _scene.Turn(_scene.Aim, _angle);
            _scene.Move(_scene.Marker, _landing - new Vector3(0,.055f,0));
            _scene.Turn(_scene.Clubs[_shot], _angle, power * 1.4f);
        }

        internal bool Update(float dt, float steer, bool pressed, bool held)
        {
            if (_flight < 0)
            {
                _angle = Math.Clamp(_angle + dt * steer * .92f, -1.05f, 1.05f);
                if (pressed) _charging = true;
                // Better clubs give more time to line up a shot on the moving power meter.
                if (_charging && held) _charge += dt / (1.25f + .15f * _tiers[_shot]);
                float power = 1 - MathF.Abs(1 - _charge % 2);
                Aim(power);
                if (_charging && !held)
                {
                    _charging = false;
                    _flight = 0;
                }
                return false;
            }

            _flight += dt;
            float t = Math.Min(_flight, 1);
            float travel = _shot == 3 ? t * (2 - t) : t;
            _scene.Move(_scene.Ball, Vector3.Lerp(Tee, _landing, travel) + Vector3.UnitY * (Loft[_shot] * 4 * t * (1 - t)));
            _scene.Turn(_scene.Clubs[_shot], _angle, -1.55f * MathF.Sin(t * MathF.PI));
            _scene.Turn(_scene.Caddy, MathF.Atan2(_landing.X + 2, _landing.Z + 5));
            if (_flight < 1.5f) return false;
            float miss = Vector3.Distance(_landing, Pins[_shot] + Vector3.UnitY * Tee.Y);
            Points += Rules.RangeScore(miss, _tiers[4]);
            if (++_shot == Pins.Length) return true;
            Setup();
            return false;
        }

        internal void Draw(IUiCanvas c)
        {
            string club = Rules.GearTiers[_tiers[_shot]] + "   /   " + Rules.Gear[_shot].Name;
            c.Label(78,88,810,52,club.ToUpperInvariant(),29,Ink,UiAlign.Left,true);
            c.Label(900,60,620,76,Status,25,Ink,UiAlign.Center,true);
            c.Label(1480,60,346,76,$"SHOT {_shot+1}/4    {Points} PTS",27,Gold,UiAlign.Right,true);
            c.Panel(200,957,1520,78,0x112133F8,10);
            c.Label(210,969,1500,52,"A D / STICK    Aim       HOLD SPACE / A    Move the gold spot       RELEASE    Swing       ESC / B    Exit",22,Ink,UiAlign.Center,true);
        }
    }
}
