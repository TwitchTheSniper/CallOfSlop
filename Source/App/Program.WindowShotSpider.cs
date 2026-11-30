using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The window tool's Spider verbs (walking any surface, ConstructRideCling.cs): after "shellpod setup" and "shellpod drop big", "spider
/// chair" (the use key on the Shell Control Chair of the Spider's channel: the host stands by it first, a client after the host's
/// "spider bring"), "spider drive SPEED TURN" (host, a test state: the ship the Spider rides driven along its nose at SPEED m/s, turning
/// TURN rad/s, hovering; "spider drive 0 0" stops), "spider burn G SECS" (host, a test state: that ship accelerates G felt g for SECS s
/// straight away from the Spider's feet, pulling it off its face) and "spider state" (every Spider as this peer has it: its body, its
/// face by the ship's own up, grip state, legs lost, felt pull).
/// </summary>
public static partial class Program
{
    private static void WsSpider(Game g, Player me, string arg)
    {
        var w = g.Constructs;
        var words = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var sub = words.Length > 0 ? words[0].ToLowerInvariant() : "state";
        var ci = System.Globalization.CultureInfo.InvariantCulture;
        float Num(int i, float d) => words.Length > i && float.TryParse(words[i], ci, out var v) ? v : d;
        Player? Spider() => me.InShell && ShellFrames.Clings(me.ShellFrame) ? me : g.Players.Values.FirstOrDefault(o => o.InShell && ShellFrames.Clings(o.ShellFrame));
        switch (sub)
        {
            case "chair":
            case "bring" when g.IsServer:
            {
                Construct? chair = null;
                var spiderCh = -1;
                foreach (var b in w.Bodies)
                    if (b.PartCount > 0 && b.Parts[0].D.ShellBody && ShellFrames.Clings(ShellFrames.FrameOf(b.Parts[0].D)))
                        spiderCh = ConstructShell.ChannelOf(b.Parts[0]);
                foreach (var b in w.Bodies)
                    if (b.PartCount == 1 && b.Parts[0].D.Name == "Shell Control Chair" && ConstructShell.ChannelOf(b.Parts[0]) == spiderCh)
                        chair = b;
                if (chair == null)
                {
                    WsFail($"spider {sub}: no Spider Shell or no Shell Control Chair on its channel ({spiderCh}): run \"shellpod setup\" first");
                    return;
                }
                var feet = ConstructEdits.SeatFeet(chair, 0);
                if (sub == "bring")
                {
                    foreach (var o in g.Players.Values)
                        if (o != me)
                            o.Teleport(feet + GravityFrames.UpAt(feet) * 0.1f + new Vector3(0.8f, 0, 0));
                    WsSay($"spider bring: the others to chair {chair.Id} (channel {spiderCh})");
                    return;
                }
                if (g.IsServer)
                {
                    WsEyeTo(g, me, feet + GravityFrames.UpAt(feet) * 1.3f);
                    WsLook(g, me.Eye, feet);
                }
                me.NoclipWanted = false;
                g.NoclipShot = false;
                g.SandboxSend(CActKind.Use, body: chair.Id, part: 0);
                WsSay($"spider chair: asked to sit in chair {chair.Id} (channel {spiderCh})");
                _wsWait = 10;
                return;
            }
            case "drive" when g.IsServer:
            case "burn" when g.IsServer:
            {
                var sp = Spider();
                var body = sp != null && w.Get(sp.Sim.RideBody) is { } rb ? rb : w.Get(Game.SpiderTest.Body);
                if (body == null)
                {
                    WsFail($"spider {sub}: no Spider aboard a construct");
                    return;
                }
                ref var t = ref Game.SpiderTest;
                if (t.Body != body.Id)
                {
                    ConstructEdits.Unfreeze(w, body);
                    body.Pinned = false;
                    body.Dirty = true;
                    body.Pos += GravityFrames.UpAt(body.Pos) * 1f;
                    t = default;
                    t.Body = body.Id;
                }
                if (sub == "drive")
                {
                    (t.Speed, t.Turn) = (Num(1, 3f), Num(2, 0f));
                    WsSay(string.Create(ci, $"spider drive: body {body.Id} at {t.Speed} m/s, {t.Turn} rad/s"));
                    return;
                }
                var gs = Num(1, 5f);
                var away = sp != null && sp.Sim.RideUpW != Vector3.Zero ? Vector3.Normalize(sp.Sim.RideUpW) : GravityFrames.UpAt(body.Pos);
                t.Burn = -away * (gs * ShipGravity.G / ShipGravity.FeltPerMover); // (the ship goes the way the Spider's feet point: it feels the pull off its face)
                t.BurnTicks = (int)(Num(2, 1f) * World.TickRate);
                WsSay(string.Create(ci, $"spider burn: body {body.Id}, {gs} g for {t.BurnTicks} ticks, away from the Spider's face (its up {away:0.00})"));
                return;
            }
            case "state":
            {
                var any = false;
                foreach (var p in g.Players.Values)
                {
                    if (!p.InShell || !ShellFrames.Clings(p.ShellFrame))
                        continue;
                    any = true;
                    var c = w.Get(p.Sim.RideBody);
                    var face = "none";
                    if (c != null && p.Sim.RideUp != Vector3.Zero)
                    {
                        var d = Vector3.Dot(Vector3.Normalize(p.Sim.RideUp), ConstructRide.UpFor(c, Vector3.UnitY));
                        face = d > 0.7f ? "floor" : d < -0.7f ? "ceiling" : "wall";
                    }
                    var felt = p.Sim.RideFeltOn ? p.Sim.RideFelt.Length() / ShipGravity.G : 0f;
                    var away = p.Sim.RideFeltOn && p.Sim.RideUp != Vector3.Zero ? Vector3.Dot(p.Sim.RideFelt, Vector3.Normalize(p.Sim.RideUp)) / ShipGravity.G : 0f;
                    WsSay(string.Create(ci, $"spider state: player {p.Id}{(p == me ? " (me)" : "")}: body {p.Sim.RideBody}{(c != null ? $" at {c.Vel.Length():0.0} m/s" : "")}, face {face} (up {p.Sim.RideUp:0.00}), grounded {p.Sim.Grounded}, torn {(p.Sim.Cling & ConstructRide.ClingTorn) != 0}, legs lost {ConstructRide.LegsLost(p.Sim)}, felt {felt:0.00} g ({away:0.00} g off the face), local {p.Sim.RideLocal:0.00}, eye {Vector3.Distance(p.Eye, p.Position):0.00} m, speed {p.Sim.RideVel.Length():0.00} m/s"));
                }
                if (!any)
                    WsSay("spider state: nobody in a Spider");
                return;
            }
            default:
                WsFail($"spider: \"{arg}\" (chair, bring, drive SPEED TURN, burn G SECS, state)");
                return;
        }
    }
}
