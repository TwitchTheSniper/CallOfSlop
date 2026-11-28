using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The helm's room lights list (Karl, 2026-11-28: room lights worked from the wall switch, the helm and logic wires alike): at a ship
/// design's helm or command seat the seat's lights key opens it, a row a room with its light switch's state, and a click flips that
/// room's switch as F on it would (<see cref="CActKind.Use"/>: the server lets the helm reach it, ConstructEdits.Use). All on and all off
/// flip every switch that differs. It holds the mouse while open and closes on Esc, the key again, a local reset, and when the player
/// leaves the seat (Program.SandboxRoomLights.cs). The labels are made when the body's switches change, not each frame.
/// </summary>
public sealed partial class Ui
{
    public bool RoomLightsOpen { get; private set; }
    public ushort RoomLightsBody { get; private set; }
    private readonly List<int> _rlParts = new(DesignParts.MaxLightGroups);
    private string[] _rlNames = [], _rlOn = [], _rlOff = [];
    private int _rlStamp = int.MinValue;
    private ushort _rlFor;

    public void OpenRoomLights(ushort body) => (RoomLightsBody, RoomLightsOpen) = (body, true);

    public void CloseRoomLights() => RoomLightsOpen = false;

    /// <summary>The list (between NewFrame and Render). True while it stays open.</summary>
    public bool DrawRoomLights(Game game, Construct c)
    {
        if (!RoomLightsOpen)
            return false;
        if (_rlStamp != c.StructStamp || _rlFor != c.Id)
        {
            (_rlStamp, _rlFor) = (c.StructStamp, c.Id);
            DesignLightSwitches.List(c, _rlParts);
            _rlNames = new string[_rlParts.Count];
            _rlOn = new string[_rlParts.Count];
            _rlOff = new string[_rlParts.Count];
            for (var k = 0; k < _rlParts.Count; k++)
            {
                _rlNames[k] = DesignParts.SwitchRoom(c.DefOf(_rlParts[k]));
                (_rlOn[k], _rlOff[k]) = ($"ON###rl{k}", $"OFF###rl{k}");
            }
        }
        var open = true;
        var vp = ImGui.GetMainViewport();
        var w = MathF.Min(360 * _scale, vp.WorkSize.X * 0.9f);
        var h = MathF.Min((70 + 17 * _rlParts.Count) * _scale, vp.WorkSize.Y - 260 * _scale);
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + 24 * _scale, vp.WorkPos.Y + 60 * _scale), ImGuiCond.Appearing); // (top left: the seat controls stand bottom right, the vitals bottom left)
        ImGui.SetNextWindowSize(new float2(w, h), ImGuiCond.Appearing);
        ImGui.SetNextWindowBgAlpha(0.95f);
        if (ImGui.Begin("Room lights###roomlights"u8, ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
        {
            var all = 0;
            if (ImGui.Button("All on"u8))
                all = 1;
            ImGui.SameLine();
            if (ImGui.Button("All off"u8))
                all = 2;
            ImGui.Separator();
            var bw = 64 * _scale;
            for (var k = 0; k < _rlParts.Count; k++)
            {
                var sw = _rlParts[k];
                if ((uint)sw >= (uint)c.PartCount)
                    continue;
                var on = c.Parts[sw].Out >= 0.5f;
                ImGui.AlignTextToFramePadding();
                ImGuiSafe.TextColored(on ? new float4(1f, 0.92f, 0.6f, 1f) : new float4(0.55f, 0.58f, 0.62f, 1f), _rlNames[k]);
                ImGui.SameLine(ImGui.GetWindowWidth() - bw - 20 * _scale);
                if (ImGui.Button(on ? _rlOn[k] : _rlOff[k], new float2(bw, 0)) || all == 1 && !on || all == 2 && on)
                    game.SandboxSend(CActKind.Use, body: c.Id, part: (ushort)sw);
            }
        }
        ImGui.End();
        if (!open)
            CloseRoomLights();
        return RoomLightsOpen;
    }
}
