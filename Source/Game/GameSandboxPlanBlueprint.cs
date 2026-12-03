using System.Numerics;
using System.Text;

namespace CallOfSlop;

/// <summary>
/// The Planner Console's Blueprints tab (Sean, 2026-11-30: "I actually would like it if the planner could build things made in blueprint
/// form"): any blueprint, shipped or the player's own, sent from a Planner Console to its works' final assembly station (its network's
/// biggest bay first, as a sliced design's pieces go: <see cref="PlannerStations"/>), where the planner plans it. Up as
/// <see cref="CActKind.PlanBlueprint"/>: u16 body, u16 part (the console), u8 own (0 a shipped blueprint by name, 1 the player's own), its
/// name, and for an own one u32 bytes of its JSON packed with its sub-blueprints' versions (SubBlueprints.Pack), which the host keeps among
/// its blueprints (a name the host already holds with other text gets " (sent)", " (sent 2)" ...: KeptName), then u16 how many to build (1 to
/// <see cref="PlanMost"/>: the station's repeat). A Weapon Designer Console sends its design's blueprint the same way (UiWeaponDesigner.cs),
/// with a count. The reply is a notice to the player.
/// </summary>
public sealed partial class Game
{
    /// <summary>Client (or host): build blueprint <paramref name="name"/> from Planner Console <paramref name="part"/> of body <paramref name="body"/>; <paramref name="ownJson"/> is the player's own blueprint's text (null: a shipped one).</summary>
    public void SandboxPlanBlueprintSend(ushort body, ushort part, string name, string? ownJson, int count = 1)
    {
        var bytes = ownJson == null ? [] : Encoding.UTF8.GetBytes(ownJson);
        if (bytes.Length > SliceMaxText)
        {
            SandboxSay($"that blueprint is too big to send ({bytes.Length / 1024} KB)");
            return;
        }
        var w = new PacketWriter(bytes.Length + 320); // (a rare message, sized for its blueprint)
        w.Begin(Msg.CAct).U8((byte)CActKind.PlanBlueprint).U16(body).U16(part).U8(ownJson == null ? (byte)0 : (byte)1).Str(name);
        if (ownJson != null)
            w.U32((uint)bytes.Length).Bytes(bytes);
        w.U16((ushort)Math.Clamp(count, 1, PlanMost));
        SpawnActSend(w);
    }

    /// <summary>Server: CActKind.PlanBlueprint after its kind byte.</summary>
    private string? SandboxPlanBlueprintAct(Player p, ref PacketReader r)
    {
        var bodyId = r.U16();
        var part = r.U16();
        var own = r.U8() != 0;
        var name = r.Str();
        string? text = null;
        if (own)
        {
            var n = r.U32();
            if (n > SliceMaxText)
                return "that blueprint is too big";
            text = Encoding.UTF8.GetString(r.Take((int)n));
        }
        var count = Math.Clamp((int)r.U16(), 1, PlanMost);
        if (!p.Alive)
            return "you are dead";
        if (PlannerAt(p, bodyId, part) is { } far)
            return far;
        var nowMs = Environment.TickCount64;
        if (_sliceSentAt.TryGetValue(p.Id, out var last) && nowMs - last < SliceEveryMs)
            return "the works are still taking your last build: send again in a few seconds";
        _sliceSentAt[p.Id] = nowMs;
        if (text != null)
        {
            if (PlayerBlueprints.NameRefusal(name) is { } badName)
                return $"the name \"{name}\": {badName}";
            // (not parsed here: the station reads, resolves and flattens a player's blueprint off the game thread and says why it can't,
            // ConstructStation.Start; the client sent it packed with its sub-blueprints' versions)
            if (KeptName(name, text) is not { } kept)
                return $"the host already keeps blueprints named {name}: rename it";
            name = kept;
            if (PlayerBlueprints.Write(name, text) is { } unsaved)
                return $"the blueprint couldn't be kept: {unsaved}";
        }
        else if (ConstructBuild.FindBlueprint(name) == null)
            return $"no shipped blueprint {name}";
        Console.WriteLine($"[planner] player {p.Id} asked for {count} x \"{name}\" ({(own ? "their own" : "shipped")}) from the console {bodyId}/{part}");
        return StartAtPlanner(p, Constructs.Get(bodyId)!, part, name, count);
    }

    /// <summary>
    /// Server: the name a sent blueprint is kept under: its own when the host has none or the same text, else "NAME (sent)", "NAME (sent 2)"
    /// ... (the host's and other players' blueprints of that name are kept), its stem cut so it passes <see cref="PlayerBlueprints.NameRefusal"/>.
    /// Null when ten tries are all taken.
    /// </summary>
    private static string? KeptName(string name, string text)
    {
        for (var k = 0; k < 10; k++)
        {
            var tail = k == 0 ? "" : k == 1 ? " (sent)" : $" (sent {k})";
            var stem = name;
            string cand;
            while (PlayerBlueprints.NameRefusal(cand = stem + tail) != null && stem.Length > 1)
                stem = stem[..^1].TrimEnd();
            if (PlayerBlueprints.NameRefusal(cand) != null)
                return null;
            if (!PlayerBlueprints.Exists(cand))
                return cand;
            try
            {
                if (File.ReadAllText(PlayerBlueprints.PathOf(cand)) == text)
                    return cand;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
            }
        }
        return null;
    }

    /// <summary>The most builds of a blueprint one send may ask for.</summary>
    public const int PlanMost = 20;

    /// <summary>Server: null when player <paramref name="p"/> stands at a whole Planner Console, Weapon Designer Console or Reactor Designer Console (<paramref name="body"/>, <paramref name="part"/>), else why not.</summary>
    private string? PlannerAt(Player p, ushort body, ushort part)
    {
        if (Constructs.Get(body) is not { } at || part >= at.PartCount)
            return "the console is gone";
        var d = at.DefOf(part);
        if (!PlannerNet.IsPlanner(d) && !d.IsWeaponDesignerConsole && !d.IsReactorDesignerConsole)
            return "that is sent from a Planner Console, a Weapon Designer Console or a Reactor Designer Console";
        if (at.Parts[part].Broken)
            return $"the {d.Name} is wrecked";
        ref var cp = ref at.Parts[part];
        at.WorldFrame(cp.Seg, out var cq, out var ct);
        return Vector3.Distance(p.Position, ct + Vector3.Transform(cp.Pos, cq)) > SliceConsoleReach ? $"you walked away from the {d.Name}" : null;
    }

    /// <summary>Server: blueprint <paramref name="name"/> started at the first Building Station of the console's works that takes it (<see cref="PlannerStations"/>); a notice either way.</summary>
    private string? StartAtPlanner(Player p, Construct at, int console, string name, int count = 1)
    {
        var why = "no Building Station you may use is free";
        foreach (var (c, t) in PlannerStations(at, console, p.Position))
        {
            if (ConstructGrab.Defended(c, p.Id, SandboxAliveAt, SandboxNameOf) is not null || !ConstructRecycler.Powered(Constructs, c, t))
                continue;
            if (ConstructStation.Start(Constructs, c, t, name, (ushort)(Math.Clamp(count, 1, PlanMost) - 1)) is { } refused) // (the repeat: builds still to start after this one)
            {
                why = $"the nearest Building Station: {refused}";
                continue;
            }
            SandboxHands.Notices.Add((p.Id, $"{(count > 1 ? $"{count} x " : "")}{name} sent to the Building Station {Vector3.Distance(p.Position, c.SegToWorld(c.Parts[t].Seg, c.Parts[t].Pos)):0} m away"));
            return null;
        }
        SandboxHands.Notices.Add((p.Id, $"{name} kept among the blueprints ({why}): start it at a Building Station"));
        return null;
    }
}
