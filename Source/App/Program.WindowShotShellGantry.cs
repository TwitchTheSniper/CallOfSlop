using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The window tool's Shell Gantry verbs (ConstructGantry.cs): "shellgantry setup [SHELL]" (host) stands a gantry 9 m ahead facing the
/// player (pinned, the table too; the shell loose), a Shell Parts Table behind its rear frame with a Plated Head and two Runner Legs on it, a shell (default the Robot Shell)
/// in its bay and a Shell Control Chair 3 m to the player's right; "shellgantry fit SLOT MODULE" asks the nearest gantry for a swap through the panel's own message (either peer);
/// "shellgantry tip" (host, a test state) lays the bay's shell on its side where it stands, as a fallen one lies;
/// "shellgantry kit SLOT MODULE" (host, a test state) fits the worn shell's slot at once; "shellgantry state" says what this peer sees: the jobs, the bay's shell and its modules, the table, and this player's worn kit.
/// </summary>
public static partial class Program
{
    private static void WsShellGantry(Game g, Player me, string arg)
    {
        var w = g.Constructs;
        var words = arg.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
        var sub = words.Length > 0 ? words[0].ToLowerInvariant() : "state";
        var rest = words.Length > 1 ? words[1] : "";
        switch (sub)
        {
            case "setup" when g.IsServer:
            {
                if (ConstructParts.Find("Shell Gantry") is not { } gd || ConstructParts.Find("Shell Parts Table") is not { } td
                    || ConstructParts.Find(rest.Length > 0 ? rest : "Robot Shell") is not { ShellBody: true } sd)
                {
                    WsFail("shellgantry setup: a part is missing (Shell Gantry, Shell Parts Table, the shell)");
                    return;
                }
                var yaw = me.Yaw + MathF.PI;
                var fwd = new Vector3(MathF.Sin(me.Yaw), 0, -MathF.Cos(me.Yaw));
                var at = me.Position + fwd * 9;
                at.Y = World.Map.GroundHeight(at.X, at.Z);
                if (ConstructBuild.PlaceNew(w, gd, at, yaw) is not { } gc)
                {
                    WsFail("shellgantry setup: the gantry wasn't placed");
                    return;
                }
                gc.Pinned = true; // (pinned, not frozen: a frozen body is drawn icy and outlined)
                gc.Rebuild();
                Freeform.PartWorld(gc, 0, out var gp, out var gr);
                var tc = ConstructBuild.PlaceNew(w, td, new FreePlacement { Pos = gp + Vector3.Transform(new Vector3(0, 0.01f, 3.7f), gr), Rot = gr * Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathF.PI / 2) });
                var sc = ConstructBuild.PlaceNew(w, sd, new FreePlacement { Pos = gp + Vector3.Transform(new Vector3(0, 0.09f, 0), gr), Rot = gr });
                foreach (var c in new[] { tc, sc })
                    if (c != null)
                    {
                        c.Pinned = c == tc; // (the shell stands loose, as one walked in and left)
                        c.Rebuild();
                        w.StructureDirty.Add(c.Id);
                    }
                w.StructureDirty.Add(gc.Id);
                if (ConstructParts.Find("Shell Control Chair") is { } cd)
                {
                    var side = new Vector3(MathF.Cos(me.Yaw), 0, MathF.Sin(me.Yaw));
                    var ca = me.Position + side * 3;
                    ca.Y = World.Map.GroundHeight(ca.X, ca.Z);
                    if (ConstructBuild.PlaceNew(w, cd, ca, me.Yaw) is { } cc)
                    {
                        cc.Frozen = true;
                        cc.Rebuild();
                        w.StructureDirty.Add(cc.Id); // (a chair to wake in the shell from: "sit Shell Control Chair")
                    }
                }
                var put = 0;
                foreach (var n in new[] { "Shell Plated Head", "Shell Runner Leg", "Shell Runner Leg" })
                    if (tc != null && ConstructParts.Find(n) is { } md && w.RackPut(tc, 0, md))
                        put++;
                WsSay($"shellgantry setup: gantry {gc.Id}, table {tc?.Id ?? 0} ({put} modules on it), {sd.Name} {sc?.Id ?? 0}; table found by the gantry: {ConstructGantry.TableOf(w, gc, 0, out _) >= 0}; shell in the bay: {ConstructGantry.ShellIn(w, gc, 0)?.Id ?? 0}");
                return;
            }
            case "drive" when g.IsServer:
            {
                // (a test: the gantry and its shell loose, lifted 0.6 m, then the gantry driven as a ship; "drive 0 0" stops it)
                var p = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var speed = p.Length > 0 && float.TryParse(p[0], System.Globalization.CultureInfo.InvariantCulture, out var sv) ? sv : 3f;
                var turn = p.Length > 1 && float.TryParse(p[1], System.Globalization.CultureInfo.InvariantCulture, out var tv) ? tv : 0f;
                if (Nearest(g, me) is { } gc && (Game.GantryTestSpeed, Game.GantryTestTurn) == (0, 0))
                {
                    var sh = ConstructGantry.ShellIn(w, gc, gc.Gantries[0]);
                    foreach (var c in new[] { gc, sh })
                        if (c != null)
                        {
                            ConstructEdits.Unfreeze(w, c);
                            c.Pinned = false;
                            c.Dirty = true; // (anchored no more once it rebuilds)
                            c.Pos += Vector3.UnitY * 0.6f;
                            c.Wake();
                        }
                }
                (Game.GantryTestSpeed, Game.GantryTestTurn) = (speed, turn);
                WsSay(FormattableString.Invariant($"shellgantry drive: {speed} m/s, {turn} rad/s"));
                return;
            }
            case "fit":
            {
                var p = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var slot = p.Length > 0 ? Array.FindIndex(ShellFrames.Slots, s => s.Equals(p[0], StringComparison.OrdinalIgnoreCase)) : -1;
                var mod = p.Length > 1 ? Array.FindIndex(ShellFrames.Modules, m => m.Name.Equals(p[1], StringComparison.OrdinalIgnoreCase)) : -1;
                if (slot < 0 || mod < 0 || Nearest(g, me) is not { } gc)
                {
                    WsFail($"shellgantry fit SLOT MODULE: \"{rest}\" (or no gantry)");
                    return;
                }
                g.SandboxGantry(gc.Id, gc.Gantries[0], slot, mod);
                WsSay($"shellgantry fit: asked gantry {gc.Id} for a {ShellFrames.Modules[mod].Name} in the {ShellFrames.Slots[slot]}");
                return;
            }
            case "look": // "shellgantry look DIST,UP,BEARING [HEIGHT]": the eye DIST m from another player's shell, UP m over its middle, BEARING degrees round from its front (90: its right side), looking at the point HEIGHT m (default 0.9 x its size) over its feet
            {
                var n = rest.Split([',', ' '], StringSplitOptions.RemoveEmptyEntries);
                var v = new float[4];
                v[3] = float.NaN;
                if (n.Length < 3 || g.Players.Values.FirstOrDefault(o => o != me && o.InShell && o.Alive) is not { } who
                    || !n.Select((t, i) => i < 4 && float.TryParse(t, System.Globalization.CultureInfo.InvariantCulture, out v[i])).All(b => b))
                {
                    WsFail($"shellgantry look DIST,UP,BEARING [HEIGHT]: \"{rest}\" (and someone else in a shell)");
                    return;
                }
                var size = ShellFrames.ScaleOf(who);
                var at = who.Position + Vector3.UnitY * (float.IsNaN(v[3]) ? 0.9f * size : v[3]);
                var fwd = new Vector3(MathF.Sin(who.Yaw), 0, -MathF.Cos(who.Yaw));
                var right = new Vector3(MathF.Cos(who.Yaw), 0, MathF.Sin(who.Yaw));
                var b = v[2] * MathF.PI / 180;
                var eye = at + (fwd * MathF.Cos(b) + right * MathF.Sin(b)) * v[0] + Vector3.UnitY * v[1];
                g.NoclipShot = true;
                me.NoclipWanted = g.NoclipAllowed(me);
                WsEyeTo(g, me, eye);
                g.LookFrame = me.Position;
                var d = Vector3.Normalize(at - me.Eye);
                (g.LookYaw, g.LookPitch) = (MathF.Atan2(d.X, -d.Z), MathF.Asin(Math.Clamp(d.Y, -1f, 1f)));
                _wsWait = 3;
                return;
            }
            case "waitworn": // "shellgantry waitworn [STANCE]": the script waits (up to 180 s) until another player wears a shell (and, given one, stands, crouches or lies prone)
            {
                var want = rest.Trim().ToLowerInvariant();
                var ok = g.Players.Values.Any(o => o != me && o.InShell && o.Alive && (want.Length == 0 || o.RenderStance.ToString().Equals(want, StringComparison.OrdinalIgnoreCase)));
                if (!ok && _wsWaitWornFrames++ < 180 * 60)
                {
                    _wsQueue.EnqueueFront("shellgantry waitworn " + want);
                    _wsWait = 30;
                }
                else
                {
                    if (!ok)
                        WsSay("shellgantry waitworn: nobody else came into a shell" + (want.Length > 0 ? " " + want : ""));
                    _wsWaitWornFrames = 0;
                }
                return;
            }
            case "clean": // "shellgantry clean": this window's pictures without name tags and the bars over heads (a test state for look reviews; play keeps both)
                _settings.NameTags = NameTagMode.Off;
                PlayerRig.HideBars = true;
                WsSay("shellgantry clean: name tags and health bars off in this window");
                return;
            case "tip" when g.IsServer: // "shellgantry tip": host, a test state: the bay's shell on its right side, its feet where they were (the clamp lifts it upright)
            {
                if (Nearest(g, me) is not { } gc || ConstructGantry.ShellIn(w, gc, gc.Gantries[0]) is not { } sh || sh.HeldBy != 0)
                {
                    WsFail("shellgantry tip: no loose shell in the nearest gantry's bay");
                    return;
                }
                var feet = sh.ToWorld(sh.Parts[0].Pos);
                Freeform.PartWorld(gc, gc.Gantries[0], out _, out var gr);
                var rot = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(Vector3.Transform(Vector3.UnitZ, gr), -MathF.PI / 2) * sh.Rot);
                var size = ShellFrames.Of(ShellFrames.FrameOf(sh.Parts[0].D)).Scale;
                sh.Rot = rot;
                sh.Pos = feet + Vector3.Transform(new Vector3(0, 0.25f * size, 0), gr) - Vector3.Transform(sh.Parts[0].Pos, rot); // (its side's width off the floor)
                (sh.PrevPos, sh.PrevRot) = (sh.Pos, sh.Rot);
                sh.Vel = sh.AngVel = Vector3.Zero;
                sh.Wake();
                WsSay($"shellgantry tip: shell {sh.Id} laid on its side");
                return;
            }
            case "kit" when g.IsServer: // "shellgantry kit [other] SLOT MODULE": host, a test state: the worn shell's slot (another player's: other) holds that module at once (no gantry), every peer told
            {
                if (rest.StartsWith("other ", StringComparison.OrdinalIgnoreCase))
                {
                    rest = rest[6..];
                    me = g.Players.Values.FirstOrDefault(o => o != me && o.InShell) ?? me;
                }
                var p = rest.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
                var slot = p.Length > 0 ? Array.FindIndex(ShellFrames.Slots, s => s.Equals(p[0], StringComparison.OrdinalIgnoreCase)) : -1;
                var mod = p.Length > 1 ? Array.FindIndex(ShellFrames.Modules, m => m.Name.Equals(p[1], StringComparison.OrdinalIgnoreCase)) : -1;
                if (slot < 0 || mod < 0 || !me.InShell || ShellFrames.Modules[mod].Slot != ShellFrames.SlotKind(me.ShellFrame, slot))
                {
                    WsFail($"shellgantry kit SLOT MODULE: \"{rest}\" (worn: {me.InShell})");
                    return;
                }
                g.ShellKitTest(me, slot, ShellFrames.Modules[mod]);
                WsSay($"shellgantry kit: the worn shell's {ShellFrames.Slots[slot]} is a {ShellFrames.Modules[mod].Name}");
                return;
            }
            default:
            {
                WsSay($"shellgantry state: {(g.IsServer ? "host" : "client")}, {w.GantryJobCount} job(s){(w.GantryJobCount > 0 ? $": arm {w.GantryJobs[0].Arm} slot {w.GantryJobs[0].Slot} {w.GantryJobs[0].Old}->{w.GantryJobs[0].New}, {ConstructConveyor.Clock - w.GantryJobs[0].Start:0.0} s in" : "")}");
                if (Nearest(g, me) is { } gc)
                {
                    var part = gc.Gantries[0];
                    if (ConstructGantry.ShellIn(w, gc, part) is { } sh)
                    {
                        var local = ConstructGantry.ToPart(gc, part, sh.Pos);
                        WsSay(FormattableString.Invariant($"shellgantry state: shell at {local.X:0.000},{local.Y:0.000},{local.Z:0.000} in the gantry's frame, frame body {sh.Frame}, held {sh.HeldBy} (clamp {sh.GantryHold}), frozen {sh.Frozen}, grabbed {sh.GrabbedBy}, gantry {gc.Vel.Length():0.0} m/s, feet {ConstructGantry.ToPart(gc, part, sh.ToWorld(sh.Parts[0].Pos)).Y:0.000} m up, upright {Vector3.Dot(Vector3.Transform(Vector3.UnitY, sh.Rot), Vector3.UnitY):0.00}, asleep {sh.Asleep}"));
                        Span<byte> kit = stackalloc byte[ShellFrames.SlotCount];
                        ShellFrames.ReadKit(sh.Parts[0], sh.Parts[0].D, kit);
                        var f = ShellFrames.FrameOf(sh.Parts[0].D);
                        var names = new string[ShellFrames.SlotCount];
                        for (var s = 0; s < names.Length; s++)
                            names[s] = $"{ShellFrames.Slots[s]}={ShellFrames.ModuleAt(f, kit, s)?.Name}";
                        WsSay($"shellgantry state: bay shell {sh.Id} {sh.Parts[0].D.Name}: {string.Join(", ", names)} (kit {string.Join(".", kit.ToArray())})");
                    }
                    else
                        WsSay("shellgantry state: no shell in the bay");
                    if (ConstructGantry.TableOf(w, gc, part, out var tb) is var t and >= 0 && tb != null && w.StoreOf(tb, t) is { } st)
                        WsSay($"shellgantry state: table {tb.Id}: {string.Join(", ", ShellFrames.Modules.Where(m => m.Part.Length > 0).Select(m => $"{ConstructGantry.OnTable(w, tb, t, m)} {m.Part}"))} ({st.ItemCount} items)");
                    else
                        WsSay("shellgantry state: no table in reach");
                    WsSay($"shellgantry state: look line: {ConstructGantry.Look(w, gc, part)}");
                }
                else
                    WsSay("shellgantry state: no gantry near");
                var k = ShellFrames.Worn(me);
                WsSay(FormattableString.Invariant($"shellgantry state: me in shell {me.InShell}, frame {me.ShellFrame}, mods {string.Join(".", me.ShellMods)}, legs {k.Modules[4]?.Name}/{k.Modules[5]?.Name}, head {k.Modules[0]?.Name}, pace x{Game.ShellMoveMult(me):0.000}, hits x{k.Damage:0.00}"));
                return;
            }
        }
    }

    private static int _wsWaitWornFrames;

    private static Construct? Nearest(Game g, Player me)
    {
        Construct? best = null;
        var near = float.MaxValue;
        foreach (var c in g.Constructs.Bodies)
            if (c.GantryCount > 0 && Vector3.DistanceSquared(c.WorldCom, me.Position) is var d && d < near)
                (best, near) = (c, d);
        return best;
    }
}
