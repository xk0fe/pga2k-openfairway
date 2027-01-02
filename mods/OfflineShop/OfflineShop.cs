using System;
using System.Collections.Generic;
using System.Linq;
using OpenFairway.API;

namespace OpenFairway.Mods;

/// <summary>
/// PGA TOUR 2K21's MyPLAYER shop, offline. The game's servers were shut down, and with them went the balance,
/// the list of what a player owns and every purchase. The shop itself is still in the game and lists its items
/// offline; what is missing is kept here, in a file in this mod's data folder:
///  - The balance. The game pays currency for each golfer level (its own amount, 250 in the last build) and
///    hands out that level's items; both are given here as the level is reached. The level is the game's own
///    count of experience, which Offline Career keeps between sessions.
///  - What is owned. The game asks its own unlock list which items are owned, and keeps that list in a file of
///    its own; the ids are kept here as well and put back into the list whenever they are missing from it. The
///    list is keyed by user, and an offline session has two (the Steam user at the menus, Offline Career's
///    local user once the career was opened), so both get the same list.
///  - Buying. The game's PURCHASE sends a request and asks for a connection when there is none. The shop's
///    own purchase prompt is kept, and its PURCHASE rows run this mod's purchase instead: the price comes off
///    the balance, the item goes into the unlock list and the shop's tile is updated the way the game does it.
/// Only what the game itself offers for currency can be bought: the prompt is the game's, and it is not shown
/// for items tied to paid content, a sponsor, a rival or the Clubhouse Pass. Nothing is sent anywhere.
/// </summary>
public sealed unsafe class OfflineShop : IFairwayMod
{
    private const string CareerUserId = "commonStorageOpenFairway";   // Offline Career's local user
    private const string ClickBinding = "MVC.Bindings+OnClick";
    private const string NeedsPurchaseBinding = "MVC.PropItemBinding+RequiresPurchase";
    private const int ActionStride = 0x30, ActionOffset = 0x20;       // MVC.InteractiveAction and its "action"
    private const int ArrayData = 0x20;
    private const int DefaultLevelReward = 250;

    private IModContext _ctx = null!;
    private IGameRuntime _rt = null!;
    private Wallet? _wallet;

    private IntPtr _bank, _header, _user, _userLevel, _unlockManagerClass, _unlockSetClass, _assetsClass, _popupsClass,
        _modelClass, _settingsClass, _boolClass;
    private IntPtr _userId, _setWallet, _xpFromCache, _levelForPoints, _displayLevel, _notify;
    private bool _resolved, _broken;

    private IntPtr _popups, _unlockManager, _assets;          // live objects, looked up again when they are gone
    private IntPtr _lastPopup;
    private IntPtr _buy, _buyAndEquip;                        // this mod's two game-side actions
    private IntPtr _pending, _pendingHold;                    // the purchase the open prompt is for

    private IntPtr _equipScreen, _equipItem, _equipScreenHold, _equipItemHold;
    private long _equipAt;

    private long _nextSlow;
    private readonly Dictionary<IntPtr, int> _applied = new(); // unlock list -> how many owned ids it was given
    private long _shownBalance = -1;
    private int _balanceTicks;
    private string? _notice;
    private bool _menuSeen;                                   // the main menu has been up in this session
    private readonly HashSet<string> _warned = new();

    public string Id => "openfairway.offlineshop";

    public void OnLoad(IModContext ctx)
    {
        _ctx = ctx;
        _rt = ctx.Runtime;
        try
        {
            _wallet = Wallet.Load(ctx.DataDirectory);
        }
        catch (Exception e)
        {
            // Never start over an unreadable file: that would write an empty wallet on top of it.
            ctx.Log.Warn("The wallet file could not be read, so the shop stays as the game left it: " + e.Message);
            return;
        }
        ctx.MainThread.Update += Tick;
        ctx.Log.Info($"Offline shop: balance {_wallet.Balance}, {_wallet.Owned.Count} item(s) owned, paid up to level {_wallet.Level}.");
    }

    private void Tick()
    {
        if (_broken || _wallet == null) return;
        var frame = _ctx.MainThread.Frame;
        try
        {
            if (!Resolve()) return;
            if ((frame & 1) == 0) WatchPrompt();
            if (_equipAt != 0 && frame >= _equipAt) FinishEquip();
            if (frame < _nextSlow) return;
            _nextSlow = frame + 30;
            KeepUnlocks();
            ShowOwned();
            PayLevels();
            ShowBalance();
            if (_ctx.Ui.MainMenuReady) _menuSeen = true;
            if (_notice != null && _ctx.Ui.MainMenuReady)
            {
                _ctx.Ui.ShowNotice("PRO SHOP", _notice);
                _notice = null;
            }
        }
        catch (Exception e)
        {
            WarnOnce("Offline shop: " + e.Message);
        }
    }

    private bool Resolve()
    {
        if (_resolved) return true;
        _bank = _rt.FindClass("HB.Golf", "", "BankDatabase");
        _header = _rt.FindClass("HB.Golf", "MVC", "HeaderState");
        _user = _rt.FindClass("HB.Golf", "", "User");
        _userLevel = _rt.FindClass("HB.Golf", "", "UserLevel");
        _unlockManagerClass = _rt.FindClass("HB.Golf", "", "UnlockableManager");
        _unlockSetClass = _rt.FindClass("HB.Golf", "", "UnlockedItemsReal");
        _assetsClass = _rt.FindClass("HB.Golf", "", "PlayerAssetsLoadManager");
        _popupsClass = _rt.FindClass("HB.Golf", "MVC", "PopupContainer");
        _modelClass = _rt.FindClass("HB.Golf", "MVC", "Model");
        _settingsClass = _rt.FindClass("HB.Golf", "", "ServerSettings");
        _screensClass = _rt.FindClass("HB.Golf", "MVC", "ScreenContainer");
        _standInClass = _rt.FindClass("HB.Golf", "", "UnlockedItemsNull");
        _boolClass = _rt.FindClass("mscorlib", "System", "Boolean");
        var action = _rt.FindClass("mscorlib", "System", "Action");

        _userId = _rt.FindMethod(_user, "Id", 0);
        _setWallet = _rt.FindMethod(_header, "SetWallet", 1);
        _xpFromCache = _rt.FindMethod(_userLevel, "GetXPFromCache", 1);
        _levelForPoints = _rt.FindMethod(_userLevel, "GetUserLevelForPoints", 1);
        _displayLevel = _rt.FindMethod(_userLevel, "GetCurrentDisplayLevel", 0);
        _notify = _rt.FindMethod(_modelClass, "NotifyObservers", 3);

        var found = new[] { _bank, _unlockManagerClass, _unlockSetClass, _assetsClass, _popupsClass, _screensClass, _boolClass,
            action, _userId,
            _setWallet, _xpFromCache, _levelForPoints, _displayLevel, _notify };
        if (found.Any(p => p == IntPtr.Zero))
        {
            _broken = true;
            _ctx.Log.Warn("Shop types not found; the offline shop is unavailable (game update?).");
            return false;
        }
        _buy = _rt.CreateDelegate(action, () => Buy(false));
        _buyAndEquip = _rt.CreateDelegate(action, () => Buy(true));
        _resolved = true;
        return true;
    }

    // ---- the purchase prompt -----------------------------------------------------------------------------------

    /// <summary>Looks at each prompt the game opens. The shop's purchase prompt is a list of rows; a row's action
    /// is a pair: first what the row does (the game's purchase), then closing the prompt. The first half of the
    /// PURCHASE rows is replaced with this mod's purchase, so the prompt still closes the game's way.</summary>
    private void WatchPrompt()
    {
        if (_popups == IntPtr.Zero || !_rt.IsAlive(_popups))
        {
            var found = _rt.FindObjectsOfType(_popupsClass);
            _popups = found.Length > 0 ? found[0] : IntPtr.Zero;
            if (_popups == IntPtr.Zero) return;
        }
        var top = Ref(_popups, "topPopup");
        if (top == _lastPopup) return;
        _lastPopup = top;
        DropPending();
        if (top == IntPtr.Zero) return;

        var menu = TryRef(TryRef(top, "controller"), "menu");
        var rows = TryRef(TryRef(TryRef(menu, "createTemplate"), "m_target"), "popupChoices");
        if (rows == IntPtr.Zero) return;
        foreach (var row in _rt.ReadArray(TryRef(rows, "_models")))
        {
            if (row == IntPtr.Zero) continue;
            var name = _rt.ReadString(TryRef(row, "<inspectorName>k__BackingField")) ?? "";
            if (!name.StartsWith("Purchase", StringComparison.Ordinal)) continue;
            var actions = TryRef(Loose(row, ClickBinding), "data");
            if (actions == IntPtr.Zero || ArrayLength(actions) < 1) continue;
            var pair = TryRef(*(IntPtr*)(actions + ArrayData + ActionOffset), "m_target");
            var purchase = TryRef(TryRef(TryRef(TryRef(pair, "oldAction"), "m_target"), "action"), "m_target");
            if (purchase == IntPtr.Zero || !ClassOf(purchase).StartsWith("MVC.Changing", StringComparison.Ordinal)) continue;
            if (TryRef(purchase, "<>4__this") == IntPtr.Zero) continue;
            if (_pending == IntPtr.Zero)
            {
                _pending = purchase;
                _pendingHold = _rt.Hold(purchase);   // nothing else refers to it once the row's action is replaced
            }
            _rt.SetReference(pair, "oldAction", name.Contains("Equip", StringComparison.Ordinal) ? _buyAndEquip : _buy);
        }
    }

    private void DropPending()
    {
        if (_pendingHold != IntPtr.Zero) _rt.Release(_pendingHold);
        _pending = _pendingHold = IntPtr.Zero;
    }

    /// <summary>Runs when the player picks PURCHASE or PURCHASE &amp; EQUIP in the game's prompt.</summary>
    private void Buy(bool equip)
    {
        try
        {
            var purchase = _pending;
            if (purchase == IntPtr.Zero || _wallet == null) return;
            var screen = Ref(purchase, "<>4__this");

            // The shop's item: a cloth or club item with the store entry in "info", a club set with it in "item",
            // or (decals) the store entry itself next to the tile's model.
            var item = TryRef(purchase, "item");
            if (item == IntPtr.Zero) item = TryRef(purchase, "itemData");
            if (item == IntPtr.Zero) throw new InvalidOperationException("the prompt names no item");
            IntPtr entry, tile;
            if (HasField(item, "cost"))
            {
                entry = item;
                tile = TryRef(purchase, "model");
            }
            else
            {
                entry = TryRef(item, "info");
                if (entry == IntPtr.Zero) entry = TryRef(item, "item");
                tile = TryRef(item, "<model>k__BackingField");
                if (tile == IntPtr.Zero) tile = TryRef(item, "model");
            }
            if (entry == IntPtr.Zero || !HasField(entry, "cost")) throw new InvalidOperationException("the item has no store entry");

            var entryClass = _rt.GetClass(entry);
            var id = _rt.ReadString(_rt.GetField<IntPtr>(entry, entryClass, "id")) ?? "";
            var cost = _rt.GetField<int>(entry, entryClass, "cost");
            if (id.Length == 0 || cost < 0) throw new InvalidOperationException("the store entry is incomplete");

            if (!ForCurrency(entry, false))
            {
                _ctx.MainThread.Post(() => _ctx.Ui.ShowNotice("NOT FOR SALE",
                    "The game does not sell this item for currency, so the offline shop leaves it alone."));
                return;
            }
            if (_wallet.Balance < cost)
            {
                var message = $"This costs {cost:N0} and you have {_wallet.Balance:N0}. Each golfer level pays {LevelReward():N0}.";
                _ctx.MainThread.Post(() => _ctx.Ui.ShowNotice("NOT ENOUGH CURRENCY", message));
                return;
            }

            _wallet.Spend(cost, id);
            foreach (var set in UnlockSets()) AddTo(set, entry);
            MarkBought(screen, item, entry, tile, id);
            _shownBalance = -1;
            ShowBalance();
            _ctx.Log.Info($"Bought {id} for {cost}; balance {_wallet.Balance}.");

            if (equip && item != entry)
            {
                // Once the prompt has closed, the item is clicked the way the player would: owned, so it is put on.
                ReleaseEquip();
                _equipScreen = screen;
                _equipItem = item;
                _equipScreenHold = _rt.Hold(screen);
                _equipItemHold = _rt.Hold(item);
                _equipAt = _ctx.MainThread.Frame + 20;
            }
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Purchase not made: " + e.Message);
        }
    }

    /// <summary>The shop's own record of what is owned, and the tile on screen.</summary>
    private void MarkBought(IntPtr screen, IntPtr item, IntPtr entry, IntPtr tile, string id)
    {
        var status = TryRef(screen, "purchaseStatus");
        if (status != IntPtr.Zero)
        {
            var set = _rt.FindMethod(_rt.GetClass(status), "set_Item", 2);
            var ok = 0;   // the game's RestError.OK
            if (set != IntPtr.Zero) _rt.Invoke(set, status, _rt.NewString(id), (IntPtr)(&ok));
        }
        // The clothing list has a function that refreshes one tile's price and lock text.
        var refresh = item == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(_rt.GetClass(screen), "AddPurchaseInfo", 1);
        if (refresh != IntPtr.Zero)
        {
            try { _rt.Invoke(refresh, screen, item); }
            catch (Exception e) { WarnOnce("Tile not refreshed: " + e.Message); }
        }
        ClearPrice(tile);
        // The panel beside the list still shows the price. The club set list has a function that draws the panel;
        // the other lists draw it in their hover handler.
        var panel = _rt.FindMethod(_rt.GetClass(screen), "UpdateClubOverviewPanel", 2);
        if (panel != IntPtr.Zero && HasField(screen, "previewClub"))
        {
            try { _rt.Invoke(panel, screen, entry, Ref(screen, "previewClub")); }
            catch (Exception e) { WarnOnce("Club panel not refreshed: " + e.Message); }
            return;
        }
        var hover = tile == IntPtr.Zero ? IntPtr.Zero : _rt.FindMethod(_rt.GetClass(screen), "OnHover", 1);
        if (hover == IntPtr.Zero) return;
        try { _rt.Invoke(hover, screen, tile); }
        catch (Exception e) { WarnOnce("Item panel not refreshed: " + e.Message); }
    }

    /// <summary>Takes the price off a tile: the tile's "needs purchase" value, told to whatever shows it.</summary>
    private bool ClearPrice(IntPtr tile)
    {
        var flag = Loose(tile, NeedsPurchaseBinding);
        if (flag == IntPtr.Zero) return false;
        var now = TryRef(flag, "data");
        if (now != IntPtr.Zero && !Truth(now)) return false;   // already shown as owned
        byte no = 0;
        var boxed = _rt.Box(_boolClass, &no);
        _rt.SetReference(flag, "data", boxed);
        _rt.Invoke(_notify, tile, _rt.NewString(NeedsPurchaseBinding), boxed, Ref(flag, "fieldType"));
        return true;
    }

    // ---- what is owned, on the shop's screens ------------------------------------------------------------------

    /// <summary>
    /// The game asks for the unlock list of the current user. Once the career has been opened the user is the
    /// career's local profile, which the game does not count as an account: for such a user it hands out a
    /// stand-in list that owns nothing, whatever the real list holds. While that profile is the user, the
    /// stand-in is the player's own list, so every screen sees what is owned.
    /// </summary>
    private void LendToCareerProfile(IntPtr owned)
    {
        if (_standInClass == IntPtr.Zero) return;
        var now = _rt.GetStaticField<IntPtr>(_standInClass, "instance");
        if (_currentUser == CareerUserId && owned != IntPtr.Zero)
        {
            if (now == owned) return;
            if (!_standInKept)
            {
                _standInKept = true;
                _standIn = now;
                if (now != IntPtr.Zero) _rt.Hold(now);
            }
            _rt.SetStaticReference(_standInClass, "instance", owned);
            if (!_lendNoted) _ctx.Log.Info("The career profile now sees the items this PC owns.");
            _lendNoted = true;
        }
        else if (_standInKept && now != _standIn)
        {
            _rt.SetStaticReference(_standInClass, "instance", _standIn);
        }
    }

    private IntPtr _standInClass, _standIn;
    private bool _standInKept, _lendNoted;
    private string? _currentUser;

    /// <summary>
    /// A shop screen that was built while the game still answered "not owned" (see above) is put right here:
    /// the items the list holds are marked as owned the way a purchase marks one, and the club screens are
    /// handed the list itself.
    /// </summary>
    private void ShowOwned()
    {
        var sets = UnlockSets();
        var owned = sets.Count > 0 ? sets[0] : IntPtr.Zero;
        LendToCareerProfile(owned);
        var screen = ShopScreen();
        if (screen != _shopScreen || _wallet!.Owned.Count != _shopOwned)
        {
            _shopScreen = screen;
            _shopOwned = _wallet!.Owned.Count;
            _shopChecked.Clear();
        }
        if (screen == IntPtr.Zero || owned == IntPtr.Zero) return;

        // The club screens keep the list they were built with.
        if (HasField(screen, "unlockedItems"))
        {
            var held = TryRef(screen, "unlockedItems");
            if (held != owned && (held == IntPtr.Zero || _rt.GetClass(held) != _unlockSetClass))
                _rt.SetReference(screen, "unlockedItems", owned);
        }

        var all = TryRef(screen, "allItems");
        if (all == IntPtr.Zero) return;
        var items = ClassOf(all).Contains("List", StringComparison.Ordinal)
            ? _rt.ReadArray(TryRef(all, "_items")).Take(Math.Max(0, _rt.GetField<int>(all, _rt.GetClass(all), "_size")))
            : _rt.ReadArray(all);
        var status = TryRef(screen, "purchaseStatus");
        IntPtr hasStatus = IntPtr.Zero, getStatus = IntPtr.Zero, setStatus = IntPtr.Zero, refresh = IntPtr.Zero;
        if (status != IntPtr.Zero && ClassOf(status).Contains("Dictionary", StringComparison.Ordinal))
        {
            var statusClass = _rt.GetClass(status);
            hasStatus = _rt.FindMethod(statusClass, "ContainsKey", 1);
            getStatus = _rt.FindMethod(statusClass, "get_Item", 1);
            setStatus = _rt.FindMethod(statusClass, "set_Item", 2);
            refresh = _rt.FindMethod(_rt.GetClass(screen), "AddPurchaseInfo", 1);
        }
        var isUnlocked = _rt.FindMethod(_unlockSetClass, "IsUnlocked", 1);
        if (isUnlocked == IntPtr.Zero) return;

        var marked = 0;
        foreach (var item in items)
        {
            if (item == IntPtr.Zero || _shopChecked.Contains(item)) continue;
            var entry = TryRef(item, "info");
            if (entry == IntPtr.Zero) entry = TryRef(item, "item");
            if (entry == IntPtr.Zero || !HasField(entry, "cost")) { _shopChecked.Add(item); continue; }
            var key = _rt.GetField<IntPtr>(entry, _rt.GetClass(entry), "id");
            if (key == IntPtr.Zero) { _shopChecked.Add(item); continue; }
            // The clothing list fills its answers in as they arrive; an item without one yet is looked at again.
            if (hasStatus != IntPtr.Zero && !Truth(_rt.Invoke(hasStatus, status, key))) continue;
            _shopChecked.Add(item);
            if (!Truth(_rt.Invoke(isUnlocked, owned, entry))) continue;

            var changed = false;
            if (getStatus != IntPtr.Zero && Number(_rt.Invoke(getStatus, status, key)) != 0)
            {
                var ok = 0;   // the game's RestError.OK
                _rt.Invoke(setStatus, status, key, (IntPtr)(&ok));
                if (refresh != IntPtr.Zero) _rt.Invoke(refresh, screen, item);
                changed = true;
            }
            var tile = TryRef(item, "<model>k__BackingField");
            if (tile == IntPtr.Zero) tile = TryRef(item, "model");
            if (ClearPrice(tile)) changed = true;
            if (changed) marked++;
        }
        if (marked > 0 && _shopNoted != screen)
        {
            _shopNoted = screen;
            _ctx.Log.Info($"Shop screen: {marked} owned item(s) shown as owned for this profile.");
        }
    }

    private IntPtr _shopScreen, _shopNoted;
    private int _shopOwned;
    private readonly HashSet<IntPtr> _shopChecked = new();

    /// <summary>The shop screen in front, if one is.</summary>
    private IntPtr ShopScreen()
    {
        if (_screens == IntPtr.Zero || !_rt.IsAlive(_screens))
        {
            var found = _rt.FindObjectsOfType(_screensClass);
            _screens = found.Length > 0 ? found[0] : IntPtr.Zero;
            if (_screens == IntPtr.Zero) return IntPtr.Zero;
        }
        var controller = TryRef(TryRef(_screens, "currentScreen"), "controller");
        return ClassOf(controller).StartsWith("MVC.Changing", StringComparison.Ordinal) ? controller : IntPtr.Zero;
    }

    private IntPtr _screens, _screensClass;

    private void FinishEquip()
    {
        // Not while a prompt is still up: the click would go to the shop under it.
        if (Ref(_popups, "topPopup") != IntPtr.Zero)
        {
            if (_ctx.MainThread.Frame > _equipAt + 600) { _equipAt = 0; ReleaseEquip(); }
            return;
        }
        _equipAt = 0;
        try
        {
            var click = _rt.FindMethod(_rt.GetClass(_equipScreen), "OnPrimaryClick", 1);
            if (click != IntPtr.Zero && Flag(_equipScreen, "<isShown>k__BackingField")) _rt.Invoke(click, _equipScreen, _equipItem);
        }
        catch (Exception e)
        {
            _ctx.Log.Warn("Bought, but not put on: " + e.Message);
        }
        finally
        {
            ReleaseEquip();
        }
    }

    private void ReleaseEquip()
    {
        if (_equipScreenHold != IntPtr.Zero) _rt.Release(_equipScreenHold);
        if (_equipItemHold != IntPtr.Zero) _rt.Release(_equipItemHold);
        _equipScreen = _equipItem = _equipScreenHold = _equipItemHold = IntPtr.Zero;
    }

    // ---- what is owned -----------------------------------------------------------------------------------------

    /// <summary>The game's unlock lists for the users of this session. The career's local user has none of its
    /// own (the game only makes one for a user it could load from the server), so it shares the first list.</summary>
    private List<IntPtr> UnlockSets()
    {
        var sets = new List<IntPtr>();
        if (_unlockManager == IntPtr.Zero || !_rt.IsAlive(_unlockManager))
        {
            var found = _rt.FindObjectsOfType(_unlockManagerClass);
            _unlockManager = found.Length > 0 ? found[0] : IntPtr.Zero;
            if (_unlockManager == IntPtr.Zero) return sets;
        }
        var lists = Ref(_unlockManager, "unlocks");
        if (lists == IntPtr.Zero) return sets;
        var listsClass = _rt.GetClass(lists);
        var has = _rt.FindMethod(listsClass, "ContainsKey", 1);
        var get = _rt.FindMethod(listsClass, "get_Item", 1);
        var put = _rt.FindMethod(listsClass, "set_Item", 2);
        if (has == IntPtr.Zero || get == IntPtr.Zero || put == IntPtr.Zero) return sets;

        // The account the game started with comes first: its list is the one the game loaded from its own
        // profile. The career's local user has none, so it is given the same list.
        var current = _rt.ReadString(_rt.Invoke(_userId, IntPtr.Zero));
        _currentUser = current;
        if (!string.IsNullOrEmpty(current) && current != CareerUserId) _account = current;
        var missing = new List<string>();
        foreach (var user in new[] { _account, current, CareerUserId })
        {
            if (string.IsNullOrEmpty(user)) continue;
            var key = _rt.NewString(user);
            var set = Truth(_rt.Invoke(has, lists, key)) ? _rt.Invoke(get, lists, key) : IntPtr.Zero;
            if (set == IntPtr.Zero) { if (!missing.Contains(user)) missing.Add(user); }
            else if (!sets.Contains(set)) sets.Add(set);
        }
        if (missing.Count == 0) return sets;

        var shared = sets.Count > 0 ? sets[0] : _madeSet;
        if (shared == IntPtr.Zero)
        {
            // The game has no list at all. At the start it is still loading its own, so one is made only once a
            // menu has been up for a while, and only once.
            if (_ctx.Ui.IdleScreen == null) { _noListSince = 0; return sets; }
            var now = Environment.TickCount64;
            if (_noListSince == 0) _noListSince = now;
            if (now - _noListSince < 5000) return sets;
            shared = _madeSet = _rt.NewObject(_unlockSetClass, ".ctor");
            _rt.Hold(shared);
            _ctx.Log.Info("The game had no unlock list offline; one was made for this session.");
        }
        foreach (var user in missing) _rt.Invoke(put, lists, _rt.NewString(user), shared);
        if (!sets.Contains(shared)) sets.Add(shared);
        return sets;
    }

    private string? _account;      // the account the game started with
    private IntPtr _madeSet;       // the one list this mod made, when the game had none
    private long _noListSince;

    /// <summary>Puts the owned items back into the game's unlock lists: at the start, and again whenever the game
    /// has replaced a list's contents.</summary>
    private void KeepUnlocks()
    {
        if (_wallet!.Owned.Count == 0) return;
        var database = Database();
        if (database == IntPtr.Zero) return;
        List<IntPtr>? entries = null;
        foreach (var set in UnlockSets())
        {
            if (_applied.TryGetValue(set, out var given) && given == _wallet.Owned.Count)
            {
                // Still there? One item tells: the game replaces a list whole.
                entries ??= Entries(database, _wallet.Owned.Take(1));
                if (entries.Count == 0 || Truth(Call(set, "IsUnlocked", entries[0]))) continue;
            }
            foreach (var entry in Entries(database, _wallet.Owned)) AddTo(set, entry);
            _applied[set] = _wallet.Owned.Count;
        }
    }

    private void AddTo(IntPtr set, IntPtr entry) => Call(set, "AddItem", entry);

    /// <summary>True for what the game sells for currency, and with <paramref name="levelItems"/> also for what
    /// it gives for a golfer level. Never for an item that is only part of paid content, or that comes from a
    /// sponsor, a rival or the Clubhouse Pass.</summary>
    private bool ForCurrency(IntPtr entry, bool levelItems)
    {
        const int purchase = 0, golfLevel = 1;   // the game's UnlockType
        var entryClass = _rt.GetClass(entry);
        var kind = _rt.GetField<int>(entry, entryClass, "unlockType");
        if (kind != purchase && !(levelItems && kind == golfLevel)) return false;
        var paidContent = TryRef(entry, "dlcContentIds");
        return paidContent == IntPtr.Zero || ArrayLength(paidContent) == 0 || Flag(entry, "dlcAndPurchaseable");
    }

    private List<IntPtr> Entries(IntPtr database, IEnumerable<string> ids)
    {
        var entries = new List<IntPtr>();
        var get = _rt.FindMethod(_rt.GetClass(database), "GetPurchasable", 1);
        if (get == IntPtr.Zero) return entries;
        foreach (var id in ids)
        {
            var entry = _rt.Invoke(get, database, _rt.NewString(id));
            // The wallet file is the player's to read, but an id written into it by hand does not unlock paid content.
            if (entry != IntPtr.Zero && ForCurrency(entry, true)) entries.Add(entry);
        }
        return entries;
    }

    /// <summary>The game's store catalogue, once it is loaded.</summary>
    private IntPtr Database()
    {
        if (_assets == IntPtr.Zero || !_rt.IsAlive(_assets))
        {
            var found = _rt.FindObjectsOfType(_assetsClass);
            _assets = found.Length > 0 ? found[0] : IntPtr.Zero;
            if (_assets == IntPtr.Zero) return IntPtr.Zero;
        }
        return TryRef(_assets, "<proShopDatabase>k__BackingField");
    }

    // ---- the balance -------------------------------------------------------------------------------------------

    private int LevelReward()
    {
        try
        {
            var get = _rt.FindMethod(_settingsClass, "get_currencyLevelReward", 0);
            var amount = get == IntPtr.Zero ? 0 : Number(_rt.Invoke(get, IntPtr.Zero));
            return amount > 0 ? amount : DefaultLevelReward;
        }
        catch (Exception)
        {
            return DefaultLevelReward;
        }
    }

    /// <summary>The golfer's level by the game's own reckoning, from the experience it holds for this session's
    /// users.</summary>
    private int GolferLevel()
    {
        var xp = 0;
        foreach (var user in new[] { _rt.ReadString(_rt.Invoke(_userId, IntPtr.Zero)), CareerUserId })
        {
            if (string.IsNullOrEmpty(user)) continue;
            xp = Math.Max(xp, Number(_rt.Invoke(_xpFromCache, IntPtr.Zero, _rt.NewString(user))));
        }
        if (xp <= 0) return 1;
        var reckoned = _rt.Invoke(_levelForPoints, IntPtr.Zero, (IntPtr)(&xp));
        return reckoned == IntPtr.Zero ? 1 : Math.Max(1, Number(_rt.Invoke(_displayLevel, reckoned)));
    }

    /// <summary>Pays for each level reached since the last payment, and hands out the items the game gives for
    /// those levels.</summary>
    private void PayLevels()
    {
        var level = GolferLevel();
        if (level <= _wallet!.Level) return;
        var database = Database();
        if (database == IntPtr.Zero) return;   // the items come with the payment, so wait for the catalogue

        var reward = LevelReward();
        var items = new List<string>();
        var forLevel = _rt.FindMethod(_rt.GetClass(database), "GetPurchasablesForUserLevel", 1);
        for (var l = _wallet.Level + 1; l <= level && forLevel != IntPtr.Zero; l++)
        {
            var n = l;
            foreach (var entry in Enumerate(_rt.Invoke(forLevel, database, (IntPtr)(&n))))
            {
                var id = _rt.ReadString(_rt.GetField<IntPtr>(entry, _rt.GetClass(entry), "id"));
                if (!string.IsNullOrEmpty(id) && ForCurrency(entry, true)) items.Add(id);
            }
        }
        var levels = level - _wallet.Level;
        var amount = (long)levels * reward;
        _wallet.Pay(amount, level, items);
        _shownBalance = -1;
        _ctx.Log.Info($"Golfer level {level}: {amount} paid for {levels} level(s), {items.Count} level item(s) unlocked; balance {_wallet.Balance}.");
        // After a round the game shows its own notices for the level. This one is for levels that were reached
        // before the mod kept a balance, which are paid at the start.
        if (_ctx.Ui.MainMenuReady || !_menuSeen)
            _notice = $"Level {level} reached: {amount:N0} added to your balance, which is now {_wallet.Balance:N0}. Spend it in MyPLAYER.";
    }

    /// <summary>Walks one of the game's lazy lists (a LINQ iterator) with its own functions.</summary>
    private List<IntPtr> Enumerate(IntPtr sequence)
    {
        var result = new List<IntPtr>();
        if (sequence == IntPtr.Zero) return result;
        var start = _rt.FindMethod(_rt.GetClass(sequence), "GetEnumerator", 0);
        if (start == IntPtr.Zero) { WarnOnce("Level items not read: the game's list has no enumerator."); return result; }
        var walker = _rt.Invoke(start, sequence);
        if (walker == IntPtr.Zero) return result;
        var walkerClass = _rt.GetClass(walker);
        var next = _rt.FindMethod(walkerClass, "MoveNext", 0);
        var current = _rt.FindMethod(walkerClass, "get_Current", 0);
        if (next == IntPtr.Zero || current == IntPtr.Zero) { WarnOnce("Level items not read: the game's list cannot be walked."); return result; }
        while (result.Count < 64 && Truth(_rt.Invoke(next, walker)))
        {
            var entry = _rt.Invoke(current, walker);
            if (entry != IntPtr.Zero) result.Add(entry);
        }
        return result;
    }

    /// <summary>Shows the balance where the game shows one. The game has a field that stands in for the server's
    /// balance (its developers' own), and the header has a setter; the header is set again now and then because
    /// the game puts its own idea of the balance there after a round.</summary>
    private void ShowBalance()
    {
        var balance = _wallet!.Balance;
        var shown = (int)Math.Min(balance, int.MaxValue);
        // Nullable<int>: the value, then whether there is one.
        _rt.SetStaticField(_bank, "balanceOverride", (long)(uint)shown | 1L << 32);
        if (_ctx.Ui.IdleScreen == null) return;   // not during play or a screen change
        if (balance == _shownBalance && ++_balanceTicks < 4) return;
        _balanceTicks = 0;
        _shownBalance = balance;
        _rt.Invoke(_setWallet, IntPtr.Zero, (IntPtr)(&balance));
    }

    // ---- helpers -----------------------------------------------------------------------------------------------

    private IntPtr Ref(IntPtr obj, string field) => obj == IntPtr.Zero ? IntPtr.Zero : _rt.GetField<IntPtr>(obj, _rt.GetClass(obj), field);

    private IntPtr TryRef(IntPtr obj, string field)
    {
        if (obj == IntPtr.Zero) return IntPtr.Zero;
        try { return _rt.GetField<IntPtr>(obj, _rt.GetClass(obj), field); }
        catch (Exception) { return IntPtr.Zero; }
    }

    private bool HasField(IntPtr obj, string field)
    {
        try { _rt.GetField<int>(obj, _rt.GetClass(obj), field); return true; }
        catch (Exception) { return false; }
    }

    private bool Flag(IntPtr obj, string field) => _rt.GetField<byte>(obj, _rt.GetClass(obj), field) != 0;
    private string ClassOf(IntPtr obj) => obj == IntPtr.Zero ? "" : _rt.GetClassName(_rt.GetClass(obj));
    private static bool Truth(IntPtr boxed) => boxed != IntPtr.Zero && *(byte*)(boxed + 2 * IntPtr.Size) != 0;
    private static int Number(IntPtr boxed) => boxed == IntPtr.Zero ? 0 : *(int*)(boxed + 2 * IntPtr.Size);
    private static int ArrayLength(IntPtr array) => *(int*)(array + 0x18);

    private IntPtr Call(IntPtr obj, string method, params IntPtr[] args)
    {
        var found = _rt.FindMethod(_rt.GetClass(obj), method, args.Length);
        if (found == IntPtr.Zero) throw new InvalidOperationException($"{ClassOf(obj)}.{method} not found");
        return _rt.Invoke(found, obj, args);
    }

    /// <summary>One of a model's values by its binding name (the holder, whose "data" is the value).</summary>
    private IntPtr Loose(IntPtr model, string binding)
    {
        var values = TryRef(model, "looseData");
        if (values == IntPtr.Zero) return IntPtr.Zero;
        var valuesClass = _rt.GetClass(values);
        var has = _rt.FindMethod(valuesClass, "ContainsKey", 1);
        var get = _rt.FindMethod(valuesClass, "get_Item", 1);
        if (has == IntPtr.Zero || get == IntPtr.Zero) return IntPtr.Zero;
        var key = _rt.NewString(binding);
        return Truth(_rt.Invoke(has, values, key)) ? _rt.Invoke(get, values, key) : IntPtr.Zero;
    }

    private void WarnOnce(string message)
    {
        if (_warned.Add(message)) _ctx.Log.Warn(message);
    }
}
