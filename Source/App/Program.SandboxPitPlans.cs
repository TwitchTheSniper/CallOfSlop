using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The ground drill's Survey and Bench modes on this PC (docs/sandbox/TERRAIN-DIGGING.md "Pit plans"; the plans are PitPlans.cs, the server's
/// side GameSandboxPitPlans.cs). Survey stakes a plan: LMB on the first corner, LMB on the far end of its first edge, then (a pad or a pit) LMB
/// on its other side for its width; the depth keys set how deep, the turn keys a pit's benches or a ramp's width, the reload key the shape.
/// The ghost shows what would be staked, with the ground and ore it holds, measured a box a frame on this PC's own ground. Over a staked plan
/// with nothing staked yet, the aim key takes it up and the reload key guards it on or off. Bench cuts a strip across the plan at the
/// crosshair while LMB is held. Text is made again only when what it says changes; nothing allocates otherwise.
/// </summary>
public static partial class Program
{
    private static PitShape _surveyShape = PitShape.Pit;
    private static int _surveyStage; // stakes set: 0, 1 (the first corner), 2 (the first edge)
    private static Vector3 _surveyA, _surveyB;
    private static float _surveyDepth = -1, _surveyBenchH, _surveyBenchW, _surveyRampW;
    private static long _surveyHintKey = -1;
    private static float _benchHard = 1; // (the last strip's hardness: the next waits that many times the rate, as the server does)

    // The ghost's measure: its boxes, a box a frame, kept until the ghost changes.
    private static readonly DigOp[] _surveyBoxes = new DigOp[PitPlanSet.MaxBoxes];
    private static int _surveyBoxN, _surveyBoxAt;
    private static long _surveyMeasureKey = -1;
    private static readonly float[] _surveyVolume = new float[(int)GroundKind.COUNT];
    private static float _surveyOre;
    private static byte _surveyOreMat;
    private static string _surveyHolds = "";

    /// <summary>The survey and bench ghosts off (any frame without the drill, or in another mode).</summary>
    private static void SurveyIdle()
    {
        _surveyStage = 0;
        _surveyHintKey = -1;
        PitPlanRender.GhostOn = PitPlanRender.EdgeOn = PitPlanRender.StripOn = false;
        PitPlanRender.Aimed = 0;
    }

    private static void SurveyDefaults(DiggingTable table)
    {
        if (_surveyDepth < 0)
            (_surveyBenchH, _surveyBenchW, _surveyRampW) = (table.BenchHeight, table.BenchWidth, table.RampWidth);
        _surveyDepth = _surveyShape switch { PitShape.Ramp => 0, PitShape.Pit => table.PitDepth, _ => table.PadDepth };
    }

    /// <summary>The Survey mode's frame.</summary>
    private static void SandboxSurveyInput(Game g, Player me, Vector3 eye, Vector3 dir, bool aimed, in ConstructHit hit, double now)
    {
        var table = DiggingTable.Current;
        if (_surveyDepth < 0)
            SurveyDefaults(table);
        PitPlanRender.Show = true;
        PitPlanRender.StripOn = false;
        var reach = table.SurveyReach * ShellFrames.ScaleOf(me);
        var have = SculptSpot(eye, dir, reach, aimed, in hit, out var at);
        var set = g.Constructs.PitPlans;
        var over = have ? set.At(at) : -1;
        PitPlanRender.Aimed = over >= 0 && _surveyStage == 0 ? set.Plans[over].Id : (ushort)0;
        var why = "";
        var fast = Down(GameAction.Sprint);
        // The keys: shape (or a plan's guard), depth, benches or width, cancel (or take a plan up).
        if (Pressed(GameAction.Reload))
        {
            if (_surveyStage == 0 && over >= 0)
                g.SandboxPitPlanGuard(set.Plans[over].Id);
            else
            {
                _surveyShape = (PitShape)(((int)_surveyShape + 1) % (int)PitShape.COUNT);
                SurveyDefaults(table);
                if (_surveyShape == PitShape.Ramp && _surveyStage > 1)
                    _surveyStage = 1;
            }
        }
        var step = fast ? 2f : 0.5f;
        if (Pressed(GameAction.BuildPlaneUp))
            _surveyDepth = MathF.Max(_surveyShape == PitShape.Ramp ? 0 : 0.5f, _surveyDepth - step);
        if (Pressed(GameAction.BuildPlaneDown))
            _surveyDepth = MathF.Min(PitPlanSet.MaxDepth, _surveyDepth + step);
        if (_surveyShape == PitShape.Pit)
        {
            if (Pressed(GameAction.RotateUp))
                _surveyBenchH = MathF.Min(16, _surveyBenchH + step);
            if (Pressed(GameAction.RotateDown))
                _surveyBenchH = MathF.Max(0.5f, _surveyBenchH - step);
            if (Pressed(GameAction.RotateRight))
                _surveyBenchW = MathF.Min(16, _surveyBenchW + step);
            if (Pressed(GameAction.RotateLeft))
                _surveyBenchW = MathF.Max(0.5f, _surveyBenchW - step);
        }
        else if (_surveyShape == PitShape.Ramp)
        {
            if (Pressed(GameAction.RotateUp))
                _surveyRampW = MathF.Min(GroundShape.BenchMaxRadius * 2, _surveyRampW + (fast ? 4 : 1));
            if (Pressed(GameAction.RotateDown))
                _surveyRampW = MathF.Max(PitPlanSet.MinSide, _surveyRampW - (fast ? 4 : 1));
        }
        if (Pressed(GameAction.Aim))
        {
            if (_surveyStage > 0)
                _surveyStage = 0;
            else if (over >= 0)
                g.SandboxPitPlanRemove(set.Plans[over].Id);
        }
        var aim = have ? at : eye + dir * reach;
        // The ghost: what LMB would stake now.
        PitPlanRender.GhostOn = PitPlanRender.EdgeOn = false;
        string? refusal = null;
        if (_surveyStage == 1 && _surveyShape != PitShape.Ramp)
        {
            (PitPlanRender.EdgeOn, PitPlanRender.EdgeA, PitPlanRender.EdgeB) = (true, _surveyA, aim);
            var len = Vector3.Distance(_surveyA, aim);
            if (len > PitPlanSet.MaxSide)
                refusal = $"too long: a plan is at most {PitPlanSet.MaxSide:0} m a side";
        }
        else if (_surveyStage >= 1)
        {
            var (b, c) = _surveyStage == 1 ? (aim, aim) : (_surveyB, aim);
            refusal = PitPlanSet.Make(_surveyShape, _surveyA, b, c, _surveyDepth, _surveyBenchH, _surveyBenchW, _surveyRampW, out var ghost);
            if (ghost.Length > 0 && ghost.Width > 0)
                (PitPlanRender.GhostOn, PitPlanRender.GhostOk, PitPlanRender.Ghost) = (true, refusal == null, ghost);
            if (refusal == null)
                SurveyMeasure(in ghost);
        }
        if (Pressed(GameAction.Fire) && !_swallowClick)
        {
            if (!have)
                why = $"Aim at the ground within {reach:0} m";
            else if (_surveyStage == 0)
                (_surveyA, _surveyStage) = (at, 1);
            else if (_surveyStage == 1 && _surveyShape != PitShape.Ramp)
            {
                if (refusal != null)
                    why = refusal;
                else if (Vector3.Distance(_surveyA, at) < PitPlanSet.MinSide)
                    why = "too short: stake the far end at least a metre away";
                else
                    (_surveyB, _surveyStage) = (at, 2);
            }
            else if (refusal != null)
                why = refusal;
            else
            {
                var (b, c) = _surveyStage == 1 ? (at, at) : (_surveyB, at);
                g.SandboxPitPlanAdd(_surveyShape, _surveyA, b, c, _surveyDepth, _surveyBenchH, _surveyBenchW, _surveyRampW);
                _surveyStage = 0;
            }
        }
        if (why.Length > 0)
            g.SandboxLookText = why;
        // The HUD line, made again only when what it says moves.
        var key = (long)_surveyShape | (long)_surveyStage << 3 | (long)MathF.Round(_surveyDepth * 2) << 6 | (long)MathF.Round(_surveyBenchH * 2) << 14 | (long)MathF.Round(_surveyBenchW * 2) << 22 | (long)MathF.Round(_surveyRampW) << 30;
        key = key * 31 + PitPlanRender.Aimed;
        key = key * 31 + (_surveyStage >= 1 && refusal == null ? _surveyHolds.GetHashCode() : refusal?.GetHashCode() ?? 0);
        key = key * 31 + (over >= 0 ? set.Plans[over].Guard ? 1 : 2 : 0) + (over >= 0 ? set.Version * 7 : 0);
        if (key == _surveyHintKey && g.SandboxSculptHint.Length > 0)
            return;
        _surveyHintKey = key;
        var shape = _surveyShape switch { PitShape.Ramp => "Ramp", PitShape.Pit => "Stepped pit", _ => "Pad" };
        var sizes = _surveyShape switch
        {
            PitShape.Ramp => $"{_surveyDepth:0.0} m down at its far end, {_surveyRampW:0} m wide ({SandboxKeys.PlaneUp}/{SandboxKeys.PlaneDown}: depth, {SandboxKeys.TurnUp}/{SandboxKeys.TurnDown}: width)",
            PitShape.Pit => $"{_surveyDepth:0.0} m deep, benches {_surveyBenchH:0.#} m tall and {_surveyBenchW:0.#} m wide ({SandboxKeys.PlaneUp}/{SandboxKeys.PlaneDown}: depth, {SandboxKeys.TurnUp}/{SandboxKeys.TurnDown}: bench height, {SandboxKeys.TurnLeft}/{SandboxKeys.TurnRight}: bench width)",
            _ => $"floor {_surveyDepth:0.0} m under the first stake ({SandboxKeys.PlaneUp}/{SandboxKeys.PlaneDown}: depth)",
        };
        var next = _surveyStage switch
        {
            0 => $"{SandboxKeys.Fire}: the first corner",
            1 when _surveyShape == PitShape.Ramp => $"{SandboxKeys.Fire}: the far end, {SandboxKeys.Aim}: cancel",
            1 => $"{SandboxKeys.Fire}: the far end of the first side, {SandboxKeys.Aim}: cancel",
            _ => $"{SandboxKeys.Fire}: its width, {SandboxKeys.Aim}: cancel",
        };
        var holds = _surveyStage >= 1 && refusal == null && _surveyHolds.Length > 0 ? $"; holds {_surveyHolds}" : refusal != null && _surveyStage >= 1 ? $"; {refusal}" : "";
        var onPlan = over >= 0 && _surveyStage == 0
            ? $"; {set.Plans[over].Name}: {set.Plans[over].Describe()}, {set.Plans[over].Progress()}, guard {(set.Plans[over].Guard ? "on" : "off")} ({SandboxKeys.Reload}: guard, {SandboxKeys.Aim}: take it up)"
            : "";
        g.SandboxSculptHint = $"Survey: {shape}, {sizes}. {next}{(over >= 0 && _surveyStage == 0 ? "" : $", {SandboxKeys.Reload}: shape")}{holds}{onPlan}";
    }

    /// <summary>The ghost's measure, a box a frame on this PC's own ground: the ground and ore over its design.</summary>
    private static void SurveyMeasure(in PitPlan ghost)
    {
        var key = HashCode.Combine((int)ghost.Shape, (int)MathF.Round(ghost.Length), (int)MathF.Round(ghost.Width), (int)MathF.Round(ghost.Floor * 2), (int)MathF.Round(ghost.FloorEnd * 2), (int)MathF.Round(ghost.BenchHeight * 2), (int)MathF.Round(ghost.BenchWidth * 2));
        key = HashCode.Combine(key, (int)MathF.Round(ghost.Origin.X), (int)MathF.Round(ghost.Origin.Z), (int)MathF.Round(ghost.AxisX.X * 20), (int)MathF.Round(ghost.AxisX.Z * 20));
        if (key != _surveyMeasureKey)
        {
            _surveyMeasureKey = key;
            _surveyBoxN = PitPlanSet.Boxes(in ghost, _surveyBoxes);
            _surveyBoxAt = 0;
            Array.Clear(_surveyVolume);
            (_surveyOre, _surveyOreMat) = (0, 0);
            _surveyHolds = "";
        }
        if (_surveyBoxAt >= _surveyBoxN || Game.DigGround is not { } ground)
            return;
        var table = DiggingTable.Current;
        Span<float> volume = stackalloc float[(int)GroundKind.COUNT];
        ref readonly var box = ref _surveyBoxes[_surveyBoxAt++];
        var total = ground.Measure(in box, table.Ground, table.StoneDepth, volume);
        var share = 0f;
        if (total > 0 && World.Map.Resources is { } field)
        {
            var floor = PitPlan.HeightOf(box.At);
            if (field.OreCutBox(box.At, PitPlan.AtHeight(box.To, floor), box.Radius, PitPlan.HeightOf(box.To) - floor, out var ore) && (_surveyOreMat == 0 || _surveyOreMat == ore.Material))
                (_surveyOreMat, _surveyOre, share) = (ore.Material, _surveyOre + ore.UnitsIn(total), ore.Share);
        }
        for (var k = 0; k < volume.Length; k++)
            _surveyVolume[k] += volume[k] * (1 - share);
        if (_surveyBoxAt < _surveyBoxN)
            return;
        var sum = 0f;
        foreach (var v in _surveyVolume)
            sum += v;
        var ores = _surveyOreMat != 0 && _surveyOre >= 1 ? $", {_surveyOre:N0} {RecyclingTable.Current.NameOf(_surveyOreMat)}" : "";
        _surveyHolds = sum < 0.5f && _surveyOre < 1 ? "nothing to dig" : $"about {sum:N0} m3: dirt {_surveyVolume[(int)GroundKind.Dirt]:N0}, stone {_surveyVolume[(int)GroundKind.Stone]:N0}, sand {_surveyVolume[(int)GroundKind.Sand]:N0}{ores}";
    }

    /// <summary>The Bench mode's frame: LMB held cuts a strip across the plan at the crosshair, one every <see cref="DiggingTable.BenchSeconds"/>.</summary>
    private static void SandboxBenchInput(Game g, Player me, Vector3 eye, Vector3 dir, bool aimed, in ConstructHit hit, double now)
    {
        var table = DiggingTable.Current;
        PitPlanRender.Show = true;
        PitPlanRender.GhostOn = PitPlanRender.EdgeOn = false;
        var have = SculptSpot(eye, dir, table.Reach * ShellFrames.ScaleOf(me), aimed, in hit, out var at);
        var set = g.Constructs.PitPlans;
        var over = have ? set.At(at) : -1;
        PitPlanRender.Aimed = over >= 0 ? set.Plans[over].Id : (ushort)0;
        string? why = null;
        PitPlanRender.StripOn = false;
        if (over >= 0)
        {
            why = PitPlanSet.BenchStrip(in set.Plans[over], at, table.BenchStrip, table.BenchLayer, out var strip);
            if (why == null)
                (PitPlanRender.StripOn, PitPlanRender.Strip) = (true, strip);
        }
        var lmb = Down(GameAction.Fire) && !_swallowClick;
        var up = have ? PitPlan.UpAt(at) : PitPlan.UpAt(eye);
        if (_sculpt.Step(lmb, false, have && over >= 0 && why == null, at, 0, table.BenchSeconds * _benchHard, now, up, out _))
        {
            _benchHard = PitPlanRender.StripOn ? g.BenchHardness(in PitPlanRender.Strip) : 1; // (hard rock: the next strip waits as the server's does)
            g.SandboxPitBench(at);
        }
        else if (!lmb)
            _benchHard = 1;
        else if (lmb && (!have || over < 0))
            g.SandboxLookText = have ? "Aim inside a pit plan (Survey mode stakes one)" : "Aim at bare ground in reach";
        else if (lmb && why != null)
            g.SandboxLookText = why;
        var key = (long)(over >= 0 ? set.Plans[over].Id : 0) * 31 + (why?.GetHashCode() ?? 1) + (over >= 0 ? (long)set.Version * 131 : 0);
        var inv = g.SandboxInventory(me.Id);
        key = key * 31 + inv.Materials[Game.MaterialOf(GroundKind.Dirt)] * 7 + inv.Materials[Game.MaterialOf(GroundKind.Stone)] * 13 + inv.Materials[Game.MaterialOf(GroundKind.Sand)];
        if (over >= 0)
            key = key * 31 + (long)MathF.Round(set.Plans[over].Left);
        if (key == _surveyHintKey && g.SandboxSculptHint.Length > 0)
            return;
        _surveyHintKey = key;
        var carry = $"carrying dirt {inv.Materials[Game.MaterialOf(GroundKind.Dirt)]}, stone {inv.Materials[Game.MaterialOf(GroundKind.Stone)]}, sand {inv.Materials[Game.MaterialOf(GroundKind.Sand)]}";
        g.SandboxSculptHint = over < 0
            ? $"Bench: aim inside a pit plan (Survey mode stakes one), {SandboxKeys.Fire} held cuts a strip across it, {carry}"
            : $"Bench: {SandboxKeys.Fire} held cuts a {table.BenchStrip:0.#} m strip across {set.Plans[over].Name} ({set.Plans[over].Progress()}){(why != null ? $": {why}" : "")}, {carry}";
    }
}
