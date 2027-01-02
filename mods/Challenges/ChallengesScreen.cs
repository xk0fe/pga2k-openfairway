using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenFairway.API;

namespace OpenFairway.Mods;

/// <summary>
/// The challenge list, in the look of the game's own menus: courses on the left, the selected course's challenges
/// beside them, and the selected challenge with its objectives on the right.
/// </summary>
internal sealed class ChallengesScreen
{
    // docs/design.md
    private const uint Bg = 0x0F0F1DFFu, Strip = 0x191923FFu, TileTop = 0x3F4653FFu, TileBottom = 0x242731FFu, TileHover = 0x2E323DFFu,
        Line = 0x454850FFu, Text = 0xF4F4F4FFu, Muted = 0xAEB4C6FFu, Faint = 0x6E7486FFu, Cream = 0xFDEDDAFFu, Gold = 0xE9B949FFu;

    private const float Top = 262, CourseX = 56, CourseW = 400, ListX = 480, ListW = 560, DetailX = 1084, DetailW = 780,
        RowH = 58, RowGap = 6;
    private const int CourseRows = 10, ListRows = 10;

    private readonly IModContext _ctx;
    private readonly Challenges _mod;
    private readonly IUiScreen _screen;
    private List<(string CourseId, string Name, List<Challenge> Items)> _groups = new();
    private string _course = "";
    private int _selected = -1, _courseTop, _listTop;

    public ChallengesScreen(IModContext ctx, Challenges mod)
    {
        _ctx = ctx;
        _mod = mod;
        _screen = ctx.Ui.CreateScreen();
        _screen.HideGameUi = true;
        _screen.Render = Draw;
        _screen.OnBack = () => _screen.Close();
    }

    public void Open()
    {
        if (_groups.Count == 0)
        {
            // Courses in the order of their first challenge, which puts the game's opening lessons first.
            _groups = _mod.All.GroupBy(c => c.CourseId)
                .Select(g => (g.Key, g.First().CourseName, g.OrderBy(c => c.Id).ToList()))
                .OrderBy(g => g.Item3[0].Id).ToList();
            if (_groups.Count > 0) _course = _groups[0].CourseId;
        }
        _screen.Open();
        _screen.Invalidate(true);
    }

    public void Close() { if (_screen.IsOpen) _screen.Close(); }

    public bool IsOpen => _screen.IsOpen;

    public void Refresh() { if (_screen.IsOpen) _screen.Invalidate(); }

    private void Draw(IUiCanvas c)
    {
        c.Rect(0, 0, 1920, 1080, 0x0F0F1DF4u);
        c.Gradient(0, 0, 1920, 200, 0x0A0A14C0u, UiGradient.Down);

        var total = _mod.All.Sum(ch => ch.Objectives.Count);
        var earned = _mod.All.Sum(_mod.Stars);
        using (c.Group(0f, 12))
        {
            c.Label(CourseX + 2, 64, 900, 60, "CHALLENGES", 50, Text, UiAlign.Left, true);
            c.Gradient(0, 160, 1300, 50, Strip, UiGradient.Right);
            c.Label(CourseX, 160, 1100, 50, "The game's own challenges, played offline. Stars are kept on this PC.", 21, Muted);
            c.Label(1464, 70, 400, 30, "OBJECTIVES MET", 15, Faint, UiAlign.Right, true);
            c.Label(1464, 98, 400, 44, $"{earned} / {total}", 32, earned > 0 ? Gold : Text, UiAlign.Right);
        }

        var group = _groups.FirstOrDefault(g => g.CourseId == _course);
        using (c.Group(0.05f, 14)) Courses(c);
        if (group.Items != null)
        {
            if (_selected < 0 || _selected >= group.Items.Count) _selected = 0;
            using (c.Group(0.1f, 14)) ChallengeList(c, group.Items);
            using (c.Group(0.15f, 14)) Details(c, group.Items[_selected]);
        }

        using (c.Group(0.25f, 0))
            Keycap(c, 56, 1010, "Esc", "Back", () => _screen.Close());
    }

    private void Courses(IUiCanvas c)
    {
        c.Label(CourseX, Top - 34, CourseW, 24, "COURSE", 15, Faint, UiAlign.Left, true);
        _courseTop = Math.Clamp(_courseTop, 0, Math.Max(0, _groups.Count - CourseRows));
        for (var i = 0; i < CourseRows && _courseTop + i < _groups.Count; i++)
        {
            var group = _groups[_courseTop + i];
            var y = Top + i * (RowH + RowGap);
            var isSelected = group.CourseId == _course;
            c.Clickable(CourseX, y, CourseW, RowH, () => SelectCourse(group.CourseId), TileBottom, TileHover, 4);
            c.Gradient(CourseX, y, CourseW, RowH, TileTop, UiGradient.Down);
            c.Outline(CourseX, y, CourseW, RowH, Line, 6);
            if (isSelected) c.Slide("challenges.course", CourseX, y, CourseW, RowH, Cream, 4);
            var done = group.Items.Sum(_mod.Stars);
            var all = group.Items.Sum(ch => ch.Objectives.Count);
            c.Label(CourseX + 20, y, CourseW - 130, RowH, group.Name, group.Name.Length > 26 ? 17 : 21, isSelected ? Bg : Text);
            c.Label(CourseX + CourseW - 110, y, 90, RowH, $"{done}/{all}", 19, isSelected ? 0x5A5560FFu : done >= all ? Gold : Muted, UiAlign.Right);
        }
        Pager(c, CourseX, CourseW, _courseTop, CourseRows, _groups.Count, step => { _courseTop += step; _screen.Invalidate(); });
    }

    private void ChallengeList(IUiCanvas c, List<Challenge> items)
    {
        c.Label(ListX, Top - 34, ListW, 24, "CHALLENGE", 15, Faint, UiAlign.Left, true);
        _listTop = Math.Clamp(_listTop, 0, Math.Max(0, items.Count - ListRows));
        for (var i = 0; i < ListRows && _listTop + i < items.Count; i++)
        {
            var index = _listTop + i;
            var challenge = items[index];
            var y = Top + i * (RowH + RowGap);
            var isSelected = index == _selected;
            c.Clickable(ListX, y, ListW, RowH, () => Choose(index, challenge), TileBottom, TileHover, 4, null, () => Select(index));
            c.Gradient(ListX, y, ListW, RowH, TileTop, UiGradient.Down);
            c.Outline(ListX, y, ListW, RowH, Line, 6);
            if (isSelected) c.Slide("challenges.row", ListX, y, ListW, RowH, Cream, 4);
            var stars = _mod.Stars(challenge);
            c.Label(ListX + 20, y, ListW - 120, RowH, challenge.Name, 21, isSelected ? Bg : Text);
            c.Label(ListX + ListW - 100, y, 80, RowH, $"{stars}/{challenge.Objectives.Count}", 19,
                isSelected ? 0x5A5560FFu : stars >= challenge.Objectives.Count && stars > 0 ? Gold : Muted, UiAlign.Right);
        }
        Pager(c, ListX, ListW, _listTop, ListRows, items.Count, step => { _listTop += step; _selected = _listTop; _screen.Invalidate(); });
    }

    /// <summary>Earlier and later rows of a list longer than its column, with where the view is in it.</summary>
    private static void Pager(IUiCanvas c, float x, float w, int top, int rows, int count, Action<int> move)
    {
        if (count <= rows) return;
        var y = Top + rows * (RowH + RowGap) + 6;
        c.Label(x, y, w, 40, $"{top + 1} to {Math.Min(count, top + rows)} of {count}", 17, Faint, UiAlign.Center);
        if (top > 0) c.Button(x, y, 110, 40, "EARLIER", () => move(-rows), TileBottom, TileHover, Text, 16, true, 4);
        if (top + rows < count) c.Button(x + w - 110, y, 110, 40, "MORE", () => move(rows), TileBottom, TileHover, Text, 16, true, 4);
    }

    private void Details(IUiCanvas c, Challenge challenge)
    {
        const float photoH = 270;
        var photo = _ctx.Ui.Courses.Thumbnail(challenge.CourseId);
        if (photo != null) c.Image(DetailX, Top, DetailW, photoH, photo, 0xFFFFFFFFu, 4);
        else c.Panel(DetailX, Top, DetailW, photoH, Strip, 4);
        c.Gradient(DetailX, Top + photoH - 110, DetailW, 110, 0x0A0A14E0u, UiGradient.Up);
        using (c.TextShadow())
        {
            c.Label(DetailX + 24, Top + photoH - 86, DetailW - 48, 28, challenge.CourseName, 19, Muted);
            c.Label(DetailX + 24, Top + photoH - 60, DetailW - 48, 50, challenge.Name, 34, Text, UiAlign.Left, true);
        }

        var y = Top + photoH + 22;
        var limits = new List<string> { challenge.Holes == 1 ? "1 hole" : challenge.Holes + " holes" };
        if (challenge.Shots > 0) limits.Add(challenge.Shots == 1 ? "1 shot" : challenge.Shots + " shots");
        if (challenge.Seconds > 0) limits.Add(challenge.Seconds + " seconds");
        if (limits.Count > 0)
        {
            c.Label(DetailX, y, DetailW, 28, string.Join("   ·   ", limits), 19, Cream);
            y += 38;
        }
        c.Label(DetailX, y, DetailW, 110, challenge.Description, 21, Muted, UiAlign.TopLeft);
        y += 120;

        c.Rect(DetailX, y, DetailW, 1, Line);
        c.Label(DetailX, y + 16, 300, 24, "OBJECTIVES", 15, Faint, UiAlign.Left, true);
        var stars = _mod.Stars(challenge);
        c.Label(DetailX + DetailW - 300, y + 16, 300, 24, stars == 0 ? "NOT PLAYED YET" : $"BEST: {stars} OF {challenge.Objectives.Count}", 15,
            stars > 0 ? Gold : Faint, UiAlign.Right, true);
        y += 50;
        for (var i = 0; i < challenge.Objectives.Count && i < 4; i++)
        {
            var text = challenge.Objectives[i].Length > 0 ? challenge.Objectives[i] : "Objective " + (i + 1);
            c.Label(DetailX, y, DetailW, 42, text, 18, Text, UiAlign.TopLeft);
            y += 42;
        }

        const float buttonH = 72;
        c.Button(DetailX, 940, 320, buttonH, _mod.Starting ? "STARTING" : "PLAY", () => _mod.Play(challenge), Cream, 0xFFFFFFFFu, Bg, 30, true, 4);
    }

    private static void Keycap(IUiCanvas c, float x, float y, string key, string label, Action? onClick)
    {
        var kw = Math.Max(40, 16 + key.Length * 11);
        if (onClick != null) c.Clickable(x - 8, y - 8, kw + 30 + label.Length * 11 + 16, 56, onClick, 0x00000000u, 0x2E323DFFu, 4);
        c.Panel(x, y, kw, 40, 0x8A90A0FFu, 5);
        c.Panel(x + 2, y + 2, kw - 4, 36, Strip, 4);
        c.Label(x, y, kw, 40, key, 17, Text, UiAlign.Center);
        c.Label(x + kw + 14, y, 400, 40, label, 21, Text);
    }

    private void SelectCourse(string courseId)
    {
        if (_course == courseId) return;
        _course = courseId;
        _selected = 0;
        _listTop = 0;
        _screen.Invalidate();
    }

    private void Select(int index)
    {
        if (_selected == index) return;
        _selected = index;
        _screen.Invalidate();
    }

    /// <summary>A click on the selected row plays it; a click on another row selects it first.</summary>
    private void Choose(int index, Challenge challenge)
    {
        if (_selected == index) _mod.Play(challenge);
        else Select(index);
    }
}
