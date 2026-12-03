using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's Section view (underground brief K6, Sean 2026-12-02; design page "Finding and following ore"): on an Extraction
/// line's drill-in, two core holes picked from the world's core logs near the console (<see cref="CoreLogSet"/>, made by drill rigs with a
/// Core Crown) and the ground between them drawn as a vertical slice, to scale: the ground's top as it was found, each hole down its own line
/// in bands (cover brown, stone grey and darker where its rock layer is harder, ore in its material's colour, brighter by grade), other
/// holes within <see cref="SectionNear"/> m of the slice drawn thinner, and between neighbouring holes a faint band joining runs of the same
/// ore: what the cores suggest, not what is known. The body is only as well known as it has been drilled. Hovering a hole gives its log and
/// the sample under the cursor. The slice's ground line is worked out once a pick (the ground's height costs); a frame draws what it holds.
/// </summary>
public sealed partial class Ui
{
    /// <summary>How near the slice's line another core hole must be to be drawn in it (m, across).</summary>
    public const float SectionNear = 25f;

    private bool _plSection;
    private ushort _plSecA, _plSecB;
    private readonly List<CoreLog> _plSecLogs = new(CoreLogSet.Max + 1); // near the console, by id
    private readonly List<(CoreLog Log, float X)> _plSecShown = new(CoreLogSet.Max + 1); // in the slice, by x
    private readonly Dictionary<ushort, (int Version, string Text)> _plSecText = new(CoreLogSet.Max + 1);
    private readonly Vector2[] _plSecGround = new Vector2[64]; // the ground's top along the slice (x, y in m)
    private (ushort A, ushort B, int VA, int VB) _plSecKey;
    private Vector3 _plSecUp, _plSecAlong;
    private float _plSecLength;

    private void PlannerSectionReset()
    {
        _plSection = false;
        _plSecKey = default;
    }

    /// <summary>The window tool: the open planner shows line <paramref name="line"/>'s drill-in, in its Section view.</summary>
    public void PlannerShowSection(ConstructWorld world, Construct c, int line)
    {
        var v = PlannerConsoleRows.Of(world, c, PlannerPart, 0);
        PlannerTab = 0;
        PlannerOpenDetail(c, v, line);
        _plSection = true;
    }

    private string SectionText(CoreLog l)
    {
        if (_plSecText.TryGetValue(l.Id, out var t) && t.Version == l.Version)
            return t.Text;
        var s = l.Describe();
        _plSecText[l.Id] = (l.Version, s);
        return s;
    }

    /// <summary>The Section view, in place of the line's machines.</summary>
    private void PlannerSection(ConstructWorld world, Construct c)
    {
        var set = world.CoreLogs;
        var at = ConstructRender.PartCentre(c, PlannerPart);
        _plSecLogs.Clear();
        foreach (var l in set.Logs)
            if (Vector3.DistanceSquared(l.Collar, at) <= PlannerConsoleRows.PlanReach * PlannerConsoleRows.PlanReach && l.Count > 0)
                _plSecLogs.Add(l);
        if (_plSecLogs.Count < 2)
        {
            ImGuiSafe.TextColoredWrapped(ThDim, _plSecLogs.Count == 0
                ? $"No core holes within {PlannerConsoleRows.PlanReach:0} m. Bore with a Core Crown on a drill rig: it bores on through any ore to its rods' reach and keeps what it passed through. Two holes make a section."
                : $"One core hole within {PlannerConsoleRows.PlanReach:0} m ({SectionText(_plSecLogs[0])}). Bore another with a Core Crown to see the ground between them.");
            return;
        }
        // The picks: the first two holes until the player picks.
        if (set.Get(_plSecA) is not { } a || !_plSecLogs.Contains(a))
            _plSecA = _plSecLogs[0].Id;
        if (set.Get(_plSecB) is not { } b || !_plSecLogs.Contains(b) || _plSecB == _plSecA)
            _plSecB = _plSecLogs[_plSecLogs[0].Id == _plSecA ? 1 : 0].Id;
        a = set.Get(_plSecA)!;
        b = set.Get(_plSecB)!;
        ImGui.AlignTextToFramePadding();
        ImGui.TextColored(ThDim, "From"u8);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(260 * _scale);
        SectionPick("##plsa", ref _plSecA, a, _plSecB);
        ImGui.SameLine();
        ImGui.TextColored(ThDim, "to"u8);
        ImGui.SameLine();
        ImGui.SetNextItemWidth(260 * _scale);
        SectionPick("##plsb", ref _plSecB, b, _plSecA);
        a = set.Get(_plSecA)!;
        b = set.Get(_plSecB)!;
        if (world.Resources is not { } field)
            return;
        var key = (a.Id, b.Id, a.Version, b.Version);
        if (key != _plSecKey)
        {
            _plSecKey = key;
            SectionFrame(field, a, b);
        }
        if (_plSecLength < 1)
        {
            ImGuiSafe.TextColoredWrapped(ThDim, $"{a.Name} and {b.Name} are less than a metre apart: pick two holes further apart.");
            return;
        }
        // The holes in the slice: the two picked, and any near its line between them.
        _plSecShown.Clear();
        foreach (var l in _plSecLogs)
        {
            var rel = l.Collar - a.Collar;
            var x = Vector3.Dot(rel, _plSecAlong);
            var across = rel - _plSecAlong * x - _plSecUp * Vector3.Dot(rel, _plSecUp);
            if (l == a || l == b || x > -SectionNear && x < _plSecLength + SectionNear && across.LengthSquared() < SectionNear * SectionNear)
                _plSecShown.Add((l, x));
        }
        _plSecShown.Sort(static (p, q) => p.X.CompareTo(q.X));
        ImGuiSafe.TextColored(ThDim, $"{_plSecLength:0} m between {a.Name} and {b.Name}; {_plSecShown.Count} holes in the slice (within {SectionNear:0} m of its line). Faint bands join the same ore in neighbouring holes: a guess, until it is drilled.");
        SectionLegend();
        SectionDraw(a);
    }

    /// <summary>A swatch and name for each ore the holes in the slice met, and the cover and stone.</summary>
    private void SectionLegend()
    {
        Span<bool> seen = stackalloc bool[256];
        foreach (var (l, _) in _plSecShown)
            for (var i = 0; i < l.Count; i++)
                seen[l.Material[i]] = true;
        var dl = ImGui.GetWindowDrawList();
        var h = ImGui.GetTextLineHeight();
        void Swatch(ImColor8 col)
        {
            var p = ImGui.GetCursorScreenPos();
            dl.AddRectFilled(new float2(p.X, p.Y + h * 0.2f), new float2(p.X + h * 0.6f, p.Y + h * 0.8f), col);
            ImGui.Dummy(new float2(h * 0.6f, h));
            ImGui.SameLine(0, 4 * _scale);
        }
        Swatch(new ImColor8(115, 84, 54, 255));
        ImGui.TextColored(ThDim, "cover"u8);
        ImGui.SameLine();
        Swatch(new ImColor8(158, 158, 158, 255));
        ImGui.TextColored(ThDim, "stone (darker: harder)"u8);
        var tbl = RecyclingTable.Current;
        for (var m = 1; m < 256; m++)
        {
            if (!seen[m])
                continue;
            ImGui.SameLine();
            var c = tbl.ColourOf((byte)m);
            Swatch(new ImColor8((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), 255));
            ImGuiSafe.TextColored(ThDim, tbl.NameOf((byte)m));
        }
    }

    private void SectionPick(string id, ref ushort pick, CoreLog now, ushort other)
    {
        if (!ImGui.BeginCombo(id, now.Name, ImGuiComboFlags.None))
            return;
        foreach (var l in _plSecLogs)
            if (l.Id != other && ImGui.Selectable(SectionText(l), l.Id == pick))
                pick = l.Id;
        ImGui.EndCombo();
    }

    /// <summary>The slice's frame (up, along) and its ground line, from hole a to hole b (and as far again as <see cref="SectionNear"/> each side).</summary>
    private void SectionFrame(ResourceField field, CoreLog a, CoreLog b)
    {
        var mid = (a.Collar + b.Collar) * 0.5f;
        var planet = field.Planet;
        _plSecUp = planet != null ? Vector3.Normalize(mid - planet.Center) : Vector3.UnitY;
        var d = b.Collar - a.Collar;
        d -= _plSecUp * Vector3.Dot(d, _plSecUp);
        _plSecLength = d.Length();
        _plSecAlong = _plSecLength > 1e-3f ? d / _plSecLength : Vector3.UnitX;
        var n = _plSecGround.Length;
        for (var k = 0; k < n; k++)
        {
            var x = -SectionNear + (_plSecLength + 2 * SectionNear) * k / (n - 1);
            var p = a.Collar + _plSecAlong * x;
            Vector3 top;
            if (planet != null)
            {
                var dir = Vector3.Normalize(p - planet.Center);
                top = planet.Center + dir * (float)(planet.Radius + planet.HeightAt(dir.X, dir.Y, dir.Z));
            }
            else
                top = p with { Y = field.Terrain is { } tr ? DrillShaft.Surface(tr, p.X, p.Z) : field.Ground(p.X, p.Z) };
            var rel = top - a.Collar;
            _plSecGround[k] = new Vector2(Vector3.Dot(rel, _plSecAlong), Vector3.Dot(rel, _plSecUp));
        }
    }

    private static ImColor8 SampleColour(CoreLog l, int i, float alpha)
    {
        Vector3 c;
        if (l.Material[i] != 0)
        {
            var g = l.Grade[i] / 255f;
            c = Vector3.Lerp(RecyclingTable.Current.ColourOf(l.Material[i]) * 0.55f, Vector3.Min(RecyclingTable.Current.ColourOf(l.Material[i]) * 1.4f, Vector3.One), Math.Clamp(g * 1.5f, 0, 1));
        }
        else if (l.Hard[i] == 0)
            c = new Vector3(0.45f, 0.33f, 0.21f); // (the cover)
        else
            c = new Vector3(Math.Clamp(0.62f - (l.Hard[i] / 32f - 1) * 0.12f, 0.25f, 0.75f)); // (stone: darker where its layer is harder)
        return new ImColor8((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), (byte)(alpha * 255));
    }

    private void SectionDraw(CoreLog a)
    {
        var size = ImGui.GetContentRegionAvail();
        if (size.X < 60 || size.Y < 60)
            return;
        var o = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##plsection"u8, size);
        var hot = ImGui.IsItemHovered();
        var dl = ImGui.GetWindowDrawList();
        dl.AddRectFilled(o, o + size, Col8(ThWell));
        // The bounds: the ground line and every hole's foot.
        float lo = float.MaxValue, hi = float.MinValue, left = -SectionNear * 0.5f, right = _plSecLength + SectionNear * 0.5f;
        foreach (var g in _plSecGround)
            hi = MathF.Max(hi, g.Y);
        foreach (var (l, x) in _plSecShown)
        {
            var foot = l.Collar + l.Down * l.Depth - a.Collar;
            lo = MathF.Min(lo, Vector3.Dot(foot, _plSecUp));
            hi = MathF.Max(hi, Vector3.Dot(l.Collar - a.Collar, _plSecUp));
            left = MathF.Min(left, x - 4);
            right = MathF.Max(right, x + 4);
        }
        lo -= 4;
        hi += 4;
        var pad = 36 * _scale;
        var s = MathF.Min((size.X - 2 * pad) / (right - left), (size.Y - 2 * pad) / (hi - lo)); // (to scale: one metre the same both ways)
        var ox = o.X + pad + ((size.X - 2 * pad) - (right - left) * s) * 0.5f;
        var oy = o.Y + pad;
        float2 P(float x, float y) => new(ox + (x - left) * s, oy + (hi - y) * s);
        float Elev(CoreLog l, float depth) => Vector3.Dot(l.Collar + l.Down * depth - a.Collar, _plSecUp);
        float2 At(CoreLog l, float depth)
        {
            var rel = l.Collar + l.Down * depth - a.Collar;
            return P(Vector3.Dot(rel, _plSecAlong), Vector3.Dot(rel, _plSecUp));
        }
        // Depth lines every 10, 20 or 50 m from the first hole's collar.
        var step = hi - lo > 300 ? 50f : hi - lo > 120 ? 20f : 10f;
        for (var y = MathF.Ceiling(lo / step) * step; y <= hi; y += step)
        {
            var p = P(left, y);
            dl.AddLine(new float2(o.X + pad * 0.9f, p.Y), new float2(o.X + size.X - pad * 0.5f, p.Y), Col8(ThLine with { W = 0.35f }), 1);
            dl.AddText(new float2(o.X + 4 * _scale, p.Y - ImGui.GetTextLineHeight() * 0.5f), Col8(ThDim), y == 0 ? "0 m" : $"{y:0}");
        }
        // The ground's top as it was found.
        for (var k = 1; k < _plSecGround.Length; k++)
        {
            var (g0, g1) = (_plSecGround[k - 1], _plSecGround[k]);
            if (g1.X < left || g0.X > right)
                continue;
            dl.AddLine(P(g0.X, g0.Y), P(g1.X, g1.Y), Col8(ThText with { W = 0.7f }), 2 * _scale);
        }
        // Between neighbouring holes: the same ore joined, faintly.
        Span<(byte Material, float From, float To, float Grade)> r0 = stackalloc (byte, float, float, float)[16];
        Span<(byte Material, float From, float To, float Grade)> r1 = stackalloc (byte, float, float, float)[16];
        for (var k = 1; k < _plSecShown.Count; k++)
        {
            var (l0, l1) = (_plSecShown[k - 1].Log, _plSecShown[k].Log);
            var n0 = l0.Runs(r0);
            var n1 = l1.Runs(r1);
            // (each run joins the run of its ore in the next hole whose middle lies nearest in height, if they overlap or the gap is no
            // more than the thicker run: no band across another body)
            for (var i = 0; i < n0; i++)
            {
                float top0 = Elev(l0, r0[i].From), bot0 = Elev(l0, r0[i].To), pick = float.MaxValue;
                var jBest = -1;
                for (var j = 0; j < n1; j++)
                {
                    if (r0[i].Material != r1[j].Material)
                        continue;
                    float top1 = Elev(l1, r1[j].From), bot1 = Elev(l1, r1[j].To);
                    var gap = MathF.Max(bot1 - top0, bot0 - top1);
                    var off = MathF.Abs((top0 + bot0) - (top1 + bot1)) * 0.5f;
                    if (gap <= MathF.Max(top0 - bot0, top1 - bot1) && off < pick)
                        (pick, jBest) = (off, j);
                }
                if (jBest < 0)
                    continue;
                var c = RecyclingTable.Current.ColourOf(r0[i].Material);
                dl.AddQuadFilled(At(l0, r0[i].From), At(l1, r1[jBest].From), At(l1, r1[jBest].To), At(l0, r0[i].To), new ImColor8((byte)(c.X * 255), (byte)(c.Y * 255), (byte)(c.Z * 255), 50));
            }
        }
        // The holes, sample by sample; the picked two thicker, with their names.
        var mouse = ImGui.GetMousePos();
        CoreLog? over = null;
        var overAt = 0f;
        var best = 8 * _scale;
        foreach (var (l, _) in _plSecShown)
        {
            var main = l.Id == _plSecA || l.Id == _plSecB;
            var w = (main ? 9 : 5) * _scale;
            for (var i = 0; i < l.Count; i++)
                dl.AddLine(At(l, i * CoreLogSet.Step), At(l, (i + 1) * CoreLogSet.Step), SampleColour(l, i, main ? 1 : 0.8f), w);
            var top = At(l, 0);
            dl.AddText(new float2(top.X - 14 * _scale, top.Y - ImGui.GetTextLineHeight() - 2), Col8(main ? ThText : ThDim), l.Name);
            if (!hot)
                continue;
            // Hovered: the nearest hole to the cursor, and how far down it the cursor is.
            var foot = At(l, l.Depth);
            var seg = new Vector2(foot.X - top.X, foot.Y - top.Y);
            var len2 = MathF.Max(seg.LengthSquared(), 1e-3f);
            var t = Math.Clamp(((mouse.X - top.X) * seg.X + (mouse.Y - top.Y) * seg.Y) / len2, 0, 1);
            var dist = Vector2.Distance(new Vector2(mouse.X, mouse.Y), new Vector2(top.X + seg.X * t, top.Y + seg.Y * t));
            if (dist < best)
                (best, over, overAt) = (dist, l, t * l.Depth);
        }
        if (over != null)
        {
            var i = Math.Clamp((int)(overAt / CoreLogSet.Step), 0, over.Count - 1);
            var here = over.Material[i] != 0 ? $"{RecyclingTable.Current.NameOf(over.Material[i])}, grade {over.Grade[i] / 255f:0.00}"
                : over.Hard[i] == 0 ? "cover" : $"stone, {over.Hard[i] / 32f:0.0} times as hard";
            ImGuiSafe.SetTooltip($"{SectionText(over)}\nAt {CoreLog.DepthOf(i):0.#} m down: {here}");
        }
    }
}
