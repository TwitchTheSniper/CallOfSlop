using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The build aids' icons (Mirror, Line, Replace, Gantry, Select, Blueprint) at the right of the Inventory's header row, beside the game
/// speed (Sean, 2026-11-30: they were a row of boxes over the hotbar on the HUD). Filled amber: in use; lit: its station is on here (or
/// creative, where every aid is free); dim: no station near, or it is off. Hover one for its name, its key and why it is off.
/// </summary>
public sealed partial class Ui
{
    private const int AidCount = (int)BuildAid.COUNT - 1;
    private readonly string[] _aidTip = new string[(int)BuildAid.COUNT];
    private int _aidTipStamp = int.MinValue;

    private static readonly string[] AidNeeds = MakeAidLines("No {0} near: build one to use it.");
    private static readonly string[] AidOff = MakeAidLines("Its {0} is out of range, unpowered or switched off.");

    private static string[] MakeAidLines(string format)
    {
        var a = new string[(int)BuildAid.COUNT];
        for (var i = 1; i < a.Length; i++)
            a[i] = string.Format(format, BuildAids.Station((BuildAid)i));
        return a;
    }

    /// <summary>Does the header row show the aids? While any station is near, or in creative (all free); never seated.</summary>
    private static bool SbAidsShown(Game game, Player me)
    {
        if (game.SandboxHands.Hand(me.Id).Seated)
            return false;
        if (BuildAids.Free(game.SandboxInfiniteParts))
            return true;
        var v = game.SandboxAids(me.Id);
        for (var a = 1; a < (int)BuildAid.COUNT; a++)
            if (v.State[a] != BeaconState.None)
                return true;
        return false;
    }

    private float SbAidsWidth() => AidCount * ImGui.GetFrameHeight() + (AidCount - 1) * 3 * _scale;

    private static string AidKey(BuildAid a) => a switch
    {
        BuildAid.Mirror => SandboxKeys.BuildMirror,
        BuildAid.Line => SandboxKeys.BuildLine,
        BuildAid.Replace => SandboxKeys.BuildReplace,
        BuildAid.Gantry => SandboxKeys.BuildGantry,
        BuildAid.Select => SandboxKeys.SelTool,
        BuildAid.Blueprint => SandboxKeys.SelSave,
        _ => "",
    };

    /// <summary>The aids' icons from the cursor, on one line.</summary>
    private void SbDrawAids(Game game, Player me)
    {
        if (_aidTipStamp != SandboxKeys.Stamp)
        {
            _aidTipStamp = SandboxKeys.Stamp;
            for (var a = 1; a < (int)BuildAid.COUNT; a++)
                _aidTip[a] = AidKey((BuildAid)a) is { Length: > 0 } k ? $"{BuildAids.Name((BuildAid)a)} [{k}]" : BuildAids.Name((BuildAid)a);
        }
        var v = game.SandboxAids(me.Id);
        var cell = ImGui.GetFrameHeight();
        var dl = ImGui.GetWindowDrawList();
        for (var a = 1; a < (int)BuildAid.COUNT; a++)
        {
            var aid = (BuildAid)a;
            if (a > 1)
                ImGui.SameLine(0, 3 * _scale);
            var p0 = ImGui.GetCursorScreenPos();
            ImGui.PushID(a);
            ImGui.InvisibleButton("##aid"u8, new float2(cell, cell));
            ImGui.PopID();
            var hot = ImGui.IsItemHovered();
            var live = game.SandboxAidLive(aid);
            var used = live && Program.BuildAidUsed(game, aid);
            var p1 = p0 + new float2(cell, cell);
            var fill = used ? ThAmber : hot ? ThSurfaceHot : ThSurface;
            var edge = used ? ThAmber : live ? ThCyanDim : v.State[a] == BeaconState.None ? ThLine : ThBad with { W = 0.7f };
            dl.AddRectFilled(p0, p1, ImGui.GetColorU32(fill), 2 * _scale);
            dl.AddRect(p0, p1, ImGui.GetColorU32(edge), 2 * _scale, ImDrawFlags.None, MathF.Max(1f, MathF.Round(_scale)));
            var letter = BuildAids.Letter(aid);
            var tw = ImGui.CalcTextSize(letter);
            dl.AddText(p0 + (new float2(cell, cell) - tw) * 0.5f, ImGui.GetColorU32(used ? ThAmberInk : live ? ThText : ThDisabled), letter);
            if (hot)
            {
                ImGui.BeginTooltip();
                ImGui.Text(_aidTip[a]);
                if (used)
                    ImGui.TextColored(ThAmber, "In use"u8);
                else if (live)
                    ImGui.TextColored(ThDim, "Ready"u8);
                else
                    ImGuiSafe.TextColored(ThDim, v.State[a] == BeaconState.None ? AidNeeds[a] : AidOff[a]);
                ImGui.EndTooltip();
            }
        }
    }

    /// <summary>The header row's right end: the aids' icons, then the game speed (creative, on the host), pushed to the row's end.</summary>
    private void SbDrawHeaderRight(Game game, Player me)
    {
        var aids = SbAidsShown(game, me);
        var speed = SbSpeedShown(game);
        if (!aids && !speed)
            return;
        var gap = 16 * _scale;
        var w = (aids ? SbAidsWidth() : 0) + (aids && speed ? gap : 0) + (speed ? SbSpeedWidth() : 0);
        ImGui.SameLine();
        var room = ImGui.GetContentRegionAvail().X - w;
        if (room > 0)
            ImGui.SetCursorPosX(ImGui.GetCursorPosX() + room); // (to the row's right end)
        if (aids)
            SbDrawAids(game, me);
        if (speed)
        {
            if (aids)
                ImGui.SameLine(0, gap);
            SbDrawSpeed(game);
        }
    }
}
