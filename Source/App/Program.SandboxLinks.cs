using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The linking tool's routed links on this PC (decision 20; docs/sandbox/CONSTRUCTS.md, "Routed links"). The tool wheel's
/// outer ring round the linking tool picks the type and the edit modes (SandboxLinkWheel). Routing: LMB on an output (a picker when it
/// has several ports), then each LMB places a node on the surface under the crosshair (snapped; the preview turns red
/// with the reason when a rule is broken), RMB or Backspace takes the last node off, LMB on an input finishes, by the route
/// the game found (Program.SandboxAutoRoute.cs; a picker when it has several free ports), Esc cancels. LMB on a link of the same type branches off it. The edit modes delete a link, move a
/// node or re-route a link; "highlight all" shows every link through the parts. R still cycles a logic part's setting;
/// RMB on a part (with nothing being routed) cuts its data links. The wrench or the welder repairs a damaged link (LMB).
/// The server checks every link again (CAct.Route, CAct.RouteEdit) with the same rules (ConstructRoutes.PathRule).
/// Hold to adjust (board item lg01): LMB on a red node (or a red input end, or a red moved node) freezes it and enters
/// the adjust mode: the nearest valid offset along the surface normal is found, the wheel moves it while LMB is held
/// (1 cm a notch, Ctrl 5 cm), and letting go on green places it (on red: nothing). Free routing (board item ls01): while
/// the Free routing key (Left Shift) is held, aiming at a device places an ordinary node on it (no port snap, no finish).
/// </summary>
public static partial class Program
{
    private static readonly SandboxLinkWheel _linkWheel = new();
    // The port picker (board item at01): one option per port of the clicked device, all types; one menu per option count, made when first needed.
    private static readonly RadialMenu?[] _lkPickers = new RadialMenu?[ConstructRoutes.MaxLinkPorts + 1];
    private static RadialMenu _lkPicker = PickerFor(1);
    private static readonly byte[] _lkPickPorts = new byte[ConstructRoutes.MaxLinkPorts];
    private static readonly RouteType[] _lkPickType = new RouteType[ConstructRoutes.MaxLinkPorts];
    private static readonly ConstructRoutes.LinkPort[] _lkAll = new ConstructRoutes.LinkPort[ConstructRoutes.MaxLinkPorts];
    private static int _lkPickCount, _lkPickPart = -1;
    private static bool _lkPickEnd;
    private static readonly bool[] _lkPickIn = new bool[ConstructRoutes.MaxLinkPorts]; // (a start picker's option: an input, so the link is made backwards)
    // A link started at an input (Karl, 2026-11-22: a second control for a device, e.g. a button outside the Roamer's ramp): the input
    // is kept here until a click on the device it comes from, whose output then starts the link as usual and the end picker opens
    // on this input with the route found. 0: none.
    private static ushort _lkRevBody;
    private static int _lkRevPart = -1;
    private static byte _lkRevPort;
    private static RouteType _lkRevType;
    private static long _lkRevStamp;
    private static string _lkRevLabel = "";
    private static string _lkLabel = ""; // "Drive shaft from Engine: Drive out": the link being made, for the HUD
    private static long _lkMarkKey = long.MinValue;
    private static readonly string[] _lkMarkText = new string[ConstructRoutes.MaxLinkPorts];
    private static readonly string?[] _lkMarkWhy = new string?[ConstructRoutes.MaxLinkPorts]; // "Name - why it can't": shown only on the port under the crosshair
    private static int _lkMarkNear = -1; // (of this frame's markers: the one nearest the crosshair)
    private static readonly bool[] _lkMarkOk = new bool[ConstructRoutes.MaxLinkPorts];
    // The port markers to draw this frame: found in the input phase, drawn in the ImGui pass (DrawLinkMarkers). Input runs
    // before ImGui's NewFrame, when ImGui has no font, and text drawn there crashed the game natively (lc01, reopened).
    private static readonly Vector3[] _lkMarkAt = new Vector3[ConstructRoutes.MaxLinkPorts];
    private static readonly Vector3[] _lkMarkCol = new Vector3[ConstructRoutes.MaxLinkPorts];
    private static readonly Vector2[] _lkMarkPx = new Vector2[ConstructRoutes.MaxLinkPorts]; // a data port's label: pixels from where the part's data ports sit (inputs in a column to the left, outputs to the right)
    private static readonly byte[] _lkMarkIdx = new byte[ConstructRoutes.MaxLinkPorts];
    private static int _lkMarkN;

    private static RadialMenu PickerFor(int n) => _lkPickers[n] ??= new RadialMenu(n) { DeadZone = 16f, Reach = 60f };

    private static ushort _lkBody; // a link being routed on this construct (0: none)
    private static int _lkFrom = -1, _lkParent = CRoute.NoParent, _lkParentSeg;
    private static byte _lkFromPort = 255;
    private static RouteType _lkType;
    private static Vector3 _lkJunction;
    private static readonly CRouteNode[] _lkNodes = new CRouteNode[Construct.MaxNodesPerRoute];
    private static int _lkCount;
    private static int _lkMoveRoute = -1, _lkMoveNode = -1; // the edit mode's node being moved
    private static ushort _lkMoveBody;
    private static long _lkHudKey = long.MinValue, _lkLookKey = long.MinValue;
    private static string _lkHud = "", _lkLook = "";
    private static string? _lkWhy; // the preview's reason (a rule broken), or null
    private static readonly Vector3[] _lkNormals = new Vector3[Construct.MaxNodesPerRoute]; // each placed node's surface normal (rest frame): the input end's adjust moves the last node along it
    private static bool _lkFree; // the Free routing key is held while routing (no port snap, no finishing, no branching)

    // Hold to adjust (board item lg01): a red node frozen at the click, moved along its surface normal by the wheel.
    private enum LinkAdjust : byte
    {
        None,
        Node, // the next node of the link being routed
        End, // the last node before the input it ends at (then the link finishes)
        Move, // the edit mode's node being moved
    }

    private static LinkAdjust _lkAdj;
    private static Vector3 _lkAdjBase, _lkAdjNormal; // rest frame: the snapped spot at the click, its surface normal
    private static int _lkAdjCm, _lkAdjKey = int.MinValue, _lkAdjEnd = -1, _lkAdjPorts;
    private static ushort _lkAdjHost;
    private static byte _lkAdjEndPort;
    private static string? _lkAdjWhy;
    private static double _lkScroll; // wheel notches while adjusting
    private static string _lkAdjText = "";
    private static int _lkAdjTextKey = int.MinValue;

    /// <summary>The link being routed is dropped (the tool put away, the construct gone, Esc).</summary>
    private static void LinkReset()
    {
        ConstructRoutes.Grade = ConstructRoutes.GradeMode.Free; // (each link starts free: the snap never carries over unseen, a world link's included)
        _lkBody = 0;
        _lkFrom = -1;
        _lkParent = CRoute.NoParent;
        _lkCount = 0;
        _lkLabel = "";
        _lkMoveRoute = -1;
        _lkCheckKey = 0;
        _lkAdj = LinkAdjust.None;
        _lkPicker.Close();
        RouteRender.ClearPreview();
        _lkAuto.Cancel();
        _lkAutoRes = null;
        _lkWorld = false; // (a world link being routed: Program.SandboxWorldLinks.cs)
        _lkRevBody = 0;
        _lkRevPart = -1;
        LoomReset();
        _lkWCount = 0;
        WorldLinkRender.PreviewCount = 0;
    }

    /// <summary>Esc while routing: cancels the link (true: the key was used).</summary>
    private static bool SandboxLinkEsc()
    {
        if (_game is { SpawnPlacing: true } sg)
        {
            sg.SpawnPlacing = false; // (placing a spawn: Esc stops, Program.SandboxSpawn.cs)
            return true;
        }
        if (_lkPicker.IsOpen || _lkBody != 0 || _lkMoveRoute >= 0 || _lkRevBody != 0)
        {
            LinkReset();
            return true;
        }
        return ConnectorEsc(); // (a rope being tied: the attach tool's, Program.SandboxConnectors.cs)
    }

    /// <summary>Backspace while routing: the last node comes off (true: the key was used).</summary>
    private static bool SandboxLinkBack()
    {
        if (_lkBody == 0 || !_mouseCaptured)
            return false;
        if (_lkCount > 0)
            _lkCount--;
        else
            LinkReset();
        return true;
    }

    /// <summary>The port picker while the linking tool is out (its options are on the tool wheel's outer ring). Returns true while it is open: the view is frozen.</summary>
    private static bool LinkWheelInput(Game g, Vector2 delta, bool blocked, float dt)
    {
        if (!_lkPicker.IsOpen)
            return false;
        if (blocked)
            _lkPicker.Close();
        else
            _lkPicker.Move(delta, dt);
        return _lkPicker.IsOpen;
    }

    private static void DrawLinkWheelInMatch()
    {
        DrawLinkMarkers();
        DrawBalanceLabels();
        if (_lkPicker.IsOpen)
        {
            var size = Brutal.ImGuiApi.ImGui.GetIO().DisplaySize;
            _lkPicker.Draw(Brutal.ImGuiApi.ImGui.GetForegroundDrawList(), new Brutal.Numerics.float2(size.X * 0.5f, size.Y * 0.5f), Ui.Scale * 0.8f, SandboxLinkWheel.Icons);
        }
        if (_lkAdj != LinkAdjust.None && _lkAdjText.Length > 0)
        {
            // The adjust offset next to the crosshair: green while valid, red with the reason in the HUD line.
            var size = Brutal.ImGuiApi.ImGui.GetIO().DisplaySize;
            var px = Brutal.ImGuiApi.ImGui.GetFontSize() * 1.1f;
            Hud.ShadowText(Brutal.ImGuiApi.ImGui.GetForegroundDrawList(), new Brutal.Numerics.float2(size.X * 0.5f + 18f * Ui.Scale, size.Y * 0.5f + 8f * Ui.Scale), px, _lkAdjText,
                _lkAdjWhy == null ? new Vector3(0.4f, 1f, 0.5f) : new Vector3(1f, 0.4f, 0.35f), 1f);
        }
    }

    /// <summary>
    /// The ImGui pass: the port markers the linking tool found this frame (LinkPortMarkers), each a labelled marker where
    /// its port sits. Consumed: the input sets them again next frame, so nothing is left over when the tool is put away.
    /// </summary>
    private static void DrawLinkMarkers()
    {
        var n = _lkMarkN;
        _lkMarkN = 0;
        for (var i = 0; i < n; i++)
        {
            // (the reason a port can't take the link only on the port under the crosshair: the rest their names, those it can't use dimmed)
            var k = _lkMarkIdx[i];
            var ok = _lkMarkOk[k];
            var text = i == _lkMarkNear && _lkMarkWhy[k] is { } why ? why : _lkMarkText[k];
            if (text is { Length: > 0 })
                Hud.WorldLabel((_session?.AimToDrawn(_lkMarkAt[i]) ?? _lkMarkAt[i]), text, _lkMarkCol[i], ok || i == _lkMarkNear ? 0.95f : 0.5f, 13f * Ui.Scale, 12f, _lkMarkPx[i] * Ui.Scale);
        }
    }

    /// <summary>The mouse wheel: true while a node is being adjusted (LMB held): the wheel moves it, not the weapon or the wheels.</summary>
    private static bool LinkAdjustScroll(double y)
    {
        if (_lkConvAim)
        {
            _lkConvScroll += y; // (aimed at a conveyor: the wheel sets its size)
            return true;
        }
        if (_lkAdj == LinkAdjust.None)
            return false;
        _lkScroll += y;
        return true;
    }

    /// <summary>A point under the crosshair in the rest frame of the hit part's segment (and the normal there).</summary>
    private static void RestPoint(in ConstructHit hit, out Vector3 p, out Vector3 n)
    {
        var c = hit.Body;
        c.WorldFrame(c.Parts[hit.Part].Seg, out var q, out var t);
        var iq = Quaternion.Conjugate(q);
        p = Vector3.Transform(hit.Point - t, iq);
        n = Vector3.Transform(hit.Normal, iq);
    }

    /// <summary>Where the link being routed is now: its last point and the way its last segment runs.</summary>
    private static void LinkTail(Construct c, out Vector3 at, out Vector3 dir, out int host)
    {
        Vector3 start;
        if (_lkParent != CRoute.NoParent)
        {
            start = _lkJunction;
            host = ConstructRoutes.HostOf(c, _lkParent, _lkParentSeg);
        }
        else
        {
            start = ConstructRoutes.PortPoint(c, _lkFrom, _lkFromPort, _lkType);
            host = _lkFrom;
        }
        at = _lkCount > 0 ? _lkNodes[_lkCount - 1].Pos : start;
        var before = _lkCount > 1 ? _lkNodes[_lkCount - 2].Pos : start;
        dir = _lkCount > 0 && Vector3.DistanceSquared(at, before) > 1e-8f ? Vector3.Normalize(at - before)
            : _lkType == RouteType.Shaft && _lkParent == CRoute.NoParent ? ConstructRoutes.PortDir(c, _lkFrom, _lkFromPort, _lkType) : Vector3.Zero;
        if (_lkCount > 0)
            host = _lkNodes[_lkCount - 1].Host;
    }

    /// <summary>The rule for the node being adjusted at <paramref name="pos"/> (the routing, the input end or the move: one rule with the server's).</summary>
    private static string? LinkAdjustWhy(Construct c, Vector3 pos)
    {
        switch (_lkAdj)
        {
            case LinkAdjust.Node:
                var open = LinkOpenRule(c, _lkAdjHost);
                return open.Why(pos);
            case LinkAdjust.End:
                var closed = LinkClosedRule(c);
                return closed.Why(pos);
            case LinkAdjust.Move:
                var move = new ConstructRoutes.MoveRule { C = c, Route = _lkMoveRoute, Node = _lkMoveNode, Host = _lkAdjHost };
                return move.Why(pos);
            default:
                return "nothing to adjust";
        }
    }

    private static ConstructRoutes.OpenRule LinkOpenRule(Construct c, ushort host) => new()
    {
        C = c, Type = _lkType, From = _lkFrom, FromPort = _lkFromPort, Parent = _lkParent, ParentSeg = _lkParentSeg, Junction = _lkJunction, Nodes = _lkNodes,
        Count = _lkCount, Host = host,
    };

    private static ConstructRoutes.ClosedRule LinkClosedRule(Construct c) => new()
    {
        World = _game?.Constructs, C = c, Type = _lkType, From = _lkFrom, FromPort = _lkFromPort, Parent = _lkParent, ParentSeg = _lkParentSeg, Junction = _lkJunction,
        Nodes = _lkNodes, Count = _lkCount, Node = _lkCount - 1, To = _lkAdjEnd, ToPort = _lkAdjEndPort,
    };

    /// <summary>
    /// A click on a red spot: the node freezes there and the adjust mode starts. The search jumps to the nearest valid
    /// offset along the normal (out first, then in to the embedding limit), if any.
    /// </summary>
    private static void LinkAdjustStart(Game g, Construct c, LinkAdjust kind, Vector3 basePos, Vector3 normal, ushort host, string why)
    {
        _lkAdj = kind;
        _lkAdjBase = basePos;
        _lkAdjNormal = normal.LengthSquared() > 1e-8f ? Vector3.Normalize(normal) : Vector3.UnitY;
        _lkAdjHost = host;
        _lkScroll = 0;
        _lkAdjKey = int.MinValue;
        LinkAdjustType(c, out var type);
        int? found;
        switch (kind)
        {
            case LinkAdjust.Node:
                var open = LinkOpenRule(c, host);
                found = ConstructRoutes.AdjustSearch(type, _lkAdjBase, _lkAdjNormal, ref open);
                break;
            case LinkAdjust.End:
                var closed = LinkClosedRule(c);
                found = ConstructRoutes.AdjustSearch(type, _lkAdjBase, _lkAdjNormal, ref closed);
                break;
            default:
                var move = new ConstructRoutes.MoveRule { C = c, Route = _lkMoveRoute, Node = _lkMoveNode, Host = host };
                found = ConstructRoutes.AdjustSearch(type, _lkAdjBase, _lkAdjNormal, ref move);
                break;
        }
        _lkAdjCm = found ?? 0;
        if (found == null)
            g.SandboxSay($"{why} (hold {SandboxKeys.Fire} and scroll to adjust)");
    }

    private static void LinkAdjustType(Construct c, out RouteType type)
    {
        if (_lkAdj == LinkAdjust.Move && _lkMoveRoute >= 0 && _lkMoveRoute < c.RouteCount)
        {
            type = c.Routes[_lkMoveRoute].Type;
        }
        else
        {
            type = _lkType;
        }
    }

    /// <summary>
    /// A frame of the adjust mode (LMB held): the wheel steps the node along its normal, the preview re-checks each step;
    /// letting go places it when valid (nothing otherwise), RMB cancels. <paramref name="n0"/>: the preview's points so
    /// far (the routing: the link up to its last node).
    /// </summary>
    private static void LinkAdjustFrame(Game g, Construct c, int n0)
    {
        LinkAdjustType(c, out var type);
        var steps = (int)_lkScroll;
        _lkScroll -= steps;
        if (steps != 0)
        {
            var ctrl = CtrlHeld;
            _lkAdjCm = ConstructRoutes.AdjustClamp(type, _lkAdjCm + steps * (ctrl ? ConstructRoutes.AdjustBigStepCm : ConstructRoutes.AdjustStepCm));
        }
        var pos = ConstructRoutes.AdjustPos(_lkAdjBase, _lkAdjNormal, _lkAdjCm);
        // (checked again only when the spot changes)
        var key = HashCode.Combine(pos, (int)_lkAdj, _lkAdjHost, _lkCount, c.RouteCount);
        if (key != _lkAdjKey)
        {
            _lkAdjKey = key;
            _lkAdjWhy = LinkAdjustWhy(c, pos);
        }
        var tk = _lkAdjCm * 2 + (_lkAdjWhy == null ? 1 : 0);
        if (tk != _lkAdjTextKey)
        {
            _lkAdjTextKey = tk;
            _lkAdjText = $"{(_lkAdjCm > 0 ? "+" : "")}{_lkAdjCm} cm";
        }
        _lkWhy = _lkAdjWhy;
        // The preview.
        RouteRender.PreviewBody = c;
        RouteRender.PreviewType = type;
        RouteRender.PreviewWidth = 0f;
        var hostSeg = (byte)c.Parts[Math.Min((int)_lkAdjHost, c.PartCount - 1)].Seg;
        switch (_lkAdj)
        {
            case LinkAdjust.Node:
                RouteRender.PreviewPts[n0] = pos;
                RouteRender.PreviewSeg[n0++] = hostSeg;
                break;
            case LinkAdjust.End:
                RouteRender.PreviewPts[n0 - 1] = pos; // (the last node, moved)
                if (_lkAdjEnd >= 0 && _lkAdjEnd < c.PartCount)
                {
                    RouteRender.PreviewPts[n0] = ConstructRoutes.PortPoint(c, _lkAdjEnd, _lkAdjEndPort, _lkType);
                    RouteRender.PreviewSeg[n0++] = (byte)c.Parts[_lkAdjEnd].Seg;
                }
                break;
            default:
                n0 = 0;
                RouteRender.PreviewPts[n0] = ConstructRoutes.Point(c, _lkMoveRoute, _lkMoveNode - 1, out var s0);
                RouteRender.PreviewSeg[n0++] = (byte)s0;
                RouteRender.PreviewPts[n0] = pos;
                RouteRender.PreviewSeg[n0++] = hostSeg;
                RouteRender.PreviewPts[n0] = ConstructRoutes.Point(c, _lkMoveRoute, _lkMoveNode + 1, out var s2);
                RouteRender.PreviewSeg[n0++] = (byte)s2;
                break;
        }
        RouteRender.PreviewCount = n0;
        RouteRender.PreviewOk = _lkAdjWhy == null;
        if (Pressed(GameAction.Aim))
        {
            _lkAdj = LinkAdjust.None; // (RMB: cancel the adjust; nothing placed)
            return;
        }
        if (Down(GameAction.Fire))
            return;
        // Let go: placed when valid, else nothing.
        var kind = _lkAdj;
        _lkAdj = LinkAdjust.None;
        if (_lkAdjWhy != null)
        {
            g.SandboxSay($"not placed: {_lkAdjWhy}");
            BuildSounds.Play(BuildSound.Refuse, default);
            return;
        }
        switch (kind)
        {
            case LinkAdjust.Node:
                _lkNormals[_lkCount] = _lkAdjNormal;
                _lkNodes[_lkCount++] = new CRouteNode { Pos = pos, Host = _lkAdjHost };
                BuildSounds.Play(BuildSound.LinkNode, default);
                break;
            case LinkAdjust.End:
                _lkNodes[_lkCount - 1].Pos = pos;
                if (!OpenPicker(c, _lkAdjEnd, end: true, ConstructRoutes.PortPoint(c, _lkAdjEnd, _lkAdjEndPort, _lkType)))
                    g.SandboxSay($"no port of the {c.DefOf(_lkAdjEnd).Name} takes a {ConstructRoutes.Name(_lkType)}");
                break;
            default:
                ref var mr = ref c.Routes[_lkMoveRoute];
                g.SandboxSendRouteEdit(c.Id, RouteEditOp.MoveNode, _lkMoveRoute, _lkMoveNode, mr.Source, mr.To, pos, _lkAdjHost);
                _lkMoveRoute = -1;
                break;
        }
    }

    /// <summary>
    /// While aiming at a part with the linking tool: every port of it (all types) as a small labelled marker where it sits,
    /// in its type's colour. While a link is being routed the ports that take it are bright and the others grey, with the
    /// reason ("Fuel in - a drive shaft can't connect to Fuel in"). Board item dev-link-auto-type-at01.
    /// </summary>
    private static void LinkPortMarkers(in ConstructHit hit)
    {
        if (_lkFree || _lkPicker.IsOpen || hit.Body is not { } c || hit.Part < 0 || hit.Part >= c.PartCount)
            return;
        if (_lkBody != 0 && _lkBody != c.Id)
            return;
        var d = c.DefOf(hit.Part);
        if (!ConstructRoutes.HasAnyPort(d))
            return;
        var routing = _lkBody != 0;
        var n = ConstructRoutes.AllPorts(c, hit.Part, _lkAll, Down(GameAction.Sprint));
        var key = HashCode.Combine(c.Id, hit.Part, routing, (int)_lkType, c.RouteCount, n, HashCode.Combine(_lkParent, _lkFromPort)) ^ (long)c.PartCount << 40;
        if (key != _lkMarkKey)
        {
            _lkMarkKey = key;
            var fluid = routing ? LinkFluid(c) : "";
            for (var i = 0; i < n; i++)
            {
                var why = routing ? ConstructRoutes.EndWhy(c, hit.Part, _lkType, fluid, _lkAll[i]) : ConstructRoutes.StartWhy(_lkAll[i], null);
                _lkMarkText[i] = _lkAll[i].Name;
                _lkMarkWhy[i] = routing && why != null ? $"{_lkAll[i].Name} - {why}" : null;
                _lkMarkOk[i] = routing ? why == null : _lkAll[i].FreeOut || _lkAll[i].FreeIn;
            }
        }
        c.WorldFrame(c.Parts[hit.Part].Seg, out var q, out var t);
        int dataIns = 0, dataOuts = 0;
        for (var i = 0; i < n; i++)
            if (_lkAll[i].Type == RouteType.Data)
            {
                if (_lkAll[i].In)
                    dataIns++;
                else
                    dataOuts++;
            }
        int seenIn = 0, seenOut = 0;
        const float Row = 15f; // (px, at Ui.Scale 1)
        var m = 0;
        var nearD = float.MaxValue;
        _lkMarkNear = -1;
        for (var i = 0; i < n; i++)
        {
            ref var p = ref _lkAll[i];
            var ok = _lkMarkOk[i];
            var at = t + Vector3.Transform(ConstructRoutes.LivePort(c, hit.Part, p.Byte, p.Type), q);
            // Data ports share the part's middle: their names go in two short columns beside it on the screen, inputs left and outputs right, whatever the distance or angle.
            _lkMarkPx[m] = p.Type != RouteType.Data ? Vector2.Zero : p.In ? new Vector2(-60f, Row * (seenIn++ - 0.5f * (dataIns - 1))) : new Vector2(60f, Row * (seenOut++ - 0.5f * (dataOuts - 1)));
            if (!float.IsFinite(at.X + at.Y + at.Z))
                continue; // (a pose not received yet: nothing to place it at)
            _lkMarkIdx[m] = (byte)i; // (the text stays cached at index i)
            _lkMarkAt[m] = at;
            if (Vector3.DistanceSquared(at, hit.Point) is var dd && dd < nearD)
            {
                nearD = dd;
                _lkMarkNear = m;
            }
            _lkMarkCol[m++] = ok && !p.NoEffect ? SandboxLinkWheel.TypeColour(p.Type) : new Vector3(0.6f, 0.6f, 0.6f);
        }
        _lkMarkN = m;
    }

    /// <summary>What the link being routed carries (a pipe: its output port's fluid, or its parent's), or "".</summary>
    private static string LinkFluid(Construct c)
    {
        if (_lkType == RouteType.Data)
        {
            var from = _lkParent != CRoute.NoParent ? _lkParent < c.RouteCount ? c.Routes[_lkParent].Source : -1 : _lkFrom;
            return from >= 0 && from < c.PartCount && ConstructModules.IsBus(c.DefOf(from), _lkParent != CRoute.NoParent ? c.Routes[_lkParent].SourcePort : _lkFromPort) ? ConstructModules.Bus : ""; // (the picker offers a drive link the drive port)
        }
        if (_lkType != RouteType.Pipe)
            return "";
        if (_lkParent != CRoute.NoParent)
            return _lkParent < c.RouteCount ? ConstructRoutes.CarriedFluid(c, c.Routes[_lkParent].Source, c.Routes[_lkParent].SourcePort) : "";
        return ConstructRoutes.CarriedFluid(c, _lkFrom, _lkFromPort);
    }

    /// <summary>The ghost's points so far: the link being routed, start to last node. Returns how many.</summary>
    private static int LinkPreviewSoFar(Construct c)
    {
        var n = 0;
        RouteRender.PreviewBody = c;
        RouteRender.PreviewType = _lkType;
        RouteRender.PreviewWidth = 0f; // (a conveyor's ghost is drawn as its bed once its input is known: LinkGhostEnd, LinkAutoInput)
        RouteRender.PreviewPts[n] = _lkParent != CRoute.NoParent ? _lkJunction : ConstructRoutes.PortPoint(c, _lkFrom, _lkFromPort, _lkType);
        RouteRender.PreviewSeg[n++] = (byte)(_lkParent != CRoute.NoParent ? c.Parts[Math.Min(ConstructRoutes.HostOf(c, _lkParent, _lkParentSeg), c.PartCount - 1)].Seg : c.Parts[_lkFrom].Seg);
        for (var i = 0; i < _lkCount; i++)
        {
            RouteRender.PreviewPts[n] = _lkNodes[i].Pos;
            RouteRender.PreviewSeg[n++] = c.Parts[Math.Min((int)_lkNodes[i].Host, c.PartCount - 1)].Seg;
        }
        return n;
    }

    /// <summary>The nearest free port of a part to a point (rest frame), and how many it has.</summary>
    private static int NearestPort(Construct c, int part, Vector3 near, out byte port, bool input)
    {
        Span<byte> ports = stackalloc byte[8];
        var n = input ? ConstructRoutes.EndPorts(c, part, _lkType, LinkFluid(c), ports) : ConstructRoutes.Ports(c, part, _lkType, ports, false);
        port = 255;
        if (input && LinkIsWatch(c))
        {
            port = ConstructRoutes.WatchPort;
            return 1;
        }
        var best = float.MaxValue;
        for (var i = 0; i < n; i++)
        {
            var d = Vector3.DistanceSquared(ConstructRoutes.PortPoint(c, part, ports[i], _lkType), near);
            if (d < best)
            {
                best = d;
                port = ports[i];
            }
        }
        return n;
    }

    /// <summary>
    /// Opens the port picker for a device: every port of it (all types, in and out) by name with its type icon and colour.
    /// At the start the outputs are offered; at the end only the ports that take the link's type (the others are greyed with
    /// the reason, "a drive shaft can't connect to Fuel in"). The port nearest <paramref name="near"/> (rest frame) is
    /// highlighted, so a click confirms it with no further aim (a one-port device gets a one-option picker). False: no port
    /// can be used.
    /// </summary>
    private static bool LinkIsWatch(Construct c) => _lkType == RouteType.Data && _lkParent == CRoute.NoParent && _lkFrom >= 0 && _lkFrom < c.PartCount && ConstructRoutes.IsWatch(c.DefOf(_lkFrom), _lkFromPort);

    private static bool OpenPicker(Construct c, int part, bool end, Vector3 near, int prefer = -1)
    {
        var n = ConstructRoutes.AllPorts(c, part, _lkAll, Down(GameAction.Sprint));
        if (end && LinkIsWatch(c))
        {
            _lkAll[0] = ConstructRoutes.WatchEnd; // (a sensor's watch link ends at any part, and at nothing else of it)
            n = 1;
        }
        if (n == 0)
            return false;
        var fluid = end ? LinkFluid(c) : "";
        var picker = PickerFor(n);
        var best = -1;
        var bestD = float.MaxValue;
        for (var i = 0; i < n; i++)
        {
            ref var p = ref _lkAll[i];
            var why = end ? ConstructRoutes.EndWhy(c, part, _lkType, fluid, p) : _lkRevBody != 0 ? ConstructRoutes.StartWhy(p, _lkRevType) : ConstructRoutes.StartWhy(p, null);
            _lkPickIn[i] = !end && _lkRevBody == 0 && !(p.Out && p.FreeOut); // (an input picked at the start: the link is made from the other end)
            var col = SandboxLinkWheel.TypeColour(p.Type);
            var it = picker.Items[i];
            it.Label = p.Name;
            it.Hint = ConstructRoutes.PortLine(p);
            it.Enabled = why == null;
            it.Note = why ?? "";
            it.Icon = (int)p.Type;
            it.Tint = new Brutal.ImGuiApi.ImColor8((byte)(col.X * 255), (byte)(col.Y * 255), (byte)(col.Z * 255), 255);
            _lkPickPorts[i] = p.Byte;
            _lkPickType[i] = p.Type;
            if (why == null)
            {
                var d = p.Byte == prefer ? -1f : Vector3.DistanceSquared(ConstructRoutes.PortPoint(c, part, p.Byte, p.Type), near); // (a port asked for by name wins: data ports share a point)
                if (d < bestD)
                {
                    bestD = d;
                    best = i;
                }
            }
        }
        if (best < 0)
            return false;
        _lkPickCount = n;
        picker.Title = end ? $"{c.DefOf(part).Name}: end the {ConstructRoutes.Name(_lkType)} at which port?"
            : _lkRevBody != 0 ? $"{c.DefOf(part).Name}: which output goes into {_lkRevLabel}?" : $"{c.DefOf(part).Name}: which port?";
        picker.Help = $"{SandboxKeys.Fire}: pick, {SandboxKeys.Aim}: cancel";
        _lkPicker = picker;
        picker.Open();
        picker.Preselect(best);
        _lkPickPart = part;
        _lkPickEnd = end;
        _lkPickStamp = LinkStamp(c, part, CRoute.NoParent, 0);
        return true;
    }

    private static string Cap(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    private static void LinkStart(Construct c, int from, byte port, RouteType type)
    {
        _lkBody = c.Id;
        _lkFrom = from;
        _lkFromPort = port;
        _lkParent = CRoute.NoParent;
        _lkCount = 0;
        _lkType = type;
        var pn = ConstructRoutes.PortName(c.DefOf(from), type, port, input: false);
        _lkLabel = $"{Cap(ConstructRoutes.Name(type))} from {c.DefOf(from).Name}{(pn.Length > 0 ? ": " + pn : "")}";
        _lkStamp = LinkStamp(c, from, CRoute.NoParent, 0);
        BuildSounds.Play(BuildSound.LinkNode, default);
    }

    /// <summary>A link started at an input: kept until the device it comes from is clicked (<see cref="LinkFromInput"/>).</summary>
    private static void LinkStartAtInput(Construct c, int to, byte port, RouteType type)
    {
        _lkRevBody = c.Id;
        _lkRevPart = to;
        _lkRevPort = port;
        _lkRevType = type;
        _lkRevStamp = LinkStamp(c, to, CRoute.NoParent, 0);
        var pn = ConstructRoutes.PortName(c.DefOf(to), type, port, input: true);
        _lkRevLabel = $"{c.DefOf(to).Name}{(pn.Length > 0 ? ": " + pn : "")}";
        BuildSounds.Play(BuildSound.LinkNode, default);
    }

    /// <summary>The device a link started at an input comes from: its output starts the link, and the end picker opens on that input (the route found for it).</summary>
    private static void LinkFromInput(Game g, Construct c, int from, byte port)
    {
        var (to, toPort, type) = (_lkRevPart, _lkRevPort, _lkRevType);
        _lkRevBody = 0;
        _lkRevPart = -1;
        LinkStart(c, from, port, type);
        if (!OpenPicker(c, to, end: true, ConstructRoutes.PortPoint(c, to, toPort, type), toPort))
            g.SandboxSay($"no port of the {c.DefOf(to).Name} takes a {ConstructRoutes.Name(type)} from there");
    }

    private static void LinkFinish(Game g, Construct c, int to, byte port)
    {
        g.SandboxSendRoute(c.Id, _lkType, _lkFrom, _lkFromPort, _lkParent, _lkParentSeg, _lkJunction, _lkNodes.AsSpan(0, _lkCount), to, port);
        LinkReset();
    }

    /// <summary>The look line for a routed link under the crosshair (its type, health, what it carries and anything wrong), and the wrench's or welder's repair.</summary>
    private static void SandboxRouteLook(Game g, ref SandboxHand h, bool aimed, in ConstructHit hit)
    {
        if (!aimed || hit.RoutePlus1 == 0 || hit.Body.RouteCount < hit.RoutePlus1)
            return;
        var c = hit.Body;
        var k = hit.RoutePlus1 - 1;
        ref var r = ref c.Routes[k];
        var jam = r.Type == RouteType.Conveyor ? ConstructConveyor.Jam(g.Constructs, c, k) : 0;
        if (hit.RiderPlus1 > 0 && hit.RiderPlus1 <= c.ConveyedCount && ConstructParts.Get(c.Conveyed[hit.RiderPlus1 - 1].Def) is { } piece)
        {
            // A piece riding the conveyor: F takes it off (the physics gun grabs it: Program.PhysicsGun.cs); the lead says why it waits.
            var lead = true;
            for (var i = 0; i < hit.RiderPlus1 - 1 && lead; i++)
                lead = c.Conveyed[i].Route != k;
            var near = hit.Distance <= ConstructBuild.UseReach;
            ref readonly var rider = ref c.Conveyed[hit.RiderPlus1 - 1];
            var rkey = ((long)c.Id << 40) ^ ((long)piece.Id << 20) ^ ((long)(lead ? jam : 0) << 8) ^ (near ? 1L << 62 : 0) ^ ((long)h.Tool << 56) ^ (1L << 61) ^ ((long)rider.Dest * 2654435761L) ^ ((long)rider.Flags << 48) ^ ((long)rider.Tag << 30);
            if (rkey != _lkLookKey)
            {
                _lkLookKey = rkey;
                var name = piece.IsExtrusion ? Extrusion.Label(piece.ExKey) : piece.Name;
                _lkLook = SandboxKeys.Line(name, ConstructLogistics.RiderNote(c, rider) is { } going ? "on a conveyor " + going : "on a conveyor", lead ? ConstructConveyor.JamText(c, k, jam) : null,
                    !near ? null : h.Tool == ConstructTool.PhysicsGun ? $"hold {SandboxKeys.Fire}: grab it" : SandboxKeys.Do(SandboxKeys.Use, "take"));
            }
            g.SandboxLookText = _lkLook;
            return;
        }
        var repair = h.Tool == ConstructTool.Welder && h.Held == ConstructParts.None && !ConnectorModeOn(in h);
        if (h.Tool is ConstructTool.Linker or ConstructTool.Paint or ConstructTool.Remover || repair) // (hr01: a link is outlined only for a tool that acts on links)
        {
            RouteRender.AimBody = c;
            RouteRender.AimRoute = k;
            if (h.Tool == ConstructTool.Linker)
            {
                // (the two devices it connects, outlined)
                ConstructRender.LinkEndBodyA = ConstructRender.LinkEndBodyB = c;
                ConstructRender.LinkEndPartA = r.Source;
                ConstructRender.LinkEndPartB = r.To;
            }
        }
        var hp = ConstructRoutes.SegmentHealth(c, k, hit.RouteSeg);
        var key = ((long)c.Id << 40) ^ ((long)k << 32) ^ ((long)hit.RouteSeg << 24) ^ (long)(hp * 10) ^ (repair ? 1L << 62 : 0) ^ ((long)h.Tool << 56)
                  ^ (r.FedEnd ? 1L << 61 : 0) ^ ((long)(r.Share * 100) << 12) ^ (c.FlexSectionCount > 0 ? ConstructRoutes.FlexKey(c, k) : 0) ^ ((long)jam << 4) ^ ((long)r.ConvW << 44)
                  ^ ((long)c.PartCount << 20) ^ ((long)r.Source * 40503L) ^ ((long)r.To * 2654435761L) ^ ((long)r.ToPort << 50) ^ ((long)r.SourcePort * 0x1E3779B97F4A7C15L) ^ ((long)r.Parent * 0x632BE59BD9B4E019L); // (the ends' labels: devices are numbered among the body's parts)
        if (key != _lkLookKey)
        {
            _lkLookKey = key;
            var full = ConstructRoutes.Health(r.Type);
            // (both ends: device and port, "Battery #2: Power out -> Extruder: Power in"; a branch starts at a junction on its tree's source)
            var what = r.Source < c.PartCount && r.To < c.PartCount
                ? $"{ConstructRoutes.EndLabel(c, r.Source, r.Type, r.SourcePort, input: false)}{(r.Parent != CRoute.NoParent ? ", via a junction" : "")} -> {ConstructRoutes.EndLabel(c, r.To, r.Type, r.ToPort, input: true)}"
                : "";
            var share0 = r.Type != RouteType.Data && r.Share < 0.999f ? $", {r.Share * 100:0}% of flow" : "";
            var share = r.Type == RouteType.Conveyor ? $", {r.ConvW / 100f:0.00} m wide" : r.Type == RouteType.Belt ? $", {BulkBelts.Note(c, k)}" : share0;
            var state = hp <= 0 ? " - cut" : !r.FedEnd ? " - cut further back" : "";
            var damaged = hp < full || ConstructRoutes.SegmentHealth(c, k, r.Count) < full;
            _lkLook = $"{Cap(ConstructRoutes.Name(r.Type))}: {what}{share}{(hp < full ? $", {MathF.Max(0, hp):0}/{full:0} hp" : "")}{state}"
                      + (ConstructRoutes.EndNote(c, k) is { } note ? $" - {note}" : "")
                      + (ConstructConveyor.JamText(c, k, jam) is { } jammed ? $" - {jammed}" : "")
                      + (repair && damaged ? $" - {SandboxKeys.Fire}: repair" : "");
        }
        g.SandboxLookText = _lkLook;
        if (repair && Pressed(GameAction.Fire) && !_swallowClick)
            g.SandboxSendRouteEdit(c.Id, RouteEditOp.Repair, k, 0, r.Source, r.To);
    }

    /// <summary>
    /// Every frame: is the linking tool out? Put away, the link being routed goes and the ring goes back to route mode, so the tool
    /// drawn next starts in "new link" whatever edit mode was used last (board item dev-link-tool-mp-crash-lc01; "highlight all" stays).
    /// </summary>
    private static void LinkToolOut(Game g, bool linkerOut)
    {
        _linkWheel.ToolOut(linkerOut, Environment.TickCount64); // (the default mode: Route links, a new connection)
        if (linkerOut)
            return;
        _lkMarkN = 0;
        g.SandboxWireFrom = "";
        if (_lkBody != 0 || _lkMoveRoute >= 0 || _lkPicker.IsOpen)
            LinkReset(); // (the linking tool put away: the link being routed goes)
    }

    internal static bool LinkGuardRethrow; // the self-test: an exception reaches the test instead of being logged and recovered
    internal static int LinkGuardTrips; // how many frames the guard had to recover (the self-test wants none)
    private static bool _lkGuardLogged;

    /// <summary>
    /// The linking tool's frame behind a guard (board item dev-link-tool-mp-crash-lc01): the link being made is checked against
    /// the construct as it is now, and an exception that still gets out is logged once ("[crash]" with the stack) and the tool
    /// is reset, so a bad frame never takes the game down.
    /// </summary>
    private static void SandboxLinkerFrame(Game g, Player me, ref SandboxHand h, Vector3 eye, Vector3 dir, bool aimed, in ConstructHit hit)
    {
        _lkMarkN = 0; // (set again below when the crosshair is on a part with ports)
        try
        {
            CrashLog.Phase = "linking tool";
            CrashLog.Detail = "checks";
            var seen = hit;
            if (aimed && !LinkHitUsable(ref seen))
                aimed = false; // (a hit on nothing the tool can act on: a part this copy doesn't have, or none)
            LinkStateCheck(g);
            CrashLog.Detail = "input";
            SandboxLinkerInput(g, me, ref h, eye, dir, aimed, seen);
            CrashLog.Detail = "";
        }
        catch (Exception ex) when (!LinkGuardRethrow)
        {
            LinkGuardTrips++;
            if (!_lkGuardLogged)
            {
                _lkGuardLogged = true;
                CrashLog.Report("linking tool frame exception (recovered, the tool was reset)", ex);
            }
            LinkReset();
        }
    }

    /// <summary>
    /// Is the crosshair's hit something the tool can act on, by this copy of the construct as it is now? A part index must be a part
    /// of the body (the host may have taken parts off, or this copy may not have the new ones yet); a link hit must be a link of it.
    /// A link hit with no valid part takes the link's source as its part.
    /// </summary>
    private static bool LinkHitUsable(ref ConstructHit hit)
    {
        if (hit.Body is not { } c)
            return false;
        if (hit.RoutePlus1 > 0)
        {
            if (hit.RoutePlus1 > c.RouteCount)
                hit.RoutePlus1 = 0;
            else if (hit.Part < 0 || hit.Part >= c.PartCount)
            {
                var source = c.Routes[hit.RoutePlus1 - 1].Source;
                if (source >= c.PartCount)
                    return false;
                hit.Part = source;
            }
        }
        return hit.Part >= 0 && hit.Part < c.PartCount;
    }

    /// <summary>What a link being made (or a picker open) was made from: the part's type and place, or the link it branches from. A part taken off before it shifts the indices, so the stamp changes.</summary>
    private static long LinkStamp(Construct c, int part, int route, int routeSeg)
    {
        if (route != CRoute.NoParent)
        {
            if (route < 0 || route >= c.RouteCount)
                return -1;
            ref var r = ref c.Routes[route];
            return HashCode.Combine((int)r.Type, (int)r.Source, (int)r.To, (int)r.Count, routeSeg, route) & 0x7fffffffL;
        }
        if (part < 0 || part >= c.PartCount)
            return -1;
        return HashCode.Combine((int)c.Parts[part].Def, c.Parts[part].Pos, part) & 0x7fffffffL;
    }

    private static long _lkStamp, _lkPickStamp, _lkMoveStamp;

    /// <summary>
    /// Every frame, before the tool acts: the link being made, the open picker and the node being moved are held as indices into the
    /// construct, which the other peer may change at any time (a part taken off, a link deleted). Each is checked against the construct
    /// as it is now and dropped, with a word, when it no longer matches (board item dev-link-tool-mp-crash-lc01; the ghost lesson).
    /// </summary>
    private static void LinkStateCheck(Game g)
    {
        string? why = null;
        if (_lkBody != 0)
        {
            if (g.Constructs.Get(_lkBody) is not { } c)
                why = "the construct is gone";
            else if (LinkStamp(c, _lkFrom, _lkParent, _lkParentSeg) != _lkStamp)
                why = "the construct was changed";
            else
                for (var i = 0; i < _lkCount; i++)
                    if (_lkNodes[i].Host >= c.PartCount)
                        why = "a part the link ran along was taken off";
        }
        if (why == null && _lkRevBody != 0)
        {
            if (g.Constructs.Get(_lkRevBody) is not { } vc || _lkRevPart < 0 || _lkRevPart >= vc.PartCount)
                why = "the part is gone";
            else if (LinkStamp(vc, _lkRevPart, CRoute.NoParent, 0) != _lkRevStamp)
                why = "the construct was changed";
        }
        if (why == null && _lkPicker.IsOpen)
        {
            if (g.Constructs.Get(_lkPickEnd ? _lkBody : _lkPickBody) is not { } pc || _lkPickPart < 0 || _lkPickPart >= pc.PartCount)
                why = "the part is gone";
            else if (LinkStamp(pc, _lkPickPart, CRoute.NoParent, 0) != _lkPickStamp)
                why = "the construct was changed";
        }
        if (why == null && _lkMoveRoute >= 0)
        {
            if (g.Constructs.Get(_lkMoveBody) is not { } mc || _lkMoveRoute >= mc.RouteCount || _lkMoveNode < 0 || _lkMoveNode >= mc.Routes[_lkMoveRoute].Count)
                why = "the link is gone";
            else if (LinkStamp(mc, 0, _lkMoveRoute, 0) != _lkMoveStamp)
                why = "the link was changed";
        }
        if (why == null)
            return;
        LinkReset();
        g.SandboxSay($"link dropped: {why}");
    }

    /// <summary>The linking tool's frame (routing, the edit modes, settings). Called from SandboxInput with the crosshair's hit.</summary>
    private static void SandboxLinkerInput(Game g, Player me, ref SandboxHand h, Vector3 eye, Vector3 dir, bool aimed, in ConstructHit hit)
    {
        RouteRender.Highlight = _linkWheel.Highlight;
        RouteRender.PreviewBody = null;
        RouteRender.PreviewCount = 0;
        RouteRender.PreviewFrom = 0;
        RouteRender.PreviewBusy = false;
        _lkAutoRes = null;
        WorldLinkRender.PreviewCount = 0;
        ConstructRender.WireEye = eye;
        if (_lkBody != 0 && g.Constructs.Get(_lkBody) is null || _lkMoveRoute >= 0 && g.Constructs.Get(_lkMoveBody) is null)
            LinkReset();
        var fire = Pressed(GameAction.Fire) && !_swallowClick;
        // The port picker (opened by a click on a part with several ports): LMB picks, RMB cancels.
        if (_lkPicker.IsOpen)
        {
            CrashLog.Detail = "auto route";
            LinkAutoPicker(g, eye); // (the ghost follows the port the picker is on)
            CrashLog.Detail = "input";
            if (Pressed(GameAction.Aim))
                _lkPicker.Close();
            else if (fire && _lkPickEnd && _lkAutoRes is { State: RouteSearchState.Busy })
                g.SandboxSay("still routing: click again when the ghost is green");
            else if (fire && g.Constructs.Get(_lkPickEnd ? _lkBody : _lkPickBody) is { } pc)
            {
                var picked = _lkPicker;
                var pick = picked.Release();
                if (pick >= 0 && pick < _lkPickCount)
                {
                    if (!picked.Items[pick].Enabled)
                        g.SandboxSay(picked.Items[pick].Note); // (a greyed port: the reason)
                    else if (_lkPickEnd)
                    {
                        var keep = _lkCount;
                        if (_lkAutoRes is { State: RouteSearchState.Found } found && !LinkAutoTake(found))
                            _lkCount = keep;
                        var why = ConstructRoutes.Check(g.Constructs, pc, _lkType, _lkFrom, _lkFromPort, _lkParent, _lkParentSeg, _lkJunction, _lkNodes.AsSpan(0, _lkCount), _lkPickPart, _lkPickPorts[pick], tidy: true);
                        if (why != null)
                        {
                            _lkCount = keep;
                            g.SandboxSay(why);
                        }
                        else
                            LinkFinish(g, pc, _lkPickPart, _lkPickPorts[pick]);
                    }
                    else if (_lkPickIn[pick])
                        LinkStartAtInput(pc, _lkPickPart, _lkPickPorts[pick], _lkPickType[pick]);
                    else if (_lkRevBody != 0)
                        LinkFromInput(g, pc, _lkPickPart, _lkPickPorts[pick]);
                    else
                        LinkStart(pc, _lkPickPart, _lkPickPorts[pick], _lkPickType[pick]);
                }
            }
            return;
        }
        var w = _linkWheel;
        var onRoute = aimed && hit.RoutePlus1 > 0 && hit.RoutePlus1 <= hit.Body.RouteCount;
        _lkConvAim = _lkBody == 0 && w.Mode == LinkMode.Link && onRoute && hit.Body.Routes[hit.RoutePlus1 - 1].Type is RouteType.Conveyor or RouteType.Belt;
        LinkConveyorFrame(g, _lkConvAim ? hit.Body : null, _lkConvAim ? hit.RoutePlus1 - 1 : -1);
        if (aimed && !onRoute && w.Mode == LinkMode.Link)
        {
            CrashLog.Detail = "port markers";
            LinkPortMarkers(hit);
            CrashLog.Detail = "input";
        }
        // A world link under the crosshair: its look line, and the delete mode (Program.SandboxWorldLinks.cs).
        if (_lkBody == 0 && _lkMoveRoute < 0 && !onRoute && LinkWorldAimed(g, eye, dir, aimed, hit, fire, w.Mode) >= 0 && w.Mode != LinkMode.Link)
        {
            LinkHud(g);
            return;
        }
        if (w.Mode == LinkMode.Loom && _lkBody == 0)
        {
            LoomFrame(g, aimed, hit, onRoute, fire);
            return;
        }
        // The edit modes.
        if (w.Mode != LinkMode.Link && _lkBody == 0)
        {
            if (_lkMoveRoute >= 0 && g.Constructs.Get(_lkMoveBody) is { } mc && _lkMoveRoute < mc.RouteCount && _lkMoveNode < mc.Routes[_lkMoveRoute].Count)
            {
                _lkFree = Down(GameAction.FreeRouting); // (a moved node may sit on a device either way: the hint says so)
                if (_lkAdj == LinkAdjust.Move)
                {
                    LinkAdjustFrame(g, mc, 0);
                    LinkHud(g);
                    return;
                }
                // Moving a node: the preview from its neighbours to where it would go, checked with the server's rule.
                if (aimed && hit.Body == mc && !onRoute)
                {
                    RestPoint(hit, out var p, out var n);
                    var mt = mc.Routes[_lkMoveRoute].Type;
                    var moveLay = ConstructRoutes.Buryable(mt) ? ConstructRoutes.Lay : LinkLay.Near;
                    var moveLayWhy = ConstructRoutes.LaySurface(mc, mt, hit.Part, p, n, moveLay, out var ms, out var mn);
                    var at = moveLay == LinkLay.Near
                        ? ConstructRoutes.Snap(mc, mt, p, Vector3.Zero, p - n * ConstructRoutes.Radius(mt), n)
                        : ConstructRoutes.Snap(mc, mt, p, Vector3.Zero, ms, mn); // (in the wall or past it, as the tool's lay says)
                    if (ConstructTrays.Snap(mc, hit.Part, p, out var lane))
                        at = lane; // (a Cable Tray or Clamp: its lane)
                    var mk = HashCode.Combine(at, hit.Part, _lkMoveRoute, _lkMoveNode, mc.RouteCount, 1);
                    if (mk != _lkCheckKey)
                    {
                        _lkCheckKey = mk;
                        _lkCheckWhy = moveLayWhy ?? ConstructRoutes.CheckMove(mc, _lkMoveRoute, _lkMoveNode, at, (ushort)hit.Part);
                    }
                    _lkWhy = _lkCheckWhy;
                    RouteRender.PreviewBody = mc;
                    RouteRender.PreviewType = mc.Routes[_lkMoveRoute].Type;
                    RouteRender.PreviewWidth = 0f;
                    RouteRender.PreviewPts[0] = ConstructRoutes.Point(mc, _lkMoveRoute, _lkMoveNode - 1, out var s0);
                    RouteRender.PreviewSeg[0] = (byte)s0;
                    RouteRender.PreviewPts[1] = at;
                    RouteRender.PreviewSeg[1] = mc.Parts[hit.Part].Seg;
                    RouteRender.PreviewPts[2] = ConstructRoutes.Point(mc, _lkMoveRoute, _lkMoveNode + 1, out var s2);
                    RouteRender.PreviewSeg[2] = (byte)s2;
                    RouteRender.PreviewCount = 3;
                    RouteRender.PreviewOk = _lkWhy == null;
                    if (fire && _lkWhy != null)
                        LinkAdjustStart(g, mc, LinkAdjust.Move, at, n, (ushort)hit.Part, _lkWhy);
                    else if (fire)
                    {
                        ref var mr = ref mc.Routes[_lkMoveRoute];
                        g.SandboxSendRouteEdit(mc.Id, RouteEditOp.MoveNode, _lkMoveRoute, _lkMoveNode, mr.Source, mr.To, at, (ushort)hit.Part);
                        _lkMoveRoute = -1;
                    }
                }
                else
                    _lkWhy = null;
                if (Pressed(GameAction.Aim))
                    _lkMoveRoute = -1;
            }
            else if (fire && onRoute)
            {
                var c = hit.Body;
                var k = hit.RoutePlus1 - 1;
                ref var r = ref c.Routes[k];
                switch (w.Mode)
                {
                    case LinkMode.Delete:
                        g.SandboxSendRouteEdit(c.Id, RouteEditOp.Delete, k, 0, r.Source, r.To);
                        break;
                    case LinkMode.Move:
                        if (r.Count == 0)
                            g.SandboxSay("that link has no nodes to move");
                        else
                        {
                            // The node nearest the crosshair.
                            var best = float.MaxValue;
                            for (var i = 0; i < r.Count; i++)
                            {
                                var d = Vector3.DistanceSquared(ConstructRoutes.WorldPoint(c, k, i), hit.Point);
                                if (d < best)
                                {
                                    best = d;
                                    _lkMoveNode = i;
                                }
                            }
                            _lkMoveRoute = k;
                            _lkMoveBody = c.Id;
                            _lkMoveStamp = LinkStamp(c, 0, k, 0);
                        }
                        break;
                    case LinkMode.Reroute:
                        var type = r.Type;
                        var source = r.Source;
                        var port = r.Parent == CRoute.NoParent ? r.FromPort : (byte)255;
                        g.SandboxSendRouteEdit(c.Id, RouteEditOp.Delete, k, 0, r.Source, r.To);
                        LinkStart(c, source, port, type);
                        w.Mode = LinkMode.Link;
                        break;
                }
            }
            LinkHud(g);
            return;
        }
        // Routing.
        if (_lkBody != 0 && _lkWorld)
        {
            LinkWorldFrame(g, eye, dir, aimed, hit, fire); // (a world link: Program.SandboxWorldLinks.cs)
            return;
        }
        if (_lkBody != 0 && g.Constructs.Get(_lkBody) is { } rc)
        {
            _lkFree = Down(GameAction.FreeRouting);
            if (_lkType is RouteType.Chute or RouteType.Conveyor or RouteType.Belt && _lkAdj == LinkAdjust.None && Pressed(GameAction.Reload) && !_swallowClick)
            {
                // The grade the next segment is laid at (conveyor-inclines.md section 7: free in 5 degree steps, level, 20 or 40 degrees).
                ConstructRoutes.Grade = (ConstructRoutes.GradeMode)(((int)ConstructRoutes.Grade + 1) % 4);
                _lkCheckKey = 0;
            }
            if (ConstructRoutes.Buryable(_lkType) && _lkAdj == LinkAdjust.None && Pressed(GameAction.Reload) && !_swallowClick)
            {
                // Where the cable or pipe goes against the walls (ConstructRoutesWalls.cs): in them, on this side, on their far side.
                ConstructRoutes.Lay = ConstructRoutes.Lay switch { LinkLay.Wall => LinkLay.Near, LinkLay.Near => LinkLay.Far, _ => LinkLay.Wall };
                _lkCheckKey = 0;
            }
            LinkTail(rc, out var at, out var tailDir, out _);
            // The preview: the link so far, then the next point (a node on the surface, or the input that ends it).
            var n0 = LinkPreviewSoFar(rc);
            if (_lkAdj is LinkAdjust.Node or LinkAdjust.End)
            {
                LinkAdjustFrame(g, rc, n0);
                LinkHud(g);
                return;
            }
            _lkWhy = "aim at a surface or an input";
            var endPart = -1;
            byte endPort = 255;
            var ports = 0;
            Vector3 next = default, nrm = default;
            var toWorld = !aimed && WorldAim(eye, dir, aimed, hit, out _);
            if (aimed && hit.Body != rc && _lkType == RouteType.Data && _lkCount == 0 && _lkParent == CRoute.NoParent && !_lkFree && ConstructRoutes.IsInput(hit.Body.DefOf(hit.Part), RouteType.Data))
            {
                _lkWhy = null;
                if (fire)
                {
                    // (a straight data cable into another construct: milestone 3's wire between constructs)
                    g.SandboxSend(CActKind.Wire, body: rc.Id, part: (ushort)_lkFrom, socket: (ushort)hit.Part, body2: hit.Body.Id);
                    LinkReset();
                    return;
                }
            }
            else if (aimed && hit.Body != rc || toWorld)
            {
                // Off the construct: the first click there makes it a world link (board item wl01), whose nodes go on the ground, walls and any construct.
                _lkWhy = LinkWorldRefusal();
                if (fire && _lkWhy == null)
                {
                    LinkGoWorld(rc);
                    LinkWorldFrame(g, eye, dir, aimed, hit, fire);
                    return;
                }
                if (_lkWhy == null)
                    _lkWhy = "a node off this construct makes it a world link";
            }
            else if (aimed && !onRoute)
            {
                RestPoint(hit, out var p, out nrm);
                var d = hit.Body.DefOf(hit.Part);
                // (free routing: a device is just a surface, its port highlight hidden)
                // (a shaft aimed at a wheel means the wheel's suspension: its Drive in is what takes it)
                var aimPart = _lkType == RouteType.Shaft && d.Role == PartRole.Wheel && !_lkFree && rc.SuspensionOf(hit.Part) is >= 0 and var wheelOn ? wheelOn : hit.Part;
                var input = ConstructRoutes.ClickEnds(rc, _lkType, _lkFrom, _lkParent, aimPart, _lkFree, _lkFromPort);
                if (_lkFree)
                    ConstructRender.AimPart = -1;
                if (input)
                {
                    endPart = aimPart;
                    d = rc.DefOf(aimPart);
                    ports = NearestPort(rc, endPart, p, out endPort, input: true);
                    next = ConstructRoutes.LivePort(rc, endPart, endPort, _lkType);
                }
                string? layWhy = null;
                if (!input)
                {
                    // (in the wall: the node goes in its middle; on the far side: past its far face. ConstructRoutesWalls.cs)
                    layWhy = ConstructRoutes.LaySurface(rc, _lkType, hit.Part, p, nrm, LinkLayNow, out var ls, out var ln);
                    next = ConstructRoutes.Snap(rc, _lkType, at, tailDir, ls, ln);
                }
                    if (hit.Body == rc && ConstructTrays.Snap(rc, hit.Part, p, out var lane))
                        next = lane; // (a Cable Tray or Clamp: its lane)
                // (checked again only when the candidate changes: the reasons are made once, not every frame)
                var ck = HashCode.Combine(next, endPart, endPort, _lkCount, hit.Part, (int)_lkType, rc.RouteCount, (int)LinkLayNow);
                if (ck != _lkCheckKey)
                {
                    _lkCheckKey = ck;
                    _lkCheckWhy = input
                        ? ports == 0 ? $"every port of the {d.Name} is taken" : ConstructRoutes.Check(g.Constructs, rc, _lkType, _lkFrom, _lkFromPort, _lkParent, _lkParentSeg, _lkJunction, _lkNodes.AsSpan(0, _lkCount), endPart, endPort, checkFrom: _lkCount, tidy: true)
                        : layWhy ?? ConstructRoutes.OpenPath(rc, _lkType, _lkFrom, _lkFromPort, _lkParent, _lkParentSeg, _lkJunction, _lkNodes.AsSpan(0, _lkCount), next, hit.Part);
                }
                _lkWhy = _lkCheckWhy;
                RouteRender.PreviewPts[n0] = next;
                RouteRender.PreviewSeg[n0++] = rc.Parts[hit.Part].Seg;
            }
            RouteRender.PreviewCount = n0;
            RouteRender.PreviewOk = _lkWhy == null;
            // Auto-routing (Program.SandboxAutoRoute.cs): an input gets the route round the parts, a spot past a wall too.
            CrashLog.Detail = "auto route";
            if (endPart >= 0 && ports > 0)
                LinkAutoInput(g, rc, eye, at, endPart, endPort, _lkCheckWhy, n0 - 1);
            else if (endPart < 0 && aimed && hit.Body == rc && !onRoute)
                LinkAutoSpot(g, rc, next, hit.Part, _lkCheckWhy, n0 - 1);
            CrashLog.Detail = "input";
            if (fire && aimed && hit.Body == rc && !onRoute)
            {
                var auto = _lkAutoRes;
                if (auto is { State: RouteSearchState.Found } && endPart < 0)
                {
                    // (a spot past a wall: the route to it, and the spot is its last node)
                    if (LinkAutoTake(auto))
                        _lkNormals[_lkCount - 1] = nrm;
                }
                else if (auto is { State: RouteSearchState.Found } && ports == 1 && !LinkAutoOff)
                    LinkAutoFinish(g, rc, auto, endPart, endPort);
                else if (auto == null && endPart >= 0 && ports == 1 && _lkWhy == null && !LinkAutoOff)
                    LinkFinish(g, rc, endPart, endPort); // (the straight line: a one-port input has nothing to pick)
                else if (auto is { State: RouteSearchState.Found or RouteSearchState.Busy })
                {
                    // (several ports, or the search still on: the picker names them, and its ghost follows the port)
                    if (!OpenPicker(rc, endPart, end: true, next))
                        g.SandboxSay($"no port of the {rc.DefOf(endPart).Name} takes a {ConstructRoutes.Name(_lkType)}");
                }
                else if (_lkWhy != null && endPart < 0 && _lkCount < Construct.MaxNodesPerRoute)
                    LinkAdjustStart(g, rc, LinkAdjust.Node, next, nrm, (ushort)hit.Part, _lkWhy); // (hold to adjust the red node)
                else if (_lkWhy != null && endPart >= 0 && ports > 0 && _lkCount > 0)
                {
                    // (hold to adjust the input end: its last node moves along the normal it was placed on)
                    _lkAdjEnd = endPart;
                    _lkAdjEndPort = endPort;
                    _lkAdjPorts = ports;
                    LinkAdjustStart(g, rc, LinkAdjust.End, _lkNodes[_lkCount - 1].Pos, _lkNormals[_lkCount - 1], _lkNodes[_lkCount - 1].Host, _lkWhy);
                }
                else if (_lkWhy != null)
                    g.SandboxSay(_lkWhy);
                else if (endPart >= 0)
                {
                    // (the old flow's picker, even for one port: it names the port and a click confirms it)
                    if (!OpenPicker(rc, endPart, end: true, next))
                        g.SandboxSay($"no port of the {rc.DefOf(endPart).Name} takes a {ConstructRoutes.Name(_lkType)}");
                }
                else
                {
                    _lkNormals[_lkCount] = nrm;
                    _lkNodes[_lkCount++] = new CRouteNode { Pos = next, Host = (ushort)hit.Part };
                    BuildSounds.Play(BuildSound.LinkNode, default);
                }
            }
            if (Pressed(GameAction.Aim))
            {
                if (_lkCount > 0)
                    _lkCount--;
                else
                    LinkReset();
            }
            LinkHud(g);
            return;
        }
        // Nothing routed yet: LMB on an output starts one, on a link of the same type branches off it.
        if (_lkRevBody != 0)
        {
            // An input picked first: the next click names the device it comes from.
            if (fire && aimed)
            {
                var c = hit.Body;
                if (onRoute)
                    g.SandboxSay($"{SandboxKeys.Fire} the device the link comes from (a button, a lever...), not a link");
                else if (c.Id != _lkRevBody)
                    g.SandboxSay("the control must be on the same construct as what it works");
                else
                {
                    RestPoint(hit, out var p, out _);
                    _lkPickBody = c.Id;
                    if (!OpenPicker(c, hit.Part, end: false, p))
                        g.SandboxSay($"the {c.DefOf(hit.Part).Name} has no free {ConstructRoutes.Name(_lkRevType)} output");
                }
            }
            if (Pressed(GameAction.Aim))
                LinkReset();
            LinkHud(g);
            return;
        }
        if (fire && aimed)
        {
            var c = hit.Body;
            if (onRoute)
            {
                var k = hit.RoutePlus1 - 1;
                ref var r = ref c.Routes[k];
                if (r.Type == RouteType.Shaft && ConstructRoutes.ShaftJunctionNeedsTBox)
                    g.SandboxSay("a drive shaft branches only through a T gearbox");
                else
                {
                    // The junction: the nearest point on that segment (rest frame), on the 1 cm grid.
                    var a = ConstructRoutes.Point(c, k, hit.RouteSeg - 1, out var sa);
                    var b = ConstructRoutes.Point(c, k, hit.RouteSeg, out _);
                    c.WorldFrame(sa, out var q, out var t);
                    var local = Vector3.Transform(hit.Point - t, Quaternion.Conjugate(q));
                    Geometry.ClosestSegmentSegment(a, b, local, local, out var on, out _);
                    _lkBody = c.Id;
                    _lkFrom = -1;
                    _lkFromPort = 255;
                    _lkParent = k;
                    _lkParentSeg = hit.RouteSeg;
                    _lkJunction = ConstructWorld.Quantise(on);
                    _lkCount = 0;
                    _lkType = r.Type; // (a branch takes the link's type)
                    _lkLabel = $"{Cap(ConstructRoutes.Name(r.Type))}, branching off a link";
                    _lkStamp = LinkStamp(c, -1, k, hit.RouteSeg);
                }
            }
            else
            {
                // The picker names all of the device's ports (every type, in and out); the port picked gives the link's type.
                var d = c.DefOf(hit.Part);
                RestPoint(hit, out var p, out _);
                _lkPickBody = c.Id;
                if (!OpenPicker(c, hit.Part, end: false, p))
                    g.SandboxSay(ConstructRoutes.AllPorts(c, hit.Part, _lkAll) == 0
                        ? $"a {d.Name} has no link ports"
                        : $"every port of the {d.Name} is taken");
            }
        }
        if (Pressed(GameAction.Aim) && aimed && !onRoute)
            g.SandboxSend(CActKind.Unwire, body: hit.Body.Id, part: (ushort)hit.Part);
        if (aimed && !onRoute && Pressed(GameAction.Reload))
            g.SandboxSend(CActKind.Setting, body: hit.Body.Id, part: (ushort)hit.Part);
        LinkHud(g);
    }

    private static ushort _lkPickBody;
    private static int _lkCheckKey;
    private static string? _lkCheckWhy;

    /// <summary>The linking tool's HUD line (remade only when what it says changes).</summary>
    // ---- A conveyor's size (ConstructConveyor.cs): aimed at one with the linking tool, the wheel sets its width, Ctrl+wheel its height ----

    private static bool _lkConvAim;
    private static double _lkConvScroll, _lkConvAt;
    private static ushort _lkConvBody;
    private static int _lkConvRoute = -1, _lkConvW, _lkConvH, _lkConvSentW, _lkConvSentH;
    private static string _lkConvHud = "";
    private static long _lkConvHudKey = -1;

    /// <summary>
    /// A frame aimed at conveyor <paramref name="k"/> of <paramref name="c"/> (null: none): the wheel's steps (its width: a conveyor has
    /// one size, user 2026-11-11), the fit key (the widest its ends and turns allow), the HUD line, the bed drawn at the new width at
    /// once, and the size sent once the wheel has rested 0.4 s (the fit key sends it at once).
    /// </summary>
    private static void LinkConveyorFrame(Game g, Construct? c, int k)
    {
        var now = ConstructConveyor.Clock;
        if (_lkConvRoute >= 0 && (c == null || c.Id != _lkConvBody || k != _lkConvRoute))
        {
            LinkConveyorSend(g);
            _lkConvRoute = -1;
        }
        if (c == null)
        {
            _lkConvScroll = 0;
            RouteRender.SizeBody = null;
            RouteRender.SizeRoute = -1;
            return;
        }
        ref var r = ref c.Routes[k];
        if (_lkConvRoute < 0)
        {
            (_lkConvBody, _lkConvRoute, _lkConvW, _lkConvH) = (c.Id, k, r.ConvW, r.ConvH);
            (_lkConvSentW, _lkConvSentH) = (_lkConvW, _lkConvH);
        }
        else if (_lkConvW == _lkConvSentW && r.ConvW != _lkConvSentW && now - _lkConvAt > 1.0)
            (_lkConvW, _lkConvSentW) = (r.ConvW, r.ConvW); // (another player's change, or the server's word)
        var steps = (int)_lkConvScroll;
        _lkConvScroll -= steps;
        var belt = r.Type == RouteType.Belt; // (a bulk belt: 0.3 to 3 m in 10 cm steps, BulkBelts.cs; its load is loose, so its ends don't bound it)
        int mw = BulkBelts.MaxWidthCm;
        if (!belt)
        {
            ConstructRoutes.ConveyorMax(c, k, out var cw, out _);
            mw = cw;
        } // (no wider than its ends take and its turns leave room for)
        if (steps != 0)
        {
            _lkConvW = belt ? Math.Clamp(_lkConvW + steps * BulkBelts.StepWidthCm, BulkBelts.MinWidthCm, mw) : Math.Clamp(_lkConvW + steps * ConstructConveyor.StepCm, ConstructConveyor.MinSizeCm, mw);
            _lkConvAt = now;
        }
        if (Pressed(GameAction.Reload) && !_swallowClick)
        {
            _lkConvW = mw; // (fit: the widest it may be)
            _lkConvAt = now - 1;
        }
        if (now - _lkConvAt > 0.4)
            LinkConveyorSend(g);
        RouteRender.SizeBody = c;
        RouteRender.SizeRoute = k;
        RouteRender.SizeW = _lkConvW / 100f;
        var key = (long)(uint)_lkConvW | (long)mw << 16 | (long)SandboxKeys.Stamp << 32 | (belt ? 1L << 62 : 0);
        if (key != _lkConvHudKey && belt)
        {
            _lkConvHudKey = key;
            _lkConvHud = $"Bulk belt {_lkConvW / 100f:0.0} m wide (max {mw / 100f:0.0} m), {BulkBelts.Speed(_lkConvW):0.0} m/s, {BulkBelts.UnitsPerSecond(_lkConvW, RecyclingTable.Current.IdOf("iron ore")):0} iron ore a second - wheel: width, {SandboxKeys.Reload}: widest";
        }
        else if (key != _lkConvHudKey)
        {
            _lkConvHudKey = key;
            _lkConvHud = $"Conveyor {_lkConvW / 100f:0.00} m wide (max {mw / 100f:0.00} m) - wheel: width, {SandboxKeys.Reload}: widest";
        }
    }

    private static void LinkConveyorSend(Game g)
    {
        if (_lkConvRoute < 0 || _lkConvW == _lkConvSentW || g.Constructs.Get(_lkConvBody) is not { } c || _lkConvRoute >= c.RouteCount)
            return;
        ref var r = ref c.Routes[_lkConvRoute];
        g.SandboxSendRouteEdit(c.Id, RouteEditOp.Size, _lkConvRoute, 0, r.Source, r.To, new Vector3(_lkConvW / 100f, r.ConvH / 100f, 0)); // (the height is unused: sent as it is)
        (_lkConvSentW, _lkConvSentH) = (_lkConvW, _lkConvH);
    }

    private const int NoGrade = 999;

    /// <summary>The grade of the next segment the preview shows (whole degrees), for a chute or a conveyor being routed by hand; else <see cref="NoGrade"/>.</summary>
    private static int LinkGrade()
    {
        if (_lkBody == 0 || _lkFree || _lkType is not (RouteType.Chute or RouteType.Conveyor or RouteType.Belt) || _linkWheel.Mode != LinkMode.Link || RouteRender.PreviewCount < 2)
            return NoGrade;
        var d = RouteRender.PreviewPts[RouteRender.PreviewCount - 1] - RouteRender.PreviewPts[RouteRender.PreviewCount - 2];
        var len = d.Length();
        return len < 1e-3f ? NoGrade : (int)MathF.Round(MathF.Asin(Math.Clamp(d.Y / len, -1f, 1f)) * 180f / MathF.PI);
    }

    private static void LinkHud(Game g)
    {
        var w = _linkWheel;
        if (_lkConvAim)
        {
            g.SandboxWireFrom = _lkConvHud;
            _lkHudKey = -1;
            return;
        }
        var grade = LinkGrade();
        var key = (long)(grade + 128) << 56 ^ (long)ConstructRoutes.Grade << 60 ^ (long)_lkType ^ ((long)w.Mode << 12) ^ ((long)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_lkLabel) << 3) ^ ((long)_lkCount << 16) ^ ((long)_lkBody << 24) ^ (w.Highlight ? 1L << 50 : 0)
                  ^ ((long)(_lkWhy?.GetHashCode() ?? 0) << 20) ^ (_lkMoveRoute >= 0 ? 1L << 51 : 0) ^ ((long)g.SandboxWheelKey.GetHashCode() << 32)
                  ^ (_lkFree ? 1L << 53 : 0) ^ ((long)_lkAdj << 54) ^ ((long)(_lkAdjCm & 0xff) << 40) ^ ((long)_settings.Bind(GameAction.FreeRouting) << 8) ^ (_lkWorld ? 1L << 49 : 0) ^ ((long)LoomHudKey << 4) ^ ((long)LinkLayNow << 46) ^ ((long)System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(_lkRevLabel) << 28) ^ ((long)_lkRevBody << 38);
        if (key == _lkHudKey)
        {
            g.SandboxWireFrom = _lkHud;
            return;
        }
        _lkHudKey = key;
        var type = _lkLabel.Length > 0 ? _lkLabel : Cap(ConstructRoutes.Name(_lkType));
        if (_lkWorld)
            type = $"{type} (world link)"; // (off its construct: Program.SandboxWorldLinks.cs)
        var free = Keybinds.NameOf(_settings, GameAction.FreeRouting);
        var why = _lkWhy != null ? $" - {_lkWhy}" : "";
        if (_lkBody != 0 && !_lkWorld && ConstructRoutes.Buryable(_lkType))
            why = $", {ConstructRoutes.LayName(LinkLayNow)} ({SandboxKeys.Reload}: change){why}";
        if (grade != NoGrade)
            why = $", next {(grade > 0 ? "+" : "")}{grade} deg (grade {ConstructRoutes.GradeName(ConstructRoutes.Grade)}, {SandboxKeys.Reload}: change){why}";
        var (fire, aim) = (SandboxKeys.Fire, SandboxKeys.Aim);
        _lkHud = _lkAdj != LinkAdjust.None
            ? $"Node {(_lkAdjCm > 0 ? "+" : "")}{_lkAdjCm} cm: scroll (Ctrl: 5 cm), release {fire} on green: place, {aim}: cancel{why}"
            : w.Mode != LinkMode.Link
                ? w.Mode == LinkMode.Loom ? LoomHud
                : _lkMoveRoute >= 0 ? $"Move node: {fire}: place (red: hold to adjust), {aim}: let go{why}" : $"{Cap(w.ModeName)}: {fire} a link"
                : _lkBody == 0 && _lkRevBody != 0
                    ? $"{Cap(ConstructRoutes.Name(_lkRevType))} into {_lkRevLabel}: {fire} the device it comes from (a button, a lever...), {aim} or Esc: cancel"
                : _lkBody == 0
                    ? $"{(w.Highlight ? "Highlight all: " : "")}{fire} a device or a link, {aim}: cut wires, {SandboxKeys.Reload}: setting, hold {SandboxKeys.Sprint}: every port"
                    : _lkFree
                        ? $"Free routing: {fire}: node, release {free} to end at an input{why}"
                        : $"{type}, {_lkCount} node{(_lkCount == 1 ? "" : "s")}: {fire} the input (the route is found for you) or a node (red: hold to adjust), {free}: free routing, {aim} or Backspace: undo, Esc: cancel{why}";
        g.SandboxWireFrom = _lkHud;
    }

    // ---- Self-test seam (the linking tool's real per-frame input, driven by "Link auto type") ------------------

    /// <summary>One frame of the linking tool's input with LMB (<paramref name="fire"/>) / RMB pressed this frame, aimed at <paramref name="hit"/>.</summary>
    internal static void LinkTestFrame(Game g, ref SandboxHand h, in ConstructHit hit, bool fire, bool aim = false)
    {
        _swallowClick = false;
        _prev[(int)GameAction.Fire] = false;
        _prev[(int)GameAction.Aim] = false;
        _down[(int)GameAction.Fire] = fire;
        _down[(int)GameAction.Aim] = aim;
        LinkAutoOff = !LinkTestAuto;
        var dir = Vector3.Normalize(hit.Point - g.Local!.Position + new Vector3(0, 0.001f, 0));
        SandboxLinkerFrame(g, g.Local!, ref h, hit.Point - dir * 1.5f, dir, true, hit);
        LinkAutoOff = false;
        _down[(int)GameAction.Fire] = false;
        _down[(int)GameAction.Aim] = false;
    }

    internal static RadialMenu LinkTestPicker => _lkPicker;
    internal static int LinkTestMarkers => _lkMarkN;

    /// <summary>The tool's ImGui pass (port markers, the picker, the adjust text), as the match HUD draws it.</summary>
    internal static void LinkTestDraw() => DrawLinkWheelInMatch();
    internal static int LinkTestPickCount => _lkPickCount;
    internal static bool LinkTestPickIn(int i) => i >= 0 && i < _lkPickCount && _lkPickIn[i]; // (an input: picking it starts the link from the other end)
    internal static RouteType LinkTestType => _lkType;
    internal static string LinkTestLabel => _lkLabel;
    internal static bool LinkTestRouting => _lkBody != 0;
    internal static int LinkTestParent => _lkParent;
    internal static SandboxLinkWheel LinkTestWheel => _linkWheel;

    /// <summary>Points the open picker at option <paramref name="i"/>.</summary>
    internal static void LinkTestHover(int i)
    {
        var a = RadialMenu.SegmentAngle(i, _lkPicker.Items.Length);
        _lkPicker.Move(new Vector2(MathF.Sin(a), -MathF.Cos(a)) * 40f - _lkPicker.Pointer, 0f);
    }

    /// <summary>A frame with the linking tool put away (the real per-frame hook), then one with it taken out.</summary>
    internal static void LinkTestPutAway(Game g)
    {
        LinkToolOut(g, true); // (put away: it was out, with the mode it has now)
        LinkToolOut(g, false);
    }
    internal static void LinkTestTakeOut(Game g) => LinkToolOut(g, true);

    internal static void LinkTestReset()
    {
        LinkReset();
        _linkWheel.ResetMode();
    }
}
