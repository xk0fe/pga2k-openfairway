using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace OpenFairway.Mods.Climb;

/// <summary>A job played on foot: people to talk to and things to do around the first tee.</summary>
internal abstract class RoamJob
{
    protected Roam W = null!;
    internal string Objective { get; private set; } = "";
    internal string Note { get; private set; } = "";
    internal int Tips { get; private protected set; }
    internal bool Done { get; private protected set; }

    internal static RoamJob For(string key) => key switch
    {
        "range" => new RangeJob(),
        "shop" => new ShopJob(),
        "coach" => new CoachJob(),
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    internal static string Brief(string key) => key switch
    {
        "range" => "Walk the hole. Collect the stray range balls for the head professional and help a member on the way.",
        "shop" => "Demo day. Ask three members what is wrong with their game, then fetch and deliver the right demo clubs.",
        "coach" => "Junior clinic. Watch three juniors swing and tell each one what their tempo needs.",
        _ => throw new ArgumentOutOfRangeException(nameof(key)),
    };

    internal void Begin(Roam world)
    {
        W = world;
        Start();
    }

    protected abstract void Start();
    internal abstract void Talk(Npc npc);
    internal virtual void Tick() { }

    /// <summary>People are copies of the golfer's model, so they are named to match it.</summary>
    protected string Named(string woman, string man) => W.Female ? woman : man;
    protected static string First(Npc npc) => npc.Name.Split(' ')[0];
    protected static Vector3 Above(Npc npc, float height = 1) => npc.Position + new Vector3(0, 2.25f * height, 0);

    protected void Goal(string objective, string note, Vector3? marker)
    {
        (Objective, Note) = (objective, note);
        W.Target = marker;
        W.Bump();
    }

    protected void Shuffle<T>(IList<T> items)
    {
        for (var i = items.Count - 1; i > 0; i--)
        {
            var j = W.Random.Next(i + 1);
            (items[i], items[j]) = (items[j], items[i]);
        }
    }

    protected static string Tip(int amount) => amount > 0 ? $"\n\n+${amount} tip" : "";
}

internal sealed class RangeJob : RoamJob
{
    private const int Total = 6;
    private readonly List<(IntPtr Prop, Vector3 At)> _balls = new();
    private Npc _pro = null!, _member = null!;
    private int _stage, _found;
    private bool _asked;

    protected override void Start()
    {
        _pro = W.Add(Named("Dana Whitlock", "Dan Whitlock"), "Head professional", 3.5f, 2.5f, new(0x1F3A5F, 0xC9B89A, 0x8C3B1F));
        _member = W.Add(Named("Mrs. Okafor", "Mr. Okafor"), "Member", -7, 15, new(0xC8402F, 0x2B2F3A, 0x6E6E6E, 1.03f), W.Address);
        _member.Puppet.Play(W.Loop(Roam.Swing));
        Goal("Report to " + _pro.Name, "The head professional is waiting by the tee.", Above(_pro));
    }

    private void Scatter()
    {
        foreach (var (right, ahead) in new[] { (-5f, 6f), (6f, 9f), (-2f, 14f), (9f, 18f), (-10f, 21f), (3f, 26f) })
        {
            var at = W.Spot(right + (float)W.Random.NextDouble() * 3 - 1.5f, ahead + (float)W.Random.NextDouble() * 3 - 1.5f);
            _balls.Add((W.Prop(0, at + new Vector3(0, .07f, 0), new Vector3(.14f), 0xF4F4F4), at));
        }
        _stage = 1;
        Tick();
    }

    internal override void Tick()
    {
        if (_stage != 1) return;
        Vector3? nearest = null;
        var best = float.MaxValue;
        var before = _found;
        for (var i = _balls.Count - 1; i >= 0; i--)
        {
            var distance = Vector2.Distance(new(_balls[i].At.X, _balls[i].At.Z), new(W.Position.X, W.Position.Z));
            if (distance < 1.2f)
            {
                W.Show(_balls[i].Prop, false);
                _balls.RemoveAt(i);
                _found++;
            }
            else if (distance < best) (best, nearest) = (distance, _balls[i].At + new Vector3(0, .9f, 0));
        }
        if (_found == Total)
        {
            _stage = 2;
            Goal("Take the balls back to " + _pro.Name, $"All {Total} picked up.", Above(_pro));
        }
        else if (_found != before || Objective[0] != 'C') Goal("Collect the stray range balls", $"{_found} of {Total} picked up. Walk over a ball to take it.", nearest);
        else W.Target = nearest;
    }

    internal override void Talk(Npc npc)
    {
        if (npc == _pro)
        {
            if (_stage == 0)
                W.Say(_pro, "Morning. The range opens in ten minutes and last night's juniors left balls all over the hole. Six strays. Pick them up and bring them back to me.",
                    ("ON IT", () => W.Say(_pro, "One more thing. Members will ask about the flags. White is 150 yards today, red is 100. Do not guess.", ("GOT IT", Scatter))));
            else if (_stage == 1) W.Say(_pro, $"{Total - _found} still out there. Follow the gold marker.");
            else
                W.Say(_pro, (_asked ? $"Six out of six, and I hear {_member.Name} got an answer. Good shift." : "Six out of six. Good shift.") + " Go and get changed.",
                    ("CLOCK OUT", () => Done = true));
            return;
        }
        if (_asked) { W.Say(_member, "Back to it, both of us."); return; }
        _member.Puppet.Play(W.IdleMove);
        W.Say(_member, "You work here? Settle something for me. Which flag is the 150 today?",
            ("THE WHITE ONE", () => Answer(15, "White. I knew it. I have been flying the red one all morning. Here, for your trouble.", Roam.Cheer)),
            ("THE RED ONE", () => Answer(0, $"Red? I just flew that one by fifty yards. Hm. I will ask {First(_pro)}.", Roam.Shake)),
            ("I WILL FIND OUT", () => Answer(5, "An honest answer. That is rarer than a hole in one around here.", Roam.Nod)));
    }

    private void Answer(int tip, string reply, int gesture)
    {
        _asked = true;
        Tips += tip;
        _member.Puppet.Play(W.Once(gesture), W.Loop(Roam.Swing));
        W.Say(_member, reply + Tip(tip));
    }
}

internal sealed class ShopJob : RoamJob
{
    private static readonly (string Club, string Problem, string Topic)[] Fittings =
    {
        ("Kestrel Works Talon driver", "I slice every drive. The trees on the right know me by name.", "my slice"),
        ("Copperline Forge 56 wedge", "Bunkers. Three swings and the ball just sits there looking at me.", "bunkers"),
        ("Northstar Pro Meridian putter", "I three putt everything. I never find the pace.", "my putting"),
        ("Kestrel Works Glide hybrid", "My long irons out of the rough go nowhere. I need something that gets the ball up.", "the rough"),
        ("Copperline Forge Stinger irons", "My iron shots balloon as soon as there is any wind.", "the wind"),
        ("Northstar Pro Featherlight 3 wood", "I am not as quick as I was. Every shaft feels like a scaffolding pole.", "my swing speed"),
    };

    private readonly Npc[] _members = new Npc[3];
    private readonly int[] _needs = new int[3], _picks = new int[3];
    private readonly bool[] _heard = new bool[3], _served = new bool[3];
    private Npc _manager = null!;
    private int _stage, _happy;

    protected override void Start()
    {
        var order = Enumerable.Range(0, Fittings.Length).ToList();
        Shuffle(order);
        for (var i = 0; i < 3; i++) _needs[i] = order[i];
        _manager = W.Add(Named("Priya Raman", "Pravin Raman"), "Pro shop manager", 3.5f, 2.5f, new(0x222831, 0xC9B89A, 0x111111));
        _members[0] = W.Add(Named("Wendy Brenner", "Walt Brenner"), "Member", -8, 11, new(0x3B8C5A, 0x2B2F3A, 0x6E6E6E, 1.04f));
        _members[1] = W.Add(Named("June Castellano", "Jules Castellano"), "Member", 7, 18, new(0xE0A93A, 0xEDEDED, 0xB8894A, .97f));
        _members[2] = W.Add(Named("Thea Lindqvist", "Theo Lindqvist"), "Member", -3, 27, new(0x2F6FB5, 0x6B6B6B, 0x2A1B12));
        _members[1].Puppet.Play(W.Loop(Roam.Look));
        Goal("Report to " + _manager.Name, "The pro shop manager is waiting by the tee.", Above(_manager));
    }

    private void Next()
    {
        if (_stage == 1)
        {
            var open = Array.FindIndex(_heard, h => !h);
            if (open < 0) { _stage = 2; Goal("Collect the demo clubs from " + _manager.Name, "Remember who needs what.", Above(_manager)); }
            else Goal("Ask the three members what is wrong with their game", $"{_heard.Count(h => h)} of 3 heard.", Above(_members[open]));
        }
        else if (_stage == 3)
        {
            var open = Array.FindIndex(_served, s => !s);
            if (open < 0) { _stage = 4; Goal("Report back to " + _manager.Name, "All three demo clubs delivered.", Above(_manager)); }
            else Goal("Deliver the demo clubs", $"{_served.Count(s => s)} of 3 delivered.", Above(_members[open]));
        }
    }

    private void Pull(int member)
    {
        if (member == 3)
        {
            _stage = 3;
            W.Say(_manager, "Three demo clubs. Off you go, and bring them back in one piece.", ("ON MY WAY", Next));
            return;
        }
        var choices = new List<int> { _needs[member] };
        var others = Enumerable.Range(0, Fittings.Length).Where(f => f != _needs[member]).ToList();
        Shuffle(others);
        choices.AddRange(others.Take(2));
        Shuffle(choices);
        var options = new List<(string Label, Action? Then)>();
        foreach (var f in choices) options.Add((Fittings[f].Club.ToUpperInvariant(), () => { _picks[member] = f; Pull(member + 1); }));
        options.Add(("LET ME ASK AGAIN", null));
        W.Say(_manager, $"What am I pulling out for {_members[member].Name}?", options.ToArray());
    }

    internal override void Talk(Npc npc)
    {
        if (npc == _manager)
        {
            switch (_stage)
            {
                case 0:
                    W.Say(_manager, "Demo day. Three members are out on the hole and each one has a problem. Find out what it is, come back, and tell me which demo club to pull for them.",
                        ("UNDERSTOOD", () => { _stage = 1; Next(); }));
                    break;
                case 1: W.Say(_manager, "You have not spoken to all three yet."); break;
                case 2: Pull(0); break;
                case 3: W.Say(_manager, "Go on. They are waiting."); break;
                default:
                    W.Say(_manager, _happy switch
                    {
                        3 => "Three out of three walked away happy. I might have to keep you.",
                        0 => "None of them liked what you brought. We will call it a learning day.",
                        _ => $"{_happy} out of 3 walked away happy. Not bad for a demo day.",
                    }, ("CLOCK OUT", () => Done = true));
                    break;
            }
            return;
        }
        var i = Array.IndexOf(_members, npc);
        var (club, problem, topic) = Fittings[_needs[i]];
        if (_stage == 0) W.Say(npc, $"Are you the one doing the fitting? Have a word with {First(_manager)} first.");
        else if (_stage is 1 or 2) W.Say(npc, problem, ("I WILL FIND SOMETHING", () => { _heard[i] = true; Next(); }));
        else if (_stage == 3 && !_served[i])
        {
            _served[i] = true;
            var right = _picks[i] == _needs[i];
            if (right) { _happy++; Tips += 20; }
            npc.Puppet.Play(W.Once(right ? Roam.Cheer : Roam.Shake), W.IdleMove);
            W.Say(npc, right ? $"The {club}. That is exactly what I needed. Thank you." + Tip(20)
                : $"The {Fittings[_picks[i]].Club}? I asked about {topic}. Well. I will give it a swing.", ("ENJOY", Next));
        }
        else W.Say(npc, "I am still getting used to it.");
    }
}

internal sealed class CoachJob : RoamJob
{
    private static readonly float[] Rates = { 1.8f, .55f, 1f };
    private readonly Npc[] _juniors = new Npc[3];
    private readonly int[] _tempo = new int[3];
    private readonly bool[] _coached = new bool[3];
    private Npc _lead = null!;
    private int _stage, _right, _watching = -1;

    protected override void Start()
    {
        _lead = W.Add(Named("Hallie Brandt", "Hal Brandt"), "Clinic lead", 3.5f, 2.5f, new(0x3B8C5A, 0x2B2F3A, 0x6E6E6E, 1.04f));
        var names = W.Female ? new[] { "Mia", "Joni", "Tess" } : new[] { "Milo", "Jonah", "Ted" };
        var looks = new NpcLook[] { new(0xE46E9C, 0x1F3A5F, 0x2A1B12, .86f), new(0xE0A93A, 0x2B2F3A, 0xB8894A, .9f), new(0x2F6FB5, 0xC9B89A, 0x8C3B1F, .83f) };
        var spots = new[] { (-7f, 10f), (0f, 14f), (7f, 10f) };
        for (var i = 0; i < 3; i++)
        {
            _juniors[i] = W.Add(names[i], "Junior", spots[i].Item1, spots[i].Item2, looks[i], W.Address);
            _tempo[i] = W.Random.Next(3);
        }
        Goal("Report to " + _lead.Name, "The clinic lead is waiting by the tee.", Above(_lead));
    }

    private void Next()
    {
        var open = Array.FindIndex(_coached, c => !c);
        if (open < 0) { _stage = 2; Goal("Report back to " + _lead.Name, "All three juniors coached.", Above(_lead)); }
        else Goal("Watch each junior swing and coach their tempo", $"{_coached.Count(c => c)} of 3 coached.", Above(_juniors[open], .86f));
    }

    private void Watch(int junior)
    {
        _watching = junior;
        _juniors[junior].Puppet.Play(W.Once(Roam.Swing, Rates[_tempo[junior]]), W.IdleMove);
    }

    internal override void Tick()
    {
        if (_watching < 0 || _juniors[_watching].Puppet.Current.Track == Roam.Swing) return;
        var junior = _watching;
        _watching = -1;
        W.Say(_juniors[junior], "Well? What do you think?",
            ("SLOW DOWN, YOU ARE RUSHING", () => Judge(junior, 0)),
            ("SWING THROUGH, DO NOT QUIT ON IT", () => Judge(junior, 1)),
            ("LOVELY TEMPO, CHANGE NOTHING", () => Judge(junior, 2)),
            ("SHOW ME AGAIN", () => Watch(junior)));
    }

    private void Judge(int junior, int answer)
    {
        var npc = _juniors[junior];
        var right = answer == _tempo[junior];
        _coached[junior] = true;
        if (right) { _right++; Tips += 25; }
        npc.Puppet.Play(W.Once(right ? Roam.Cheer : Roam.Shake), W.IdleMove);
        W.Say(npc, right ? "That is what Coach Brandt keeps saying! I will work on it." + Tip(25)
            : "Really? That is the opposite of what Coach Brandt told me last week.", ("KEEP AT IT", Next));
    }

    internal override void Talk(Npc npc)
    {
        if (npc == _lead)
        {
            void Demo() => _lead.Puppet.Play(W.Once(Roam.Swing), W.IdleMove);
            if (_stage == 0)
                W.Say(_lead, "Junior clinic today. Three kids on the line. Watch each of them swing and tell them one thing about their tempo. One thing. Want to see mine first, for reference?",
                    ("SHOW ME", () => { _stage = 1; Next(); Demo(); }), ("I KNOW GOOD TEMPO", () => { _stage = 1; Next(); }));
            else if (_stage == 1)
                W.Say(_lead, "Some rush it, some quit on it, and now and then one of them has it just right.", ("SHOW ME YOURS AGAIN", Demo), ("BACK TO THE KIDS", null));
            else
                W.Say(_lead, _right switch
                {
                    3 => "Three out of three. You have an eye for this.",
                    0 => "They all look confused. Tempo is harder to see than people think.",
                    _ => $"You read {_right} of 3 right. They will be better for it.",
                }, ("CLOCK OUT", () => Done = true));
            return;
        }
        var i = Array.IndexOf(_juniors, npc);
        if (_stage == 0) W.Say(npc, "Coach Brandt said to wait for the new coach. Is that you?");
        else if (_coached[i]) W.Say(npc, "I am working on it!");
        else if (_watching < 0) W.Say(npc, "Watch this one!", ("GO ON", () => Watch(i)));
    }
}
