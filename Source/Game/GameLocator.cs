using System.Numerics;
using Brutal.RakNetApi;

namespace CallOfSlop;

/// <summary>
/// The locator (survival start brief L, 2026-12-05; design https://claude.ai/artifact/CzveujTB6Bda9UmgJDRipD): a quiet bearing on
/// the HUD to where a start wants people to go next (Sean wants the HUD quiet). The opening's <c>"locator"</c> marks
/// (<see cref="OpeningScript.LocatorMark"/>) say where: the Tangle crash points at the depot's transponder from the crash until a
/// person reaches it, and at the shuttle wreck's once they have been to the iron bed. Each person keeps their own progress, two bits a
/// mark (unlocked, reached), in their world record (the Locator section) so a rejoin carries on. The server works it out once a
/// second and sends a person their mark when it changes (<see cref="Msg.Locator"/>); the HUD (LocatorHud.cs) draws it.
/// docs/story/STARTS.md "The locator".
/// </summary>
public sealed partial class Game
{
    /// <summary>The most marks an opening's locator holds (two bits each in a byte).</summary>
    public const int LocatorMax = 4;

    private readonly byte[] _locBits = new byte[256]; // server: each person's marks, bit 2k unlocked and 2k+1 reached
    private readonly sbyte[] _locSent = new sbyte[256]; // server: the mark last sent to each person (-1 none, -2 nothing sent yet)
    private Vector3[] _locTo = [], _locAfter = []; // server: the marks' places on the ground (NaN: none on this map)
    private Map? _locMap; // the map they were worked out on

    /// <summary>Client: the mark the local person is shown (<see cref="LocatorOn"/> false: none).</summary>
    public bool LocatorOn { get; private set; }
    public Vector3 LocatorAt { get; private set; }
    public string LocatorLabel { get; private set; } = "";

    /// <summary>Both sides, a new match: nobody has a mark until the server says.</summary>
    private void LocatorReset()
    {
        Array.Clear(_locBits);
        Array.Fill(_locSent, (sbyte)-2);
        _locMap = null;
        LocatorOn = false;
        LocatorLabel = "";
    }

    /// <summary>Both sides: one player slot's marks forgotten (a saved world's record brings theirs back).</summary>
    private void LocatorResetPlayer(byte id)
    {
        _locBits[id] = 0;
        _locSent[id] = -2;
        if (id == LocalId)
            LocatorOn = false;
    }

    /// <summary>Server: what goes in a person's record when the world is saved or they leave.</summary>
    private void LocatorCatch(Player p, WorldPlayer rec) => rec.Locator = _locBits[p.Id];

    /// <summary>Server: a person arrived in a saved world: their marks from their record.</summary>
    private void LocatorArrive(Player p, WorldPlayer rec)
    {
        _locBits[p.Id] = rec.Locator;
        _locSent[p.Id] = -2;
    }

    /// <summary>A saved world's locator progress (WorldSaveWriter.LocatorTag): each person's bits, onto their record.</summary>
    private static void WorldReadLocator(SaveReader r, WorldSession ws)
    {
        var n = r.Count(17);
        for (var k = 0; k < n; k++)
        {
            var key = r.U64();
            var steam = r.U64();
            var bits = r.U8();
            foreach (var rec in ws.Players)
                if (rec.Key == key && rec.SteamId == steam)
                {
                    rec.Locator = bits;
                    break;
                }
        }
    }

    /// <summary>Server, once a second: each person's marks moved on by where they stand, and their mark sent when it changed.</summary>
    private void LocatorTick()
    {
        if (ServerTick % World.TickRate != 0 || !_opOn || OpScript is not { Problem.Length: 0, Locator.Length: > 0 } s)
            return;
        if (!ReferenceEquals(_locMap, World.Map))
            LocatorPlaces(s);
        foreach (var p in Players.Values)
        {
            if (p.Bot != null)
                continue;
            if (WorldSession is { } ws && (!ws.Applied || !WorldKnown(p)))
                continue; // (their record, and with it their progress, comes with their Hello)
            ref var bits = ref _locBits[p.Id];
            if (p.Alive && !OnOpeningCard(p))
                for (var k = 0; k < s.Locator.Length; k++)
                {
                    var m = s.Locator[k];
                    int on = 1 << (2 * k), done = 2 << (2 * k);
                    if ((bits & on) == 0 && (!m.After.Set || Near(p.Eye, _locAfter[k], m.Near)))
                        bits |= (byte)on;
                    if ((bits & on) != 0 && (bits & done) == 0 && Near(p.Eye, _locTo[k], m.Reach))
                    {
                        bits |= (byte)done;
                        Log($"[locator] {p.Name}: reached the {m.Label}");
                    }
                }
            var shown = (sbyte)-1;
            for (var k = s.Locator.Length - 1; k >= 0 && shown < 0; k--)
                if ((bits >> (2 * k) & 3) == 1 && float.IsFinite(_locTo[k].X))
                    shown = (sbyte)k;
            if (shown == _locSent[p.Id])
                continue;
            _locSent[p.Id] = shown;
            LocatorSend(p, shown < 0 ? null : (_locTo[shown], s.Locator[shown].Label));
        }

        static bool Near(Vector3 eye, Vector3 at, float within) => float.IsFinite(at.X) && Vector3.DistanceSquared(eye, at) <= within * within;
    }

    /// <summary>Server: is this person still on the opening's card (no bearing while the screen is theirs)?</summary>
    private bool OnOpeningCard(Player p) => _op[p.Id].Stage == OpeningStage.Out;

    /// <summary>Server: the marks' places on this map's ground, once per map. A place the map hasn't got is logged and its mark never shows.</summary>
    private void LocatorPlaces(OpeningScript s)
    {
        _locMap = World.Map;
        _locTo = new Vector3[s.Locator.Length];
        _locAfter = new Vector3[s.Locator.Length];
        for (var k = 0; k < s.Locator.Length; k++)
        {
            var m = s.Locator[k];
            _locTo[k] = LocatorGround(m.To, m.Label, "to");
            _locAfter[k] = m.After.Set ? LocatorGround(m.After, m.Label, "after") : new Vector3(float.NaN);
        }
    }

    /// <summary>A place on this planetoid's ground as it was generated (the district's spots are analytic, so a far one needs no loaded ground), or NaN.</summary>
    private static Vector3 LocatorGround(OpeningScript.Place place, string label, string key)
    {
        if (World.Map.Planetoid is not { } pl)
        {
            Console.WriteLine($"[locator] REFUSED: the {label} mark's \"{key}\" ({place}) needs a planetoid map: no mark");
            return new Vector3(float.NaN);
        }
        Vector3 dir;
        if (place.Named)
        {
            if (!pl.Place(place.Name, out dir))
            {
                Console.WriteLine($"[locator] REFUSED: the map has no place \"{place.Name}\" for the {label} mark's \"{key}\": no mark");
                return new Vector3(float.NaN);
            }
        }
        else
            dir = Planetoid.DirOfLatLon(place.Lat, place.Lon);
        return pl.Center + dir * (float)(pl.Radius + pl.HeightAt(dir.X, dir.Y, dir.Z));
    }

    /// <summary>Server: a person's mark (null: none), to them; the host's own straight in.</summary>
    private void LocatorSend(Player to, (Vector3 At, string Label)? mark)
    {
        if (to.Id == LocalId)
            LocatorSet(mark);
        if (Net.IsOffline || to.Id == LocalId || GuidOf(to) is not { } guid)
            return;
        _w.Begin(Msg.Locator);
        if (mark is { } m)
            _w.U8(1).F32(m.At.X).F32(m.At.Y).F32(m.At.Z).Str(m.Label);
        else
            _w.U8(0);
        Net.SendTo(guid, _w.Span, PacketReliability.ReliableOrdered);
    }

    private void LocatorSet((Vector3 At, string Label)? mark)
    {
        LocatorOn = mark != null;
        if (mark is { } m)
            (LocatorAt, LocatorLabel) = (m.At, m.Label);
    }

    /// <summary>Client: Msg.Locator (u8 1, 3 x f32 where, text label; or u8 0: none; protocol 577).</summary>
    private void ReadLocator(ref PacketReader r)
    {
        if (!r.Has(1))
        {
            Console.WriteLine("[locator] a locator message didn't read: dropped");
            return;
        }
        if (r.U8() == 0)
        {
            LocatorSet(null);
            return;
        }
        if (!r.Has(13))
        {
            Console.WriteLine("[locator] a locator message didn't read: dropped");
            return;
        }
        var at = new Vector3(r.F32(), r.F32(), r.F32());
        var label = r.Str();
        if (!float.IsFinite(at.X + at.Y + at.Z))
        {
            Console.WriteLine("[locator] a locator mark wasn't finite: dropped");
            return;
        }
        LocatorSet((at, label));
    }
}
