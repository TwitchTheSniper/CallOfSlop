using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// What warns a player of a nest, and what a cleared one leaves (thread F of the Tangle wilds, docs/sandbox/WILDS.md "Signs and
/// loot"). Server: a notice when a person comes within the territory and a little of a live nest (its kind, how far, which way),
/// another when its alarm rises round them; the ground under a site read as it is now (a pit dug there, or ground filled), so a
/// structure or a matriarch never stands at the height the scatter found; a cleared nest spills a loot table's haul as loose parts
/// round its site. The clients' side (the nest's call, the command view's marks) is <see cref="NestSignsFrame"/>.
/// </summary>
public sealed partial class Game
{
    /// <summary>How far past its territory a person is first told of a live nest (m).</summary>
    private const float NestTellReach = 150;

    /// <summary>Most loose parts a cleared nest spills (each is a body).</summary>
    private const int NestLootMost = 10;

    private readonly List<(ConstructPartDef Part, int Count)> _nestLoot = new(16);

    /// <summary>The ground under a site now: the scatter's height is the ground as built, and a pit dug there (or ground filled) since moves it.</summary>
    private static Vector3 NestGround(Planetoid pl, in NestSite s)
    {
        if (pl.EditsIfMade is not { Any: true } e || !e.NearDug(s.Dir.X, s.Dir.Y, s.Dir.Z))
            return pl.Center + s.Dir * s.Ground;
        return pl.GroundUnder(pl.Center + s.Dir * (s.Ground + e.MaxRise + 4f)); // (from over any fill, down to the highest ground: a cave under it is no floor)
    }

    /// <summary>Has the ground under a stood nest moved by more than half a metre (dug out from under it, or filled over it)?</summary>
    private static bool NestGroundMoved(Planetoid pl, in NestSite s, NestLive l)
    {
        var g = NestGround(pl, s);
        return MathF.Abs(Vector3.Dot(g - l.At, s.Dir)) > 0.5f;
    }

    /// <summary>The kind's name as a player reads it: "termite spire", "a matriarch".</summary>
    private static string NestName(WildNests n, in NestSite s) =>
        s.Matriarch ? "a matriarch" : "a " + n.Kinds[s.Kind].Part.Replace(" Nest", "").ToLowerInvariant();

    private static readonly string[] Compass8 = ["north", "north-east", "east", "south-east", "south", "south-west", "west", "north-west"];

    /// <summary>Which way <paramref name="to"/> lies from <paramref name="from"/>, by the ground's north there.</summary>
    private static string CompassTo(Vector3 from, Vector3 to)
    {
        GravityFrames.Frame(from, out var right, out _, out var north);
        var v = to - from;
        var deg = MathF.Atan2(Vector3.Dot(v, right), Vector3.Dot(v, north)) * (180f / MathF.PI);
        return Compass8[(int)MathF.Round((deg + 360f) / 45f) % 8];
    }

    /// <summary>Once a sweep per nest near people: tell each person who comes near a live nest of it once (until they go past hide), and those in its territory when its alarm rises.</summary>
    private void NestTell(WildNests n, in NestSite s, NestLive l, int prey, Planetoid pl, double now)
    {
        if (l.Cleared || !l.AtSet)
            return;
        var alarm = NestAlarmOn(l);
        var rouse = alarm && !l.AlarmSaid;
        if (!alarm)
            l.AlarmSaid = false;
        for (var k = 0; k < prey; k++)
        {
            if (!Players.TryGetValue(_nestPreyId[k], out var p))
                continue;
            var d = MathF.Acos(Math.Clamp(Vector3.Dot(_nestPrey[k], s.Dir), -1f, 1f)) * (float)pl.Radius;
            int word = p.Id >> 6;
            var bit = 1UL << (p.Id & 63);
            if (d > n.Hide)
                l.Told[word] &= ~bit;
            else if (d < n.Territory + NestTellReach && (l.Told[word] & bit) == 0)
            {
                l.Told[word] |= bit;
                NestsTold++;
                var what = s.Matriarch ? "a matriarch's horde" : $"{NestName(n, s)} nest";
                SandboxHands.Notices.Add((p.Id, d < n.Territory
                    ? $"You are in the ground of {what}, {d:0} m {CompassTo(p.Position, l.At)}: the dead keep coming until it is destroyed"
                    : $"The dead are thick ahead: {what} lies {d:0} m {CompassTo(p.Position, l.At)}"));
            }
            if (rouse && d < n.Territory)
                SandboxHands.Notices.Add((p.Id, $"The horde of {NestName(n, s)} is roused: they are coming"));
        }
        if (rouse)
            l.AlarmSaid = true;
    }

    /// <summary>A cleared nest's haul: a loot table's rolls ("nest", or "matriarch" for one) as loose parts round its site, on the ground as it is now.</summary>
    private void NestLoot(in NestSite s, NestLive l)
    {
        if (World.Map.Planetoid is not { } pl || !l.AtSet)
            return;
        var tables = ConstructLoot.Tables;
        if (!tables.TryGetValue(s.Matriarch ? "matriarch" : "nest", out var t) && !tables.TryGetValue("nest", out t))
            return;
        _nestLoot.Clear();
        if (ConstructLoot.Roll(Constructs, t, 0, NestLootMost, _nestLoot) == 0)
            return;
        GravityFrames.Frame(l.At, out var right, out _, out var north);
        var piece = 0;
        var turn = (float)(WildNestSites.Hash(s.Id, piece, 9) * MathF.Tau);
        foreach (var (def, count) in _nestLoot)
            for (var c = 0; c < count; c++, piece++)
            {
                var a = turn + piece * 2.39996f; // (the golden angle: spread round the site)
                var r = 6f + 0.6f * piece;
                var at = l.At + (right * MathF.Cos(a) + north * MathF.Sin(a)) * r;
                var ground = pl.GroundUnder(at + s.Dir * 6f);
                if (ConstructBuild.PlaceNew(Constructs, def, ground + s.Dir * 0.3f, a) is null)
                {
                    Console.WriteLine($"[nests] nest {s.Id}: no room for its loot (the world is full): {_nestLoot.Count} kinds left on the ground unmade");
                    return;
                }
                NestLootDropped++;
            }
    }
}

/// <summary>A nest this PC has seen (its structure came within sight): where, its name and whether it was cleared (the command view's marks).</summary>
public struct NestSeen
{
    public Vector3 At;
    public ushort Body;
    public bool Dead;
    public string Name, Label;
}

public sealed partial class Game
{
    /// <summary>A nest's structure is a body whose one part is of this group (Source/PartKit/Generators/NestParts.cs).</summary>
    private const string NestGroup = "Nests";

    /// <summary>A live nest calls from this far (m): past its territory, so its call is the first thing heard of it.</summary>
    private const float NestCallReach = 480;

    private const int MaxNestsSeen = 64;

    private readonly NestSeen[] _nestsSeen = new NestSeen[MaxNestsSeen];
    private int _nestsSeenCount;
    private Map? _nestsSeenMap;
    private double _nestScanAt, _nestCallAt;
    private Vector3 _nestCallFrom;
    private bool _nestCallOn;
    private readonly Random _nestRng = new(2012);

    /// <summary>Nests this PC has seen on this map (command view, UiCommand.cs).</summary>
    public ReadOnlySpan<NestSeen> NestsSeen => _nestsSeen.AsSpan(0, _nestsSeenCount);

    /// <summary>Nest calls played (the check).</summary>
    public int NestCalls;

    /// <summary>
    /// Client and host, each frame on a planetoid in the Sandbox: every half second the nest structures among the bodies (as any
    /// construct reaches a client) are noted as seen (alive or a husk), and the nearest live one within <see cref="NestCallReach"/>
    /// calls every few seconds: a deep growl from the structure, heard well past its territory. Nothing allocated after a nest's first sight.
    /// </summary>
    private void NestSignsFrame(double now)
    {
        if (!SandboxOn || World.Map.Planetoid is null)
            return;
        if (!ReferenceEquals(_nestsSeenMap, World.Map))
        {
            _nestsSeenMap = World.Map;
            _nestsSeenCount = 0;
            _nestCallOn = false;
        }
        var ear = Local is { } me ? me.Eye : Audio.ListenerPosition;
        if (now >= _nestScanAt)
        {
            _nestScanAt = now + 0.5;
            _nestCallOn = false;
            var best = NestCallReach * NestCallReach;
            foreach (var c in Constructs.Bodies)
            {
                if (c.PartCount != 1 || c.Parts[0].D.Group != NestGroup)
                    continue;
                ref var part = ref c.Parts[0];
                var dead = part.Broken || part.Health <= 0;
                var at = c.WorldCom;
                NestNoteSeen(c.Id, at, part.D.Name, dead);
                var d2 = Vector3.DistanceSquared(at, ear);
                if (!dead && d2 < best)
                {
                    best = d2;
                    _nestCallFrom = at + GravityFrames.UpAt(at) * 3f;
                    _nestCallOn = true;
                }
            }
        }
        if (_nestCallOn && now >= _nestCallAt)
        {
            var r = _nestRng.NextSingle(); // (this PC's own: never the server's rolls)
            _nestCallAt = now + 4 + 4 * r;
            Audio.NestCall(_nestCallFrom, 1f, 0.48f + 0.14f * r);
            NestCalls++;
        }
    }

    private void NestNoteSeen(ushort body, Vector3 at, string name, bool dead)
    {
        for (var k = 0; k < _nestsSeenCount; k++)
        {
            ref var s = ref _nestsSeen[k];
            if (s.Body != body && Vector3.DistanceSquared(s.At, at) > 30 * 30)
                continue;
            s.Body = body;
            s.At = at;
            if (s.Dead != dead)
            {
                s.Dead = dead;
                s.Label = dead ? $"{s.Name} (destroyed)" : s.Name;
            }
            return;
        }
        if (_nestsSeenCount == MaxNestsSeen)
            Array.Copy(_nestsSeen, 1, _nestsSeen, 0, --_nestsSeenCount); // (the oldest forgotten)
        var shown = name.Replace(" Nest", "").ToUpperInvariant();
        _nestsSeen[_nestsSeenCount++] = new NestSeen { Body = body, At = at, Dead = dead, Name = shown, Label = dead ? $"{shown} (destroyed)" : shown };
    }
}
