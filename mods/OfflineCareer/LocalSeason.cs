using System;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;

namespace OpenFairway.Mods;

/// <summary>
/// PGA TOUR 2K21's career was made for a game that is online. Three things stop it offline, each after a round:
///  - The finished scorecard is sent to the server and the career waits for the answer. Offline there is none,
///    so the event never completes and the career home offers the round that was just played again.
///  - When a season's last event is done the season itself is sent, and the next one is set up, the same way.
///  - The level the round earned is kept by the server, so it is gone with the next start of the game.
///
/// When the career is opened again the game looks for a finished scorecard in the local save and, if there is
/// one, wants to send it first. Offline that fails and the game goes back to the main menu. The result of that
/// one check is answered here: there is no server to send to, so it counts as done.
///
/// The game has a read-only server setting of its own: everything it would send is acknowledged without being
/// sent. That setting is on here from the moment a career round is finished, and while a tour is chosen, until
/// the career home is back. The game holds its local saves back with it, so once the home is up the setting is
/// put back and the career is stored with the game's own save function.
///
/// A round's ids are made while it is set up, and the game only gives them the local kind while its "online"
/// flag is up; with those the round in progress is stored locally as well. The flag is up for that moment.
///
/// The level is the game's own count of experience; it is written to this mod's data folder and given back to
/// the game at the next start. The game's level rewards are currency and store items. With the Offline Pro Shop
/// mod running they are that mod's business: it keeps the balance and what is owned, and the game's notices for
/// them are shown. Without it there is nothing behind them, so their notices are not shown, nothing is
/// unlocked, and the balance in the header stays at zero.
/// </summary>
public sealed unsafe partial class OfflineCareer
{
    private const string Pga2K21 = "pga2k21";
    private const int ReadOnlyServer = 5;                 // the game's Endpoint.ServerTarget.RetailReadOnly
    private const string NetworkErrorCode = "HB-RS [";    // part of every server error notice the game shows
    private const string XpFileName = "level.txt";
    private const string RoundScreen = "ProTourEventGameplay", HomeScreen = "ProTourHome", TourScreen = "ProTourSelect";
    private static readonly TimeSpan RoundSetupTail = TimeSpan.FromSeconds(8);

    private IntPtr _endpoint, _getScorecards, _userLevel, _header, _screenContainer, _gameConfiguration;
    private bool _seasonResolved, _seasonBroken;

    private bool _answering;         // the read-only setting is on
    private bool _roundWasPlayed;    // it went on because a round was finished (not for choosing a first tour)
    private bool _savedAtTours;
    private int _serverTarget;       // the game's own setting, put back afterwards
    private long _answerAgainAt;     // frame at which the setting goes back on after a save made part-way
    private IntPtr _liveRound;       // round screen that was seen with an unfinished scorecard

    private bool _roundStarting;     // a career round is being set up
    private DateTime _roundSetupEnds;

    private const string CheckCallbackOwner = "ProTourOnboarding.<>c__DisplayClass13_0";
    private const string CheckCallback = "<LoadCareer>b__1";
    private const string CheckField = "ensureScorecardTaskSuccess";
    private static OfflineCareer? _checkOwner;
    private int _checkTries;
    private bool _checkGuarded, _checkNoted;

    private int _xpKept = -1;        // experience in the file; -1 until it has been read
    private bool _rewardsNoted, _levelScreen;
    private bool? _shopRunning;

    /// <summary>The Offline Pro Shop mod keeps a balance and the owned items, so level rewards are real with it.</summary>
    private bool ShopRunning => _shopRunning ??= System.Linq.Enumerable.Any(_ctx.Mods.Installed,
        m => m.Running && m.Folder.Equals("OfflineShop", StringComparison.OrdinalIgnoreCase));

    private bool ResolveSeason()
    {
        if (_seasonBroken) return false;
        if (_seasonResolved) return true;
        _endpoint = _rt.FindClass("HB.Golf", "", "Endpoint");
        var scorecard = _rt.FindClass("HB.Golf", "", "Scorecard");
        _getScorecards = scorecard == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(scorecard, "GetScorecards", 0);
        _userLevel = _rt.FindClass("HB.Golf", "", "UserLevel");
        _header = _rt.FindClass("HB.Golf", "MVC", "HeaderState");
        if (_endpoint == IntPtr.Zero || _getScorecards == IntPtr.Zero)
        {
            _seasonBroken = true;
            _ctx.Log.Warn("Career round types not found; a finished career round may not count (game update?).");
            return false;
        }
        _seasonResolved = true;
        return true;
    }

    /// <summary>Looked for a few times: the game's classes are not all there in the first moments.</summary>
    private void GuardScorecardCheck()
    {
        if (_checkGuarded || _checkTries >= 20) return;
        _checkTries++;
        var owner = _rt.FindClass("HB.Golf", "MVC", CheckCallbackOwner);
        var callback = owner == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(owner, CheckCallback, 1);
        var takesFlag = callback != IntPtr.Zero && _rt.GetClassName(_rt.GetParameterClass(callback, 0)).EndsWith("Boolean");
        if (!takesFlag || *(IntPtr*)callback == IntPtr.Zero)
        {
            if (_checkTries == 20) _ctx.Log.Warn("Career scorecard check not found; the career may return to the main menu after a round (game update?).");
            return;
        }
        // A method record starts with the address of its code; see ClubPassOffline.
        _checkOwner = this;
        *(IntPtr*)callback = (IntPtr)(delegate* unmanaged<IntPtr, byte, IntPtr, void>)&OnScorecardChecked;
        _checkGuarded = true;
    }

    /// <summary>The game's callback keeps the result of the check; this one keeps "done" whatever it was.</summary>
    [UnmanagedCallersOnly]
    private static void OnScorecardChecked(IntPtr closure, byte sent, IntPtr method)
    {
        var self = _checkOwner;
        if (self == null) return;
        try
        {
            self._rt.SetField(closure, self._rt.GetClass(closure), CheckField, (byte)1);
            // The career has just been loaded and its home is not built yet: the moment for the season's results.
            self.RestoreSeasonResults(self.Ref(self.Ref(closure, "<>4__this"), "career"));
            if (sent != 0 || self._checkNoted) return;
            self._checkNoted = true;
            self._ctx.Log.Info("The game could not send a finished scorecard (there is no server); the career goes on without that.");
        }
        catch (Exception e)
        {
            self._ctx.Log.Error("Career scorecard check stand-in failed: " + e);
        }
    }

    /// <summary>Runs a few times a second while the career is in use (2K21).</summary>
    private void KeepSeason()
    {
        if (!ResolveSeason()) return;
        var (name, controller) = FrontScreen();
        if (name == null) return;
        TrackRoundSetup(name);
        if (name == HomeScreen) RestoreSeasonResults(Ref(controller, "career"));
        if (ShopRunning)
        {
            // The shop mod pays for levels and shows the balance.
        }
        else if (name == "GolferLeveling")
        {
            _levelScreen = true;
            HoldLevelRewards(controller);
            ShowNoBalance();
        }
        else if (_levelScreen)
        {
            _levelScreen = false;
            ShowNoBalance();
        }

        if (!_answering)
        {
            var finished = name == RoundScreen && RoundFinished(controller);
            if (!finished && name != TourScreen) return;
            _serverTarget = _rt.GetStaticField<int>(_endpoint, "serverTarget");
            _rt.SetStaticField(_endpoint, "serverTarget", ReadOnlyServer);
            _answering = true;
            _roundWasPlayed = finished;
            _savedAtTours = false;
            _answerAgainAt = 0;
            _liveRound = IntPtr.Zero;
            _ctx.Log.Info(finished
                ? "Career round finished; the game's server requests are answered here until the career home."
                : "Choosing a tour; the game's server requests are answered here until the career home.");
            return;
        }

        if (_answerAgainAt != 0)
        {
            if (_ctx.MainThread.Frame < _answerAgainAt) return;
            _answerAgainAt = 0;
            _rt.SetStaticField(_endpoint, "serverTarget", ReadOnlyServer);
        }

        var idle = _ctx.Ui.IdleScreen;
        if (idle == TourScreen && _roundWasPlayed && !_savedAtTours)
        {
            // The season is over and the next tour is not chosen yet: store that, in case the game is closed here.
            _savedAtTours = true;
            _rt.SetStaticField(_endpoint, "serverTarget", _serverTarget);
            SaveCareer(controller, "season finished");
            _answerAgainAt = _ctx.MainThread.Frame + 90;
        }
        else if (idle is HomeScreen or "MainMenu")
        {
            _answering = false;
            _rt.SetStaticField(_endpoint, "serverTarget", _serverTarget);
            if (idle == HomeScreen) SaveCareer(controller, _roundWasPlayed && !_savedAtTours ? "after the round" : "new season");
            // Should the game ever leave for the main menu after a round, what the round changed is still stored.
            else if (_roundWasPlayed && !_savedAtTours) SaveCareer(IntPtr.Zero, "after the round, at the main menu");
            KeepLevel();
        }
    }

    /// <summary>The screen in front, also during play and while another is on its way in.</summary>
    private (string? Name, IntPtr Controller) FrontScreen()
    {
        if (_screenContainer == IntPtr.Zero || !_rt.IsAlive(_screenContainer))
        {
            var found = _rt.FindObjectsOfType(_screens);
            _screenContainer = found.Length > 0 ? found[0] : IntPtr.Zero;
            if (_screenContainer == IntPtr.Zero) return (null, IntPtr.Zero);
        }
        var screen = Ref(_screenContainer, "currentScreen");
        if (screen == IntPtr.Zero) return (null, IntPtr.Zero);
        return (_rt.ReadString(Ref(screen, "name")), Ref(screen, "controller"));
    }

    /// <summary>True once the round on this screen has been played to its end. A scorecard that was already
    /// complete when the screen came up belongs to the round before, unless the game is about to send it.</summary>
    private bool RoundFinished(IntPtr roundScreen)
    {
        IntPtr card;
        try
        {
            var cards = _rt.ReadArray(_rt.Invoke(_getScorecards, IntPtr.Zero));
            card = cards.Length > 0 ? cards[0] : IntPtr.Zero;
        }
        catch (Exception)
        {
            return false;   // no round is loaded yet
        }
        if (card == IntPtr.Zero) return false;
        var cardClass = _rt.GetClass(card);
        if (_rt.GetField<byte>(card, cardClass, "complete") == 0)
        {
            _liveRound = roundScreen;
            return false;
        }
        // The game takes the id off a finished scorecard just before it sends it.
        return _liveRound == roundScreen || _rt.GetField<IntPtr>(card, cardClass, "_id") == IntPtr.Zero;
    }

    private void TrackRoundSetup(string screen)
    {
        if (screen == "ProTourPreRound")
        {
            _roundStarting = true;
            _roundSetupEnds = DateTime.MaxValue;
        }
        else if (_roundStarting)
        {
            if (screen == RoundScreen)
            {
                if (_roundSetupEnds == DateTime.MaxValue) _roundSetupEnds = DateTime.UtcNow + RoundSetupTail;
                else if (DateTime.UtcNow > _roundSetupEnds) _roundStarting = false;
            }
            else if (screen is HomeScreen or "MainMenu") _roundStarting = false;
        }
    }

    /// <summary>Stores the career with the game's own save function.</summary>
    private void SaveCareer(IntPtr screen, string when)
    {
        try
        {
            var career = screen == IntPtr.Zero ? IntPtr.Zero : Ref(screen, "career");
            if (career == IntPtr.Zero) career = ConfiguredCareer();   // the tour choice holds none of its own
            if (career == IntPtr.Zero)
            {
                _ctx.Log.Warn($"Career not saved ({when}): the game has none loaded.");
                return;
            }
            var submit = _rt.FindMethod(_rt.GetClass(career), "SubmitDirty", 1);
            if (submit == IntPtr.Zero) return;
            byte force = 1;
            _rt.Invoke(submit, career, (IntPtr)(&force));
            _ctx.Log.Info($"Career saved ({when}).");
            KeepSeasonResults(career);
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Career not saved: " + e.Message);
        }
    }

    /// <summary>The career the last round was set up for; the game keeps working on this one object.</summary>
    private IntPtr ConfiguredCareer()
    {
        if (_gameConfiguration == IntPtr.Zero) _gameConfiguration = _rt.FindClass("HB.Golf", "", "GameConfiguration");
        if (_gameConfiguration == IntPtr.Zero) return IntPtr.Zero;
        var found = _rt.FindObjectsOfType(_gameConfiguration);
        return found.Length > 0 ? Ref(found[0], "proTourCareer") : IntPtr.Zero;
    }

    // ---- level ---------------------------------------------------------------------------------------------

    /// <summary>The level screen queues a notice for each reward of a new level: currency and store items. Without
    /// the shop mod those are not given out, so the notices are taken off the queue; the experience and the level stay.</summary>
    private void HoldLevelRewards(IntPtr levelScreen)
    {
        var rewards = Ref(levelScreen, "levelRewards");
        if (rewards == IntPtr.Zero) return;
        var listClass = _rt.GetClass(rewards);
        if (_rt.GetField<int>(rewards, listClass, "_size") == 0) return;
        _rt.SetField(rewards, listClass, "_size", 0);
        if (_rewardsNoted) return;
        _rewardsNoted = true;
        _ctx.Log.Info("Level rewards (currency and store items) are not handed out offline; the level itself is kept.");
    }

    /// <summary>The level screen adds each reward to the balance shown in the header, which is only a number on
    /// screen offline: there is no account behind it. The game's own setter puts it back to zero.</summary>
    private void ShowNoBalance()
    {
        if (_header == IntPtr.Zero) return;
        try
        {
            long none = 0;
            _rt.Invoke(_rt.FindMethod(_header, "SetWallet", 1), IntPtr.Zero, (IntPtr)(&none));
        }
        catch (Exception e)
        {
            _header = IntPtr.Zero;
            _ctx.Log.Warn("Header balance not reset: " + e.Message);
        }
    }

    /// <summary>Shows the level that goes with the kept experience in the header, by the game's own reckoning.</summary>
    private void ShowLevel()
    {
        if (_header == IntPtr.Zero || _userLevel == IntPtr.Zero || _xpKept <= 0) return;
        try
        {
            var xp = _xpKept;
            var reckoned = _rt.Invoke(_rt.FindMethod(_userLevel, "GetUserLevelForPoints", 1), IntPtr.Zero, (IntPtr)(&xp));
            if (reckoned == IntPtr.Zero) return;
            var boxed = _rt.Invoke(_rt.FindMethod(_userLevel, "GetCurrentDisplayLevel", 0), reckoned);
            if (boxed == IntPtr.Zero) return;
            var level = *(int*)(boxed + 2 * IntPtr.Size);
            _rt.Invoke(_rt.FindMethod(_header, "SetUserLevel", 1), IntPtr.Zero, (IntPtr)(&level));
        }
        catch (Exception e)
        {
            _header = IntPtr.Zero;
            _ctx.Log.Warn("Header level not set: " + e.Message);
        }
    }

    private string XpPath => Path.Combine(_ctx.DataDirectory, XpFileName);

    /// <summary>Gives the game back the local golfer's experience of earlier sessions.</summary>
    private void RestoreLevel()
    {
        if (_userLevel == IntPtr.Zero) return;
        try
        {
            if (_xpKept < 0)
            {
                _xpKept = File.Exists(XpPath) && int.TryParse(File.ReadAllText(XpPath).Trim(), NumberStyles.None,
                    CultureInfo.InvariantCulture, out var kept) ? kept : 0;
                if (_xpKept > 0) _ctx.Log.Info($"Level restored from earlier sessions ({_xpKept} XP).");
            }
            if (_xpKept <= 0) return;
            var have = CachedXp(LocalUserId);
            if (have < _xpKept) AddCachedXp(LocalUserId, _xpKept - have);
        }
        catch (Exception e)
        {
            _userLevel = IntPtr.Zero;
            _ctx.Log.Warn("Level not restored: " + e.Message);
        }
    }

    private void KeepLevel()
    {
        if (_userLevel == IntPtr.Zero || _xpKept < 0) return;
        try
        {
            var xp = CachedXp(LocalUserId);
            if (xp <= _xpKept) return;
            var temp = XpPath + ".tmp";
            File.WriteAllText(temp, xp.ToString(CultureInfo.InvariantCulture));
            File.Move(temp, XpPath, true);
            _xpKept = xp;
            _ctx.Log.Info($"Level saved ({xp} XP).");
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Level not saved: " + e.Message);
        }
    }

    private int CachedXp(string userId)
    {
        var boxed = _rt.Invoke(_rt.FindMethod(_userLevel, "GetXPFromCache", 1), IntPtr.Zero, _rt.NewString(userId));
        return boxed == IntPtr.Zero ? 0 : *(int*)(boxed + 2 * IntPtr.Size);
    }

    private void AddCachedXp(string userId, int xp) =>
        _rt.Invoke(_rt.FindMethod(_userLevel, "IncrementUserXp", 2), IntPtr.Zero, _rt.NewString(userId), (IntPtr)(&xp));
}
