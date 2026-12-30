using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using OpenFairway.API;

namespace OpenFairway.Mods.Climb;

/// <summary>The other people of a job on foot. Each one is a golfer the game makes up with its own character
/// creator: a face, a build and an outfit drawn from what the game has. The game's golfer loader builds and
/// dresses the model, the way it does for the other golfers of a round. A copy of the body is kept for the job
/// and the model goes straight back to the game. Only made-up men and women are used, never one of the game's
/// real players. People are made one at a time, over a few frames each.</summary>
internal sealed unsafe class RoamCast : IDisposable
{
    internal sealed record Person(IntPtr Body, bool Female, float Scale);

    private enum Stage { Next, Load, Dress, Settle, Done }

    // What the games call a golfer who is not one of their real players.
    private const int Man = 0, Woman = 1;
    // A model that is only borrowed. The game's loader frees it when it is given back.
    private const int Temporary = 2;
    private static readonly string[] Cosmetic = { "TransformCopy", "Hair", "Cloth" };

    private readonly RoamEngine _e;
    private readonly IGameRuntime _rt;
    private readonly IntPtr _loader, _clothes, _clubs, _bag;
    private readonly IntPtr _preferences, _model, _random;
    private readonly IntPtr _draw, _load, _release, _tidy, _init, _gear, _commit, _loading;
    private readonly IntPtr _outfit, _headLoading;
    private bool? _waits, _hasHead, _hasJobs, _countsJobs;
    private readonly int _drawArgs, _initArgs, _gearArgs;
    private readonly List<Person> _people = new();
    // Models on loan from the game for as long as the job lasts: the task, the choices and the golfer of each.
    private readonly List<(IntPtr Task, IntPtr Choices, IntPtr Root)> _borrowed = new();
    private readonly int _count, _seed;
    private Stage _stage;
    private IntPtr _choices, _task, _golfer, _root, _dressing;
    private bool _female;
    private double _since, _quietSince = -1;
    private int _taken;
    private bool _kept, _dressed;

    /// <summary>True once nobody else is coming: everyone is ready, or making them stopped.</summary>
    internal bool Settled => _stage == Stage.Done;
    internal int Ready => _people.Count;
    internal string? Problem { get; private set; }

    internal RoamCast(IGameRuntime rt, int count, int seed)
    {
        _rt = rt;
        _e = new RoamEngine(rt);
        (_count, _seed) = (count, seed);
        var loaderClass = _e.Class("PlayerAssetsLoadManager");
        _loader = rt.FindObjectsOfType(loaderClass).FirstOrDefault(_e.Alive);
        if (_loader == IntPtr.Zero) throw new InvalidOperationException("The golfer loader is not running");
        _e.Keep(_loader);
        _clothes = _e.Keep(rt.GetField<IntPtr>(_loader, loaderClass, "<proClothingShop>k__BackingField"));
        _clubs = _e.Keep(rt.GetField<IntPtr>(_loader, loaderClass, "<proClubShop>k__BackingField"));
        if (_clothes == IntPtr.Zero) throw new InvalidOperationException("The clothing shop is not loaded");

        _model = _e.Class("PlayerModel");
        _preferences = _e.Class("ModelPreferences");
        _random = rt.FindClass("mscorlib", "System", "Random");
        IntPtr Need(IntPtr klass, string name, params int[] counts)
        {
            foreach (var n in counts)
            {
                var method = rt.FindMethod(klass, name, n);
                if (method != IntPtr.Zero) return method;
            }
            throw new InvalidOperationException(name + " unavailable");
        }
        int Count(IntPtr klass, string name, int first) => rt.FindMethod(klass, name, first) != IntPtr.Zero ? first : first - 1;
        _drawArgs = Count(_preferences, "Random", 3);
        _initArgs = Count(_model, "InitForGameplay", 6);
        _gearArgs = Count(_model, "UpdateGear", 4);
        _draw = Need(_preferences, "Random", _drawArgs);
        _init = Need(_model, "InitForGameplay", _initArgs);
        _gear = Need(_model, "UpdateGear", _gearArgs);
        _load = Need(loaderClass, "LoadPlayer", 2);
        _release = Need(loaderClass, "ReleasePlayer", 2);
        _loading = Need(_model, "IsLoading", 0);
        _tidy = rt.FindMethod(loaderClass, "CleanupUnusedTemporaryTasks", 0);
        // The first game keeps a change of clothes back until told to show it.
        _commit = _gearArgs == 3 ? rt.FindMethod(_model, "CommitChanges", 0) : IntPtr.Zero;
        if (_random == IntPtr.Zero) throw new InvalidOperationException("No random numbers");

        // What tells that the game is still working on a model. Which of these there are depends on the game.
        var head = rt.FindClass("HB.Golf", "", "HeadEditor");
        _headLoading = head != IntPtr.Zero ? rt.FindMethod(head, "IsLoading", 0) : IntPtr.Zero;
        _outfit = rt.FindClass("HB.Golf", "", "OutfitCompositor");

        // A model is set up with a bag of clubs. The golfer's own is lent for that and taken back before the
        // model is returned.
        var mine = Roam.Golfer(_e);
        if (mine == IntPtr.Zero) throw new InvalidOperationException("The golfer is not on the course");
        _bag = _e.Keep(rt.GetField<IntPtr>(mine, _model, "<GolfBag>k__BackingField"));
    }

    /// <summary>The next person who is ready, or null when there is nobody left.</summary>
    internal Person? Take() => _taken < _people.Count ? _people[_taken++] : null;

    internal void Tick(double now)
    {
        if (_stage == Stage.Done) return;
        try { Step(now); }
        catch (Exception e)
        {
            Problem = e.Message;
            Stop();
        }
    }

    private void Step(double now)
    {
        switch (_stage)
        {
            case Stage.Next:
                if (_people.Count >= _count) { Stop(); return; }
                _choices = Draw(_seed * 31 + _people.Count);
                // Nothing in the game holds the choices until the model takes them.
                _e.Keep(_choices);
                var use = Temporary;
                _task = _e.Keep(_rt.Invoke(_load, _loader, _choices, (IntPtr)(&use)));
                if (_task == IntPtr.Zero) throw new InvalidOperationException("The loader gave no model");
                (_stage, _since) = (Stage.Load, now);
                return;

            case Stage.Load:
                var taskClass = _rt.GetClass(_task);
                if (_rt.GetField<byte>(_task, taskClass, "<isComplete>k__BackingField") == 0)
                {
                    if (now - _since > 8) throw new InvalidOperationException("The model did not load");
                    return;
                }
                _root = _e.Keep(_rt.GetField<IntPtr>(_task, taskClass, "_result"));
                if (!_e.Alive(_root)) throw new InvalidOperationException("The model did not load");
                _golfer = _e.Keep(_e.Call("GameObject", "GetComponent(System.Type)", _root, _rt.GetTypeObject(_model)));
                if (!_e.Alive(_golfer)) throw new InvalidOperationException("The model has no golfer");
                if (_initArgs == 6) _rt.Invoke(_init, _golfer, _choices, _clothes, _clubs, _bag, IntPtr.Zero, IntPtr.Zero);
                else _rt.Invoke(_init, _golfer, _choices, _clothes, _clubs, _bag, IntPtr.Zero);
                byte yes = 1;
                _dressing = _e.Keep(_gearArgs == 4
                    ? _rt.Invoke(_gear, _golfer, _choices, _clothes, (IntPtr)(&yes), (IntPtr)(&yes))
                    : _rt.Invoke(_gear, _golfer, _choices, _clothes, (IntPtr)(&yes)));
                (_stage, _since) = (Stage.Dress, now);
                _dressed = false;
                return;

            case Stage.Dress:
                if (!Complete(_dressing))
                {
                    if (now - _since > 15) throw new InvalidOperationException("A model never finished dressing");
                    return;
                }
                if (_commit != IntPtr.Zero) _rt.Invoke(_commit, _golfer);
                _dressed = true;
                (_stage, _since, _quietSince) = (Stage.Settle, now, -1);
                return;

            case Stage.Settle:
                // The clothes are painted over the next frames, and the head may still be on its way. A copy made
                // before that wears a test pattern, and a model given back before that takes the game down
                // when its outfit arrives. So the game has to have been done with it for a while.
                if (!Quiet()) _quietSince = -1;
                else if (_quietSince < 0) _quietSince = now;
                if (_quietSince < 0 || now - _quietSince < .6 || now - _since < .8)
                {
                    if (now - _since > 15) throw new InvalidOperationException("A model never finished loading");
                    return;
                }
                _people.Add(Copy());
                Keep();
                _stage = Stage.Next;
                return;
        }
    }

    /// <summary>Asks the character creator until it makes somebody up. It also deals the game's real players.</summary>
    private IntPtr Draw(int seed)
    {
        var dice = _rt.NewObject(_random, ".ctor(System.Int32)", (IntPtr)(&seed));
        byte guest = 0;
        // No preference for a man or a woman: an empty optional value.
        var either = stackalloc byte[16];
        new Span<byte>(either, 16).Clear();
        for (var i = 0; i < 400; i++)
        {
            var choices = _drawArgs == 3
                ? _rt.Invoke(_draw, IntPtr.Zero, dice, (IntPtr)(&guest), (IntPtr)either)
                : _rt.Invoke(_draw, IntPtr.Zero, dice, (IntPtr)(&guest));
            if (choices == IntPtr.Zero) continue;
            var kind = _rt.GetField<int>(choices, _preferences, "Category");
            if (kind is not (Man or Woman)) continue;
            _female = kind == Woman;
            return choices;
        }
        throw new InvalidOperationException("The character creator made nobody up");
    }

    /// <summary>Whether this game's objects have a field, found out on the first one met.</summary>
    private bool Has(ref bool? known, IntPtr obj, IntPtr klass, string field)
    {
        if (known is { } answer) return answer;
        try
        {
            if (klass == IntPtr.Zero) known = false;
            else { _rt.GetField<byte>(obj, klass, field); known = true; }
        }
        catch (Exception) { known = false; }
        return known == true;
    }

    /// <summary>True when the game has nothing left to do on the borrowed model.</summary>
    private bool Quiet()
    {
        if (!_dressed || !_e.Alive(_golfer)) return false;
        if (RoamEngine.Value<byte>(_rt.Invoke(_loading, _golfer)) != 0) return false;
        if (Has(ref _waits, _golfer, _model, "<WaitingForCommit>k__BackingField")
            && _rt.GetField<byte>(_golfer, _model, "<WaitingForCommit>k__BackingField") != 0) return false;
        if (_headLoading != IntPtr.Zero && Has(ref _hasHead, _golfer, _model, "headEditor"))
        {
            var head = _rt.GetField<IntPtr>(_golfer, _model, "headEditor");
            if (head != IntPtr.Zero && RoamEngine.Value<byte>(_rt.Invoke(_headLoading, head)) != 0) return false;
        }
        if (Has(ref _hasJobs, _golfer, _model, "outfitCompositor"))
        {
            var outfit = _rt.GetField<IntPtr>(_golfer, _model, "outfitCompositor");
            if (outfit != IntPtr.Zero && Has(ref _countsJobs, outfit, _outfit, "activeCompositeJobs")
                && _rt.GetField<int>(outfit, _outfit, "activeCompositeJobs") != 0) return false;
        }
        return true;
    }

    private bool Complete(IntPtr task)
    {
        if (task == IntPtr.Zero) return true;
        var ask = _rt.FindMethod(_rt.GetClass(task), "get_isComplete", 0);
        return ask == IntPtr.Zero || RoamEngine.Value<byte>(_rt.Invoke(ask, task)) != 0;
    }

    /// <summary>A copy of the dressed body that runs none of the golfer's own logic, put away until the job
    /// places it. Scripts that only keep hair and cloth on the body stay on.</summary>
    private Person Copy()
    {
        var body = _rt.GetField<IntPtr>(_golfer, _model, "model");
        if (!_e.Alive(body)) throw new InvalidOperationException("The model has no body");
        var copy = _e.Keep(_e.Call("Object", "Instantiate(UnityEngine.Object)", IntPtr.Zero, body));
        if (copy == IntPtr.Zero) throw new InvalidOperationException("The model could not be copied");
        foreach (var script in _e.ComponentsBelow(copy, "MonoBehaviour"))
        {
            var kind = _rt.GetClassName(_rt.GetClass(script));
            if (!Cosmetic.Any(kind.Contains)) _e.Enable(script, false);
        }
        var size = RoamEngine.Value<Vector3>(_e.Call("Transform", "get_lossyScale", _e.Call("GameObject", "get_transform", body)));
        byte off = 0;
        _e.Call("GameObject", "SetActive", copy, (IntPtr)(&off));
        return new Person(copy, _female, size.Y is > .5f and < 1.5f ? size.Y : 1);
    }

    /// <summary>Puts the model that was copied out of sight until the job is over. The copy shares its skin
    /// and clothes with it, and the game would dress a model that was given back as the next person.</summary>
    private void Keep()
    {
        var (task, choices, golfer, root) = (_task, _choices, _golfer, _root);
        _task = _choices = _golfer = _root = _dressing = IntPtr.Zero;
        // The bag is the golfer's. The model must not take it along.
        if (_e.Alive(golfer) && _bag != IntPtr.Zero)
            try { _rt.SetReference(golfer, "<GolfBag>k__BackingField", IntPtr.Zero); } catch (Exception) { }
        byte off = 0;
        _e.Call("GameObject", "SetActive", root, (IntPtr)(&off));
        _borrowed.Add((task, choices, root));
    }

    private void Stop()
    {
        if (_stage == Stage.Done) return;
        _stage = Stage.Done;
        if (_task == IntPtr.Zero) return;
        // A model the game is still working on is left alone: giving it back now could take the game down
        // when its outfit arrives. The game frees it with the round.
        _kept = true;
        if (_e.Alive(_golfer) && _bag != IntPtr.Zero)
            try { _rt.SetReference(_golfer, "<GolfBag>k__BackingField", IntPtr.Zero); } catch (Exception) { }
        _task = _choices = _golfer = _root = _dressing = IntPtr.Zero;
    }

    /// <summary>Stops making people, removes them and gives their models back to the game.</summary>
    public void Dispose()
    {
        Stop();
        // Also those the job placed: nothing may still wear what goes back to the game.
        foreach (var person in _people)
            try { _e.Destroy(person.Body); } catch (Exception) { }
        _people.Clear();
        _taken = 0;
        foreach (var (task, choices, root) in _borrowed)
            try
            {
                if (!_e.Alive(root) || !_e.Alive(_loader)) continue;
                byte on = 1;
                _e.Call("GameObject", "SetActive", root, (IntPtr)(&on));
                _rt.Invoke(_release, _loader, task, choices);
            }
            catch (Exception e) { Problem ??= e.Message; }
        var all = _borrowed.Count;
        _borrowed.Clear();
        try { if (all > 0 && !_kept && _tidy != IntPtr.Zero && _e.Alive(_loader)) _rt.Invoke(_tidy, _loader); } catch (Exception) { }
    }
}
