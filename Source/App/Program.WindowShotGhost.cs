using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The window-shot tool's actions for the blueprint ghost (Program.SandboxBlueprintGhost.cs), kept apart from the others:
/// <c>ghost NAME</c> (the parts menu's own Spawn of a shipped blueprint), <c>shipdesign NAME</c> (the Designs tab's own Spawn of a ship design, shipped or kept), <c>ghostveh STYLE|SHAPE</c> (the vehicle tab's, made on the host),
/// <c>waitghost</c> (until the ghost is out, at most about 20 s), <c>look YAW PITCH</c> (degrees), <c>swheel N</c> (Shift + wheel),
/// <c>esc</c>, and <c>ghostinfo</c> (this peer's ghost, the host's pending spawns, the newest bodies and their poses).
/// </summary>
public static unsafe partial class Program
{
    private static int _wsGhostTries;
    private static int _wsRowDone; // (designrow: ships already asked for, while the spawn queue makes them a few at a time)

    private static bool WsGhostKnown(string action) => action.Split(' ', 2)[0].ToLowerInvariant() is "ghost" or "shipdesign" or "ghostveh" or "waitghost" or "look" or "swheel" or "esc" or "ghostinfo" or "designrow";

    private static bool WsGhostVerb(Game g, Player me, string verb, string arg)
    {
        switch (verb)
        {
            case "ghost":
            {
                var all = ConstructBuild.Blueprints;
                var index = -1;
                for (var i = 0; i < all.Count; i++)
                    if (all[i].Name.Equals(arg, StringComparison.OrdinalIgnoreCase))
                        index = i;
                if (index < 0)
                {
                    WsFail($"no blueprint \"{arg}\"");
                    return true;
                }
                Ui.SandboxPartsSpawn(g, index);
                _wsWait = 3;
                return true;
            }
            case "designrow": // host, creative: "designrow N SPACING NAME": N copies of a ship design set down in rows ahead of this player, SPACING m apart (the fleet bench: tools/bench/fleet.json)
            {
                var w = arg.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (!g.IsServer || w.Length < 3 || !int.TryParse(w[0], System.Globalization.CultureInfo.InvariantCulture, out var n) || !float.TryParse(w[1], System.Globalization.CultureInfo.InvariantCulture, out var gap))
                {
                    WsFail(g.IsServer ? $"designrow: \"{arg}\" is not N SPACING NAME" : "designrow: the host's only");
                    return true;
                }
                var listed = ShipDesignStore.List().FirstOrDefault(x => x.Name.Equals(w[2], StringComparison.OrdinalIgnoreCase));
                if (listed.Json == null || DesignParts.Canon(listed.Json) is not { } text || DesignParts.Register(text) is not { } hash)
                {
                    WsFail($"designrow: no ship design \"{w[2]}\" ({DesignParts.LastRefusal})");
                    return true;
                }
                g.Constructs.KeepShipDesign(hash);
                var bp = DesignParts.BlueprintOf(hash, DesignParts.Find(hash)!.Name);
                var fwd = GravityFrames.FlatForward(me.Position, me.Yaw);
                var right = Vector3.Cross(fwd, GravityFrames.UpAt(me.Position));
                var cols = Math.Max(1, (int)MathF.Ceiling(MathF.Sqrt(n)));
                for (; _wsRowDone < n; _wsRowDone++)
                {
                    var i = _wsRowDone;
                    var at = me.Position + fwd * (gap * (1 + i / cols)) + right * ((i % cols - (cols - 1) * 0.5f) * gap);
                    if (g.VehicleSpawn.RequestBlueprint(bp, ConstructWorld.Ground(World.Query, at), me.Yaw) is not null)
                    {
                        _wsQueue.EnqueueFront("designrow " + arg); // (the spawn queue is full: the rest once it has made some)
                        _wsWait = 30;
                        return true;
                    }
                }
                _wsRowDone = 0;
                WsSay($"designrow: {n} of {listed.Name} asked for, {gap} m apart");
                _wsWait = 30;
                return true;
            }
            case "shipdesign":
            {
                var listed = ShipDesignStore.List().FirstOrDefault(x => x.Name.Equals(arg.Trim(), StringComparison.OrdinalIgnoreCase));
                if (listed.Json == null)
                {
                    WsFail($"no ship design \"{arg}\"");
                    return true;
                }
                g.SandboxPrepareDesign(listed.Json, listed.Name);
                _wsWait = 3;
                return true;
            }
            case "ghostveh":
            {
                var bar = arg.IndexOf('|');
                if (bar < 0)
                {
                    WsFail("ghostveh STYLE|SHAPE");
                    return true;
                }
                g.SandboxSpawnVehicle(arg[..bar].Trim(), arg[(bar + 1)..].Trim(), 0, ghost: true);
                _wsWait = 3;
                return true;
            }
            case "waitghost":
                if (g.GhostState == BlueprintGhostState.Carrying)
                {
                    WsSay($"ghost out: {g.GhostName} after {_wsGhostTries} waits");
                    _wsGhostTries = 0;
                    _wsWait = 3;
                    return true;
                }
                if (++_wsGhostTries > 120)
                {
                    WsFail($"no ghost (state {g.GhostState})");
                    return true;
                }
                _wsQueue.EnqueueFront("waitghost");
                _wsWait = 10;
                return true;
            case "look":
            {
                var bits = arg.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                var ci = System.Globalization.CultureInfo.InvariantCulture;
                if (bits.Length < 2 || !float.TryParse(bits[0], ci, out var yaw) || !float.TryParse(bits[1], ci, out var pitch))
                {
                    WsFail("look YAW PITCH");
                    return true;
                }
                g.LookYaw = yaw * MathF.PI / 180f;
                g.LookPitch = pitch * MathF.PI / 180f;
                _wsWait = 3;
                return true;
            }
            case "swheel":
                TestShift = true;
                ScrollInput(int.TryParse(arg, out var by) ? by : 1);
                TestShift = false;
                _wsWait = 2;
                return true;
            case "esc":
                if (!BlueprintGhostEsc())
                    return false; // (no ghost: the window's own Escape, Program.WindowShot.cs: a panel closes)
                WsSay("esc: the ghost went");
                _wsWait = 3;
                return true;
            case "ghostinfo":
            {
                WsSay($"ghostinfo: state {g.GhostState}, {g.GhostName}, token {g.GhostToken}, {g.GhostCount} boxes, bounds {g.GhostMax - g.GhostMin}; look \"{g.SandboxLookText}\"; notice \"{g.SandboxNotice}\"");
                if (g.IsServer)
                    WsSay($"ghostinfo: host pending spawns {g.SpawnPendingCount}");
                if (World.Map.Planetoid is { } gpl) // (run 7: the slope check's four ground samples round the ghost's spot, each along the ghost's up)
                {
                    var gs = Math.Clamp(MathF.Min(g.GhostMax.X - g.GhostMin.X, g.GhostMax.Z - g.GhostMin.Z) * 0.5f, 0.5f, 3f);
                    var gu = Vector3.Transform(Vector3.UnitY, BgRot);
                    var line = $"ghostinfo: spot {BgAt:0.00} ({gpl.Altitude(BgAt):0.00} m over the ground)";
                    foreach (var dv in new[] { Vector3.UnitX, -Vector3.UnitX, Vector3.UnitZ, -Vector3.UnitZ })
                    {
                        var pr = BgAt + Vector3.Transform(dv, BgRot) * gs;
                        line += $"; {dv}: ground {Vector3.Dot(ConstructWorld.Ground(World.Query, pr) - BgAt, gu):0.00} m (probe {gpl.Altitude(pr + gu):0.00} m)";
                    }
                    WsSay(line);
                }
                var bodies = g.Constructs.Bodies;
                WsSay($"ghostinfo: {bodies.Count} bodies");
                for (var i = Math.Max(0, bodies.Count - 3); i < bodies.Count; i++)
                {
                    var c = bodies[i];
                    var f = Vector3.Transform(Vector3.UnitZ, c.Rot);
                    WsSay($"ghostinfo: body {c.Id} owner {c.Owner} parts {c.PartCount} pos {c.Pos.X:0.00},{c.Pos.Y:0.00},{c.Pos.Z:0.00} heading {MathF.Atan2(f.X, f.Z) * 180 / MathF.PI:0.0} deg");
                }
                return true;
            }
        }
        return false;
    }
}
