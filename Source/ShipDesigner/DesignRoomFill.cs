using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// Fills a hull's decks with the rooms a ship needs (Karl, 2026-12-01/02, after Neon's pack 25): several layouts, each a different
/// arrangement, landed as ordinary rooms in one undo step (<c>fillRooms</c>, never part of Fix all).
/// <para>
/// Each deck is a grid of floor cells where a room's box may stand (its floor corners 10 cm inside the skin, as the skin check wants,
/// and head room over the cell). A layout lays its circulation first (a corridor along the longest clear stretch, a shaft at the
/// same place on every deck), then grows each required room as a rectangle off a room already reached, scored for its size, its zone
/// along the ship, its deck, how snugly it packs and who it sits next to. Rooms keep their own sizes: the hull doesn't set them.
/// </para>
/// <para>
/// Only then, the floor left over (Karl, 2026-12-02): the longest clear stretch beside a room, a box as wide as its narrowest point,
/// joined to that room or made a store; and every room with no room beyond a side goes out to the hull there, so its walls follow the
/// skin instead of standing off it. A wider box pokes through where the hull narrows (a skin error, its wall cut across).
/// </para>
/// </summary>
public static class DesignRoomFill
{
    public static readonly string[] Layouts = ["Central spine", "Side passage", "Open flow", "Hold forward"];
    public static readonly string[] Notes =
    [
        "A corridor down the middle of each deck, rooms either side, bridge forward and engineering aft.",
        "A passage along the port side, wide rooms to starboard.",
        "No corridors: rooms open into each other fore to aft (best on small hulls).",
        "The hold forward behind the bridge, the crew aft and on the other deck.",
    ];
    public static readonly string[] Roles = ["Commercial", "Militia", "Salvager"];
    public const int MaxCrew = 24;
    /// <summary>How far in from the skin a room's floor corners stand (the skin check asks 6 cm).</summary>
    public const double Margin = 0.1;
    /// <summary>A person's clear width in a corridor or a doorway's wall, metres.</summary>
    public const double DoorWall = 0.9;
    /// <summary>The height over a cell the skin must clear for a box to stand on it (bunks and lockers stand under a sloping side; a
    /// room's own walls follow the skin above it). Asked at 1.9 m, a small hull's boxes lost a metre of floor each side.</summary>
    public const double HeadRoom = 1.4;
    /// <summary>The most a room made of left-over floor holds, m2 (or a 40th of the floor on a big ship): a long stretch is cut into stores, not one 300 m2 room.</summary>
    public const double MaxLeftover = 40;

    public sealed record Brief(int Layout, int Crew, string Role, bool Keep);

    /// <summary>A layout as plain rooms (not yet in the design), with what it couldn't fit and its cover of the deck grid.</summary>
    public sealed class Plan
    {
        public string Layout = "", Note = "";
        public List<Room> Rooms = [];
        /// <summary>Room pairs (indices into Rooms) whose automatic door is taken out: both open off a corridor already.</summary>
        public List<(int A, int B)> Walls = [];
        public List<string> Missing = [], Remarks = [];
        public double UsableM2, CoveredM2;
        public int Crew;
        public string Role = "";
        public double Cover => UsableM2 > 0 ? CoveredM2 / UsableM2 : 0;
    }

    // ---- the deck grid

    private sealed class Grid
    {
        public int Deck, Nu, Nv;
        public double S, U0, V0;
        public byte[] C = []; // 0 no floor, 1 free, 2 taken
        public int[] Sum = []; // prefix sums of not-free cells, (Nu+1) x (Nv+1)
        public int Usable;
        public int J0 = int.MaxValue, J1 = -1; // the rows with floor
        public bool Free(int i, int j) => i >= 0 && j >= 0 && i < Nu && j < Nv && C[j * Nu + i] == 1;
        public bool Floor(int i, int j) => i >= 0 && j >= 0 && i < Nu && j < Nv && C[j * Nu + i] != 0;
        public double X(int i) => U0 + i * S;
        public double Z(int j) => V0 + j * S;

        public void Prefix()
        {
            var w = Nu + 1;
            if (Sum.Length != w * (Nv + 1))
                Sum = new int[w * (Nv + 1)];
            for (var j = 0; j < Nv; j++)
            {
                var row = 0;
                for (var i = 0; i < Nu; i++)
                {
                    row += C[j * Nu + i] == 1 ? 0 : 1;
                    Sum[(j + 1) * w + i + 1] = Sum[j * w + i + 1] + row;
                }
            }
        }

        /// <summary>Cells in [i0,i1) x [j0,j1) that aren't free floor; cells off the grid count.</summary>
        public int Blocked(int i0, int j0, int i1, int j1)
        {
            var all = (i1 - i0) * (j1 - j0);
            int a0 = Math.Max(0, i0), a1 = Math.Min(Nu, i1), b0 = Math.Max(0, j0), b1 = Math.Min(Nv, j1);
            if (a1 <= a0 || b1 <= b0)
                return all;
            var w = Nu + 1;
            var inside = Sum[b1 * w + a1] - Sum[b0 * w + a1] - Sum[b1 * w + a0] + Sum[b0 * w + a0];
            return all - (a1 - a0) * (b1 - b0) + inside;
        }

        public void Mark(R r, byte v)
        {
            for (var j = Math.Max(0, r.J0); j < Math.Min(Nv, r.J1); j++)
                for (var i = Math.Max(0, r.I0); i < Math.Min(Nu, r.I1); i++)
                    if (C[j * Nu + i] != 0)
                        C[j * Nu + i] = v;
        }
    }

    /// <summary>A room on the grid: cells [I0,I1) x [J0,J1) of its deck.</summary>
    private sealed class R
    {
        public int Deck, I0, J0, I1, J1;
        public string Kind = "", Label = "";
        public bool Circ, Kept, Reached;
        public Room? Src; // a room the player kept
        public int W => I1 - I0;
        public int L => J1 - J0;
    }

    private sealed record Spec(string Kind, string Label, double Area, double MinSide, double Zone, int Deck, double[]? Anchor = null);

    /// <summary>The grids of every deck, all on one lattice (the same cell is at the same x and z on every deck).</summary>
    private static List<Grid>? Grids(ShipDesign d, bool keep, List<string> remarks)
    {
        if (d.Hulls.Count == 0 || d.Decks.Count == 0)
            return null;
        double x0 = double.MaxValue, x1 = double.MinValue, z0 = double.MaxValue, z1 = double.MinValue;
        foreach (var h in d.Hulls)
        {
            var b = h.Bounds();
            (x0, x1, z0, z1) = (Math.Min(x0, b.Item1), Math.Max(x1, b.Item2), Math.Min(z0, b.Item5), Math.Max(z1, b.Item6));
        }
        var s = z1 - z0 > 60 ? 0.5 : 0.25;
        var u0 = Math.Floor(x0 / s) * s;
        var v0 = Math.Floor(z0 / s) * s;
        int nu = (int)Math.Ceiling((x1 - u0) / s) + 1, nv = (int)Math.Ceiling((z1 - v0) / s) + 1;
        var list = new List<Grid>();
        var lo = new List<(double A, double B)>();
        var hi = new List<(double A, double B)>();
        var inside = new bool[(nu + 1) * (nv + 1)];
        for (var di = 0; di < d.Decks.Count; di++)
        {
            var dk = d.Decks[di];
            var g = new Grid { Deck = di, Nu = nu, Nv = nv, S = s, U0 = u0, V0 = v0, C = new byte[nu * nv] };
            list.Add(g);
            var own = dk.Hull != 0 ? d.Hull(dk.Hull) : null;
            if (own is { Copies: 2 })
            {
                remarks.Add($"Deck {di + 1} is in a paired body: not filled");
                continue;
            }
            var home = DesignSlice.DeckBody(d, dk);
            double fy = dk.Floor + 0.05, hy = dk.Floor + Math.Min(HeadRoom, dk.Height - 0.05);
            // Floor corners: inside some body (its own body only, for a deck laid in one) by the margin.
            for (var j = 0; j <= nv; j++)
            {
                var z = v0 + j * s;
                Spans(d, own, z, fy, Margin, lo);
                for (var i = 0; i <= nu; i++)
                {
                    var x = u0 + i * s;
                    var ok = false;
                    foreach (var (a, b) in lo)
                        if (x >= a && x <= b) { ok = true; break; }
                    inside[j * (nu + 1) + i] = ok;
                }
            }
            for (var j = 0; j < nv; j++)
            {
                Spans(d, own, v0 + (j + 0.5) * s, hy, 0, hi);
                for (var i = 0; i < nu; i++)
                {
                    var w = nu + 1;
                    if (!inside[j * w + i] || !inside[j * w + i + 1] || !inside[(j + 1) * w + i] || !inside[(j + 1) * w + i + 1])
                        continue;
                    var xc = u0 + (i + 0.5) * s;
                    foreach (var (a, b) in hi)
                        if (xc >= a && xc <= b) { g.C[j * nu + i] = 1; break; }
                }
            }
            // Only the floor joined to the deck's middle (not a nacelle's or a pod's that happens to be at this height).
            var cx = home?.CopyX(0) ?? 0;
            var ic = Math.Clamp((int)Math.Floor((cx - u0) / s), 0, nu - 1);
            var seen = new bool[nu * nv];
            var stack = new Stack<int>();
            for (var j = 0; j < nv; j++)
                foreach (var i in new[] { ic, ic - 1 })
                    if (i >= 0 && g.C[j * nu + i] == 1 && !seen[j * nu + i])
                    {
                        seen[j * nu + i] = true;
                        stack.Push(j * nu + i);
                    }
            while (stack.Count > 0)
            {
                var k = stack.Pop();
                int i = k % nu, j = k / nu;
                foreach (var (ni, nj) in new[] { (i + 1, j), (i - 1, j), (i, j + 1), (i, j - 1) })
                    if (ni >= 0 && nj >= 0 && ni < nu && nj < nv && g.C[nj * nu + ni] == 1 && !seen[nj * nu + ni])
                    {
                        seen[nj * nu + ni] = true;
                        stack.Push(nj * nu + ni);
                    }
            }
            for (var k = 0; k < g.C.Length; k++)
                if (!seen[k])
                    g.C[k] = 0;
            for (var j = 0; j < nv; j++)
                for (var i = 0; i < nu; i++)
                    if (g.C[j * nu + i] != 0)
                    {
                        g.Usable++;
                        (g.J0, g.J1) = (Math.Min(g.J0, j), Math.Max(g.J1, j + 1));
                    }
        }
        if (keep)
            foreach (var r in d.Rooms)
            {
                if (r.Deck < 0 || r.Deck >= list.Count)
                    continue;
                var g = list[r.Deck];
                var b = DesignScene.Outer(d, r);
                var (sv0, sv1) = DesignScene.Span(d, r);
                g.Mark(new R { I0 = (int)Math.Floor((b[0] - u0) / s + 1e-6), I1 = (int)Math.Ceiling((b[1] - u0) / s - 1e-6), J0 = (int)Math.Floor((Math.Min(b[4], sv0) - v0) / s + 1e-6), J1 = (int)Math.Ceiling((Math.Max(b[5], sv1) - v0) / s - 1e-6) }, 2);
            }
        foreach (var g in list)
            g.Prefix();
        return list;
    }

    /// <summary>Where across the ship a point at world z and height y is inside a body by <paramref name="by"/> (the skin check's Depth).</summary>
    private static void Spans(ShipDesign d, HullBody? only, double z, double y, double by, List<(double A, double B)> o)
    {
        o.Clear();
        foreach (var h in d.Hulls)
        {
            if (only is not null && h != only || h.Stations.Count < 2)
                continue;
            double lz = z - h.Z, ly = y - h.Y;
            if (lz - h.Front < by || h.Back - lz < by)
                continue;
            var half = h.SkinHalf(lz, ly);
            if (half - by <= 0 || h.SkinHalf(lz, ly - by) < 0 || h.SkinHalf(lz, ly + by) < 0)
                continue;
            for (var c = 0; c < h.Copies; c++)
                o.Add((h.CopyX(c) - half + by, h.CopyX(c) + half - by));
        }
    }

    /// <summary>
    /// The volume each weapon mount keeps behind it (its capacitor bank, its loading room: PieceWeapons.Boxes) is no room's floor:
    /// its cells are taken, and it stands as a room no other goes out to the hull past ("Reserve", never laid). New Horizon's railgun
    /// and torpedo rooms were clipped by stores before this.
    /// </summary>
    private static void Reserves(ShipDesign d, List<Grid> gs, List<R> rooms)
    {
        foreach (var p in d.Pieces)
            foreach (var (c, a, b, e) in PieceWeapons.Boxes(d, p))
            {
                static double Dot(double[] u, double x, double y, double z) => u[0] * x + u[1] * y + u[2] * z;
                bool In(double x, double y, double z)
                {
                    double dx = x - c[0], dy = y - c[1], dz = z - c[2];
                    foreach (var ax in new[] { a, b, e })
                    {
                        var l2 = Dot(ax, ax[0], ax[1], ax[2]);
                        // (15 cm round it: the mount's check samples the volume, and a room's box a few cm into it is caught)
                        if (l2 < 1e-12 || Math.Abs(Dot(ax, dx, dy, dz)) / Math.Sqrt(l2) > Math.Sqrt(l2) + 0.15)
                            return false;
                    }
                    return true;
                }
                foreach (var g in gs)
                {
                    var dk = d.Decks[g.Deck];
                    var r = new R { Deck = g.Deck, I0 = int.MaxValue, J0 = int.MaxValue, I1 = -1, J1 = -1, Kind = "Reserve", Kept = true };
                    // Every cell the volume reaches into anywhere between the floor and the ceiling (3 x 3 points a cell, four heights),
                    // floor or not: one in the strip by the skin still stops a room going out to the hull through it.
                    for (var j = 0; j < g.Nv; j++)
                        for (var i = 0; i < g.Nu; i++)
                        {
                            var hit = false;
                            for (var k = 0; k < 9 && !hit; k++)
                            {
                                double x = g.X(i) + g.S * (0.05 + 0.45 * (k % 3)), z = g.Z(j) + g.S * (0.05 + 0.45 * (k / 3));
                                for (var u = 0; u < 4 && !hit; u++)
                                    hit = In(x, dk.Floor + 0.05 + (dk.Height - 0.1) * u / 3, z);
                            }
                            if (!hit)
                                continue;
                            if (g.Floor(i, j))
                                g.C[j * g.Nu + i] = 2;
                            (r.I0, r.J0, r.I1, r.J1) = (Math.Min(r.I0, i), Math.Min(r.J0, j), Math.Max(r.I1, i + 1), Math.Max(r.J1, j + 1));
                        }
                    if (r.I1 > r.I0)
                    {
                        rooms.Add(r);
                        g.Prefix();
                    }
                }
            }
    }

    // ---- the brief

    /// <summary>A role from a start's name or a design's ("Militia corvette" ...); Commercial when nothing says.</summary>
    public static string RoleOf(ShipDesign d)
    {
        var line = DesignTemplates.StartRole(d.Name.Replace(" (blank)", ""));
        foreach (var r in Roles)
            if (line.Contains(r, StringComparison.OrdinalIgnoreCase))
                return r;
        return "Commercial";
    }

    /// <summary>The crew a hull carries when the player doesn't say: one per 35 m2 of floor, 2 to 24.</summary>
    public static int CrewFor(double usableM2) => Math.Clamp((int)Math.Round(usableM2 / 35), 2, 24);

    private static List<Spec> Specs(ShipDesign d, Brief b, int layout, List<Grid> gs, double usable, int crew, List<R> kept)
    {
        var order = Enumerable.Range(0, gs.Count).Where(k => gs[k].Usable > 0).OrderBy(k => d.Decks[k].Floor).ToList();
        int bottom = order[0], top = order[^1];
        var middle = order.Count > 2 ? order.Skip(1).Take(order.Count - 2).MaxBy(k => gs[k].Usable) : top;
        var holdFwd = layout == 3;
        int crewDeck = order.Count == 1 ? bottom : holdFwd ? bottom : middle;
        int workDeck = order.Count == 1 ? bottom : holdFwd && order.Count == 2 ? top : bottom;
        var length = (gs.Max(g => g.J1) - gs.Min(g => g.J0)) * gs[0].S;
        double Z(double std, double fwd) => holdFwd ? fwd : std;
        var list = new List<Spec>();
        bool Have(string kind) => kept.Any(k => k.Kind == kind);
        void Add(string kind, string label, double area, double side, double zone, int deck, double[]? at = null)
        {
            list.Add(new(kind, label, area, side, zone, deck, at));
        }
        // A room behind each way aboard, a hold over each cargo door.
        foreach (var p in d.Pieces)
        {
            if (PieceKinds.Find(p.Kind) is not { } pk || pk.Group != "Sockets")
                continue;
            var kind = pk.Needs == "a cargo hold" ? "Hold" : pk.Needs is "any room" or "a room on the lowest deck" && pk.Socket is "dock" or "hatch" or "shaft" or "ramp" or "gangway" ? "Airlock room" : null;
            if (kind is null)
                continue;
            var (at, _) = DesignScene.Spots(d, p).FirstOrDefault();
            if (at is null)
                continue;
            var dk = order.Where(k => d.Decks[k].Floor <= at[1] + 0.6).DefaultIfEmpty(bottom).MaxBy(k => d.Decks[k].Floor);
            if (pk.Needs == "a room on the lowest deck")
                dk = bottom;
            if (kind == "Airlock room")
                Add(kind, "", 5, 1.75, 0.2, dk, [at[0], at[2]]);
            else
                Add(kind, "Cargo hold", Math.Clamp(usable * 0.12, 12, 50), 2.5, 0.5, dk, [at[0], at[2]]);
        }
        if (!Have("Bridge"))
            Add("Bridge", "", Math.Clamp(6 + length * 0.25, 7, 30), 2.0, 0, top);
        if (!Have("Engineering"))
            Add("Engineering", "", Math.Clamp(6 + length * 0.3, 7, 40), 2.0, 1, bottom);
        if (!list.Any(q => q.Kind == "Airlock room") && !Have("Airlock room"))
            Add("Airlock room", "", 5, 1.75, Z(0.2, 0.15), bottom);
        if (length >= 18 && !Have("Reactor"))
            Add("Reactor", "", Math.Clamp(5 + length * 0.12, 6, 24), 2.0, 0.85, bottom);
        var holdShare = b.Role == "Commercial" ? 0.25 : b.Role == "Salvager" ? 0.15 : 0.08;
        var holdArea = usable * holdShare - kept.Where(k => k.Kind == "Hold").Sum(k => k.W * k.L * gs[0].S * gs[0].S) - list.Where(q => q.Kind == "Hold").Sum(q => q.Area);
        for (var n = 0; holdArea >= 6 && n < 4; n++)
        {
            var a = Math.Min(holdArea, 60);
            Add("Hold", n == 0 ? "" : $"Hold {n + 1}", a, 2.0, Z(0.6, 0.2) + n * 0.05, holdFwd ? bottom : workDeck);
            holdArea -= a;
        }
        if (b.Role == "Militia" && !Have("Armoury"))
            Add("Armoury", "", Math.Clamp(usable * 0.04, 5, 14), 1.75, Z(0.3, 0.35), workDeck);
        if (b.Role == "Salvager" && !Have("Workshop"))
            Add("Workshop", "", Math.Clamp(usable * 0.06, 6, 18), 2.0, Z(0.65, 0.3), workDeck);
        if (crew >= 4 && !Have("Mess"))
            Add("Mess", "", Math.Max(8, crew * 2.2), 2.25, Z(0.4, 0.55), crewDeck);
        if (crew >= 6 && !Have("Med bay"))
            Add("Med bay", "", 8, 2.0, Z(0.45, 0.5), crewDeck);
        // Cabins: 6 m2 a bunk, in cabins of one or two.
        var need = crew * 6.0 - kept.Where(k => k.Kind == "Cabin").Sum(k => k.W * k.L * gs[0].S * gs[0].S);
        for (var n = 1; need > 2 && n <= 24; n++)
        {
            var a = need >= 12 ? 12 : Math.Max(6, need);
            Add("Cabin", $"Cabin {n}", a, 1.75, Z(0.35, 0.6) + n * 0.01, crewDeck);
            need -= a;
        }
        if (usable > 300 && !Have("Hydroponics"))
            Add("Hydroponics", "", 12, 2.5, Z(0.5, 0.45), crewDeck);
        // A brief bigger than the floor: the flexible rooms shrink to fit (never under their least side squared).
        var total = list.Sum(q => q.Area);
        if (total > usable * 0.8)
        {
            var f = usable * 0.8 / total;
            for (var k = 0; k < list.Count; k++)
                list[k] = list[k] with { Area = Math.Max(list[k].MinSide * list[k].MinSide, list[k].Area * f) };
        }
        return list;
    }

    // ---- making layouts

    /// <summary>Every layout for a brief (the picture command and a preview); <see cref="Make"/> makes one.</summary>
    public static List<Plan> Propose(ShipDesign d, Brief b) => [.. Enumerable.Range(0, Layouts.Length).Select(k => Make(d, b with { Layout = k }))];

    /// <summary>One layout as plain rooms: <see cref="Plan.Missing"/> says what didn't fit and why.</summary>
    public static Plan Make(ShipDesign d, Brief b)
    {
        var layout = Math.Clamp(b.Layout, 0, Layouts.Length - 1);
        var plan = new Plan { Layout = Layouts[layout], Note = Notes[layout], Role = Roles.Contains(b.Role) ? b.Role : RoleOf(d) };
        if (d.Stacked)
        {
            plan.Missing.Add("A stacked (tower) ship isn't filled yet: lay its rooms by hand");
            return plan;
        }
        var gs = Grids(d, b.Keep, plan.Remarks);
        if (gs is null || gs.All(g => g.Usable == 0))
        {
            plan.Missing.Add("No deck has floor a room fits on");
            return plan;
        }
        var s = gs[0].S;
        var usable = gs.Sum(g => g.Usable) * s * s;
        plan.UsableM2 = usable;
        var crew = b.Crew > 0 ? Math.Min(b.Crew, MaxCrew) : CrewFor(usable);
        plan.Crew = crew;
        var rooms = new List<R>();
        if (b.Keep)
            foreach (var r in d.Rooms)
                if (r.Deck >= 0 && r.Deck < gs.Count)
                    rooms.Add(new R { Deck = r.Deck, Kind = r.Kind, Kept = true, Reached = true, Src = r, Circ = r.Kind is "Corridor" or "Shaft",
                        I0 = (int)Math.Round((r.X0 - gs[0].U0) / s), I1 = (int)Math.Round((r.X1 - gs[0].U0) / s), J0 = (int)Math.Round((r.Z0 - gs[0].V0) / s), J1 = (int)Math.Round((r.Z1 - gs[0].V0) / s) });
        Reserves(d, gs, rooms);
        var corridors = layout is 0 or 1 or 3;
        Circulation(d, gs, rooms, layout, plan);
        var specs = Specs(d, b, layout, gs, usable, crew, rooms.Where(q => q.Kept).ToList());
        // Placement order: what is pinned to a socket first, the bridge and engineering, then the rest by size (open flow: fore to aft,
        // so the chain of rooms grows along the ship).
        var ordered = layout == 2
            ? specs.OrderBy(q => q.Kind is "Bridge" or "Engineering" ? 0 : q.Anchor is null ? 2 : 1).ThenBy(q => q.Zone).ToList()
            : specs.OrderBy(q => q.Anchor is null ? 1 : 0).ThenBy(q => q.Kind switch { "Bridge" => 0, "Engineering" => 1, "Reactor" => 2, _ => 3 }).ThenByDescending(q => q.Area).ToList();
        foreach (var sp in ordered)
        {
            if (rooms.Count(q => !q.Kept) + d.Rooms.Count(r => b.Keep) >= ShipDesign.MaxRooms)
            {
                plan.Missing.Add($"{sp.Kind}: at most {ShipDesign.MaxRooms} rooms");
                continue;
            }
            if (!Place(d, gs, rooms, sp, corridors, layout == 2 && sp.Kind is "Bridge" or "Engineering"))
                plan.Missing.Add($"{(sp.Label.Length > 0 ? sp.Label : sp.Kind)}: no free floor of {sp.MinSide:0.0} m by {sp.Area / sp.MinSide:0.0} m off a room already reached");
        }
        Leftovers(d, gs, rooms, crew * 6.0);
        var cabins = rooms.Where(q => q.Kind == "Cabin").Sum(q => q.W * q.L) * s * s;
        if (cabins < crew * 6 - 0.5)
            plan.Missing.Add($"Cabins hold {Math.Floor(cabins / 6):0} of {crew} crew ({cabins:0} m2, 6 m2 a bunk)");
        Emit(d, gs, rooms, plan, corridors);
        return plan;
    }

    /// <summary>
    /// The corridors and shafts. A corridor runs along the longest clear stretch of its band (the middle, or the port side): the band as
    /// wide as a corridor and every cell of it floor. A shaft stands at the same cells on every deck it joins.
    /// </summary>
    private static void Circulation(ShipDesign d, List<Grid> gs, List<R> rooms, int layout, Plan plan)
    {
        var s = gs[0].S;
        var cw = (int)Math.Round((s > 0.3 ? 1.5 : 1.25) / s);
        var decks = Enumerable.Range(0, gs.Count).Where(k => gs[k].Usable > 0).OrderBy(k => d.Decks[k].Floor).ToList();
        var corr = new Dictionary<int, R>();
        if (layout is 0 or 1 or 3)
            foreach (var k in decks)
            {
                var g = gs[k];
                var ic = CentreCol(d, g) - cw / 2;
                var side = (int)Math.Round(1.75 / s); // the least room either side of a middle corridor
                var (bi, bj0, bj1) = (ic, 0, 0);
                if (layout == 1)
                {
                    // The port-most band whose stretch is nearly as long as the middle's and leaves a room's width to starboard.
                    var (m0, m1) = Stretch(g, ic, cw);
                    for (var i = 0; i < ic; i++)
                    {
                        var (a0, a1) = Stretch(g, i, cw);
                        if (a1 - a0 >= 0.8 * (m1 - m0) && a1 > a0 && FreeRun(g, i + cw, (a0 + a1) / 2) >= (int)Math.Round(2.0 / s))
                        {
                            (bi, bj0, bj1) = (i, a0, a1);
                            break;
                        }
                    }
                    if (bj1 <= bj0)
                        (bi, bj0, bj1) = (ic, m0, m1);
                }
                else
                    (bj0, bj1) = Stretch(g, ic, cw);
                // Room at its ends for the bridge (forward) and engineering (aft), and enough beam for rooms beside it.
                var len = (g.J1 - g.J0) * s;
                var gap = (int)Math.Round(Math.Clamp(len * 0.12, 2.5, 7) / s);
                bj0 = Math.Max(bj0, g.J0 + gap);
                bj1 = Math.Min(bj1, g.J1 - gap);
                var mid = (bj0 + bj1) / 2;
                var wide = layout == 1 ? FreeRun(g, bi + cw, mid) >= (int)Math.Round(2.0 / s) : FreeRun(g, bi + cw, mid) >= side && FreeRunBack(g, bi - 1, mid) >= side;
                if ((bj1 - bj0) * s < 4 || !wide)
                {
                    plan.Remarks.Add($"Deck {k + 1}: too narrow or short for a corridor, its rooms open into each other");
                    continue;
                }
                corr[k] = new R { Deck = k, I0 = bi, I1 = bi + cw, J0 = bj0, J1 = bj1, Kind = "Corridor", Circ = true, Reached = true };
            }
        // Shafts: one place on every deck if there is one, else one for each pair of decks above each other.
        if (decks.Count > 1)
        {
            var sl = (int)Math.Round(1.5 / s);
            var sw = cw;
            var frac = layout switch { 0 => 0.45, 1 => 0.35, 2 => 0.5, _ => 0.65 };
            bool Spot(IList<int> ds, out int si, out int sj)
            {
                (si, sj) = (0, 0);
                var best = double.MaxValue;
                var g0 = gs[ds[0]];
                int lo = ds.Max(k => gs[k].J0), hi = ds.Min(k => gs[k].J1);
                var target = lo + (hi - lo) * frac;
                foreach (var k in ds)
                    if (corr.TryGetValue(k, out var c0))
                        target = Math.Clamp(target, c0.J0, c0.J1 - sl);
                var col = corr.TryGetValue(ds[0], out var c) ? c.I0 : CentreCol(d, g0) - sw / 2;
                foreach (var i in new[] { col, col - sw, col + sw })
                    for (var j = lo; j + sl <= hi; j++)
                    {
                        if (ds.Any(k => gs[k].Blocked(i, j, i + sw, j + sl) > 0))
                            continue;
                        // On a deck with a corridor, the shaft sits in it (it cuts the corridor in two) or right beside it.
                        var cost = Math.Abs(j - target) + (i == col ? 0 : 6);
                        if (cost < best)
                            (best, si, sj) = (cost, i, j);
                    }
                return best < double.MaxValue;
            }
            var groups = new List<List<int>>();
            if (Spot(decks, out var ai, out var aj))
                foreach (var k in decks)
                    AddShaft(gs, rooms, corr, k, ai, aj, sw, sl);
            else
                for (var n = 0; n + 1 < decks.Count; n++)
                {
                    var pair = new[] { decks[n], decks[n + 1] };
                    if (Spot(pair, out var pi, out var pj))
                        foreach (var k in pair)
                            if (!rooms.Any(q => q.Deck == k && q.Kind == "Shaft" && q.I0 == pi && q.J0 == pj))
                                AddShaft(gs, rooms, corr, k, pi, pj, sw, sl);
                    else
                        plan.Missing.Add($"Shaft: no place a ladder well joins decks {pair[0] + 1} and {pair[1] + 1}");
                }
        }
        foreach (var c in corr.Values)
        {
            // A corridor cut by a shaft is two corridors, each opening into the shaft.
            var cut = rooms.FirstOrDefault(q => q.Deck == c.Deck && q.Kind == "Shaft" && q.I0 < c.I1 && q.I1 > c.I0 && q.J0 < c.J1 && q.J1 > c.J0);
            var parts = cut is null ? [c] : new[] { new R { Deck = c.Deck, I0 = c.I0, I1 = c.I1, J0 = c.J0, J1 = cut.J0, Kind = "Corridor", Circ = true, Reached = true },
                new R { Deck = c.Deck, I0 = c.I0, I1 = c.I1, J0 = cut.J1, J1 = c.J1, Kind = "Corridor", Circ = true, Reached = true } };
            foreach (var p in parts)
                if (p.L * s >= 1 && gs[p.Deck].Blocked(p.I0, p.J0, p.I1, p.J1) == 0)
                {
                    rooms.Add(p);
                    gs[p.Deck].Mark(p, 2);
                    gs[p.Deck].Prefix();
                }
        }
        // A shaft beside a corridor (not in it) must still open into it; a deck with no corridor reaches its rooms from the shaft.
    }

    private static void AddShaft(List<Grid> gs, List<R> rooms, Dictionary<int, R> corr, int k, int i, int j, int w, int l)
    {
        var r = new R { Deck = k, I0 = i, I1 = i + w, J0 = j, J1 = j + l, Kind = "Shaft", Circ = true, Reached = true };
        rooms.Add(r);
        gs[k].Mark(r, 2);
        gs[k].Prefix();
    }

    /// <summary>The column at the deck's middle (its body's centreline).</summary>
    private static int CentreCol(ShipDesign d, Grid g)
    {
        var cx = DesignSlice.DeckBody(d, d.Decks[g.Deck])?.CopyX(0) ?? 0;
        return (int)Math.Round((cx - g.U0) / g.S);
    }

    /// <summary>The longest run of rows where the band [i, i+w) is free floor all across: Karl's longest stretch without clipping.</summary>
    private static (int J0, int J1) Stretch(Grid g, int i, int w)
    {
        int best0 = 0, best1 = 0, run = -1;
        for (var j = 0; j <= g.Nv; j++)
        {
            var ok = j < g.Nv && g.Blocked(i, j, i + w, j + 1) == 0;
            if (ok && run < 0) run = j;
            if (!ok && run >= 0)
            {
                if (j - run > best1 - best0) (best0, best1) = (run, j);
                run = -1;
            }
        }
        return (best0, best1);
    }

    private static int FreeRun(Grid g, int i, int j)
    {
        var n = 0;
        while (g.Free(i + n, j)) n++;
        return n;
    }

    private static int FreeRunBack(Grid g, int i, int j)
    {
        var n = 0;
        while (g.Free(i - n, j)) n++;
        return n;
    }

    // ---- placing a room

    /// <summary>Rooms open into a corridor or a shaft where one is beside them.</summary>
    private static bool CrewKind(string k) => k is "Cabin" or "Mess" or "Med bay" or "Armoury" or "Hydroponics" or "Airlock room" or "Workshop";

    /// <summary>Who a room likes beside it (+) and doesn't (-).</summary>
    private static double Likes(string a, string b) => (a, b) switch
    {
        ("Reactor", "Engineering") or ("Engineering", "Reactor") => 1.5,
        ("Mess", "Cabin") or ("Cabin", "Mess") => 0.4,
        ("Workshop", "Hold") or ("Hold", "Workshop") => 0.8,
        ("Armoury", "Airlock room") or ("Airlock room", "Armoury") => 0.6,
        ("Airlock room", "Hold") or ("Hold", "Airlock room") => 0.4,
        ("Med bay", "Mess") or ("Mess", "Med bay") => 0.3,
        ("Bridge", "Reactor") or ("Reactor", "Bridge") => -2,
        ("Cabin", "Engineering") or ("Engineering", "Cabin") or ("Cabin", "Reactor") or ("Reactor", "Cabin") => -1,
        ("Cabin", "Hold") or ("Hold", "Cabin") => -0.3,
        _ => 0,
    };

    /// <summary>Shared wall of two rooms on one deck, in cells (0 when they don't meet side to side).</summary>
    private static int Shared(R a, int i0, int j0, int i1, int j1)
    {
        if (a.I1 == i0 || i1 == a.I0)
            return Math.Max(0, Math.Min(a.J1, j1) - Math.Max(a.J0, j0));
        if (a.J1 == j0 || j1 == a.J0)
            return Math.Max(0, Math.Min(a.I1, i1) - Math.Max(a.I0, i0));
        return 0;
    }

    /// <summary>
    /// Candidate rectangles across each side of a room: runs of free floor along its first row out from that side, each started flush
    /// against what stops the run or the room's own end (so rooms pack without slivers), and its depth out from the side.
    /// The visitor gets the rectangle's along extent and the deepest it can go free.
    /// </summary>
    private static void Around(Grid g, R r, int minLen, int maxLen, int ov, Action<Func<int, (int, int, int, int)>, int, int> visit)
    {
        Span<int> starts = stackalloc int[2], ends = stackalloc int[2];
        for (var side = 0; side < 4; side++)
        {
            var alongJ = side < 2;
            int a0 = alongJ ? r.J0 : r.I0, a1 = alongJ ? r.J1 : r.I1;
            var c0 = side switch { 0 => r.I1, 1 => r.I0, 2 => r.J1, _ => r.J0 };
            var dir = side % 2 == 0 ? 1 : -1;
            var first = dir > 0 ? c0 : c0 - 1;
            bool F(int a) => alongJ ? g.Free(first, a) : g.Free(a, first);
            var lim = alongJ ? g.Nv : g.Nu;
            for (var a = Math.Max(0, a0 - maxLen); a < Math.Min(lim, a1 + maxLen); )
            {
                if (!F(a)) { a++; continue; }
                var s0 = a;
                while (a < lim && F(a)) a++;
                var s1 = a; // a free run [s0, s1) along the side's line
                if (Math.Min(s1, a1) - Math.Max(s0, a0) < ov)
                    continue;
                // Starts: flush with the run's start, with the room's start; ends: flush with the run's end, with the room's end.
                var n = 0;
                starts[n++] = s0;
                if (a0 > s0 && a0 < s1) starts[n++] = a0;
                for (var e = 0; e < n; e++)
                    for (var len = minLen; len <= Math.Min(maxLen, s1 - starts[e]); len++)
                    {
                        int lo = starts[e], hi = lo + len;
                        if (Math.Min(hi, a1) - Math.Max(lo, a0) < ov)
                            continue;
                        Go(lo, hi);
                    }
                // And between (every other cell): a hull that narrows past the first row leaves room only in its middle.
                for (var len = minLen; len <= Math.Min(maxLen, s1 - s0 - 2); len += 2)
                    for (var lo = s0 + 1; lo + len < s1; lo += 2)
                        if (lo != a0 && Math.Min(lo + len, a1) - Math.Max(lo, a0) >= ov)
                            Go(lo, lo + len);
                ends[0] = s1;
                var m = a1 > s0 && a1 < s1 ? 2 : 1;
                ends[1] = a1;
                for (var e = 0; e < m; e++)
                    for (var len = minLen; len <= Math.Min(maxLen, ends[e] - s0); len++)
                    {
                        int lo = ends[e] - len, hi = ends[e];
                        if (lo == s0 || lo == a0 || Math.Min(hi, a1) - Math.Max(lo, a0) < ov)
                            continue; // (already tried from its start)
                        Go(lo, hi);
                    }
            }

            void Go(int lo, int hi)
            {
                (int, int, int, int) Rect(int depth) => alongJ
                    ? (dir > 0 ? (c0, lo, c0 + depth, hi) : (c0 - depth, lo, c0, hi))
                    : (dir > 0 ? (lo, c0, hi, c0 + depth) : (lo, c0 - depth, hi, c0));
                // The deepest it goes free (blocked cells only grow with depth: a binary search).
                int okD = 0, bad = Math.Max(alongJ ? g.Nu : g.Nv, 1) + 1;
                while (bad - okD > 1)
                {
                    var m = (okD + bad) / 2;
                    var (i0, j0, i1, j1) = Rect(m);
                    if (g.Blocked(i0, j0, i1, j1) == 0) okD = m; else bad = m;
                }
                if (okD > 0)
                    visit(Rect, okD, hi - lo);
            }
        }
    }

    private static bool Place(ShipDesign d, List<Grid> gs, List<R> rooms, Spec sp, bool corridors, bool free = false)
    {
        var s = gs[0].S;
        var minSide = Math.Max(1, (int)Math.Ceiling(sp.MinSide / s - 1e-6));
        var target = sp.Area / (s * s);
        var maxLen = Math.Max(minSide, (int)Math.Ceiling(target / minSide * 1.3));
        var ov = (int)Math.Ceiling(DoorWall / s - 1e-6);
        var best = double.MinValue;
        R? pick = null;
        var mustCirc = corridors && CrewKind(sp.Kind);
        for (var pass = 0; pass < 2 && pick is null; pass++)
        {
            var anchors = rooms.Where(q => q.Reached && (pass == 1 || !mustCirc || q.Circ)).ToList();
            if (anchors.Count == 0 || free)
            {
                // The first room of a ship with no corridor or shaft, or an open flow's bridge and engineering (the ends the rooms
                // grow between): anywhere on the floor, by the same score.
                foreach (var g in gs.Where(g => g.Usable > 0))
                    Seed(d, gs, rooms, g, sp, minSide, target, ref best, ref pick);
                if (anchors.Count == 0)
                    break;
            }
            foreach (var a in anchors)
            {
                var g = gs[a.Deck];
                Around(g, a, minSide, maxLen, ov, (rect, deep, len) =>
                {
                    if (deep < minSide)
                        return;
                    var want = Math.Clamp((int)Math.Round(target / len), minSide, deep);
                    Try(rect(want));
                    if (deep != want && deep <= want * 2)
                        Try(rect(deep));
                });
                void Try((int I0, int J0, int I1, int J1) q)
                {
                    var sc = Score(d, gs, rooms, sp, q, g, target);
                    if (sc > best)
                        (best, pick) = (sc, new R { Deck = g.Deck, I0 = q.I0, J0 = q.J0, I1 = q.I1, J1 = q.J1 });
                }
            }
        }
        if (pick is null)
            return false;
        pick.Kind = sp.Kind;
        pick.Label = sp.Label;
        pick.Reached = true;
        rooms.Add(pick);
        gs[pick.Deck].Mark(pick, 2);
        gs[pick.Deck].Prefix();
        return true;
    }

    /// <summary>A first room anywhere on a deck: every free cell as its fore-port corner.</summary>
    private static void Seed(ShipDesign d, List<Grid> gs, List<R> rooms, Grid g, Spec sp, int minSide, double target, ref double best, ref R? pick)
    {
        var maxW = Math.Max(minSide, (int)Math.Ceiling(target / minSide * 1.3));
        for (var j = g.J0; j < g.J1; j++)
            for (var i = 0; i < g.Nu; i++)
            {
                if (!g.Free(i, j) || g.Free(i - 1, j) && g.Free(i, j - 1))
                    continue; // (only cells against something: rooms pack)
                for (var w = minSide; w <= maxW && i + w <= g.Nu; w++)
                {
                    var l = Math.Max(minSide, (int)Math.Round(target / w));
                    if (g.Blocked(i, j, i + w, j + l) > 0)
                    {
                        if (g.Blocked(i, j, i + w, j + minSide) > 0)
                            break;
                        continue;
                    }
                    var sc = Score(d, gs, rooms, sp, (i, j, i + w, j + l), g, target);
                    if (sc > best)
                        (best, pick) = (sc, new R { Deck = g.Deck, I0 = i, J0 = j, I1 = i + w, J1 = j + l });
                }
            }
    }

    /// <summary>How much of the ring round a rectangle is hull or rooms (0 to 1): high when it packs snugly.</summary>
    private static double Hug(Grid g, (int I0, int J0, int I1, int J1) q)
    {
        var ring = 2 * (q.I1 - q.I0 + q.J1 - q.J0) + 4;
        return (double)g.Blocked(q.I0 - 1, q.J0 - 1, q.I1 + 1, q.J1 + 1) / ring;
    }

    private static double Score(ShipDesign d, List<Grid> gs, List<R> rooms, Spec sp, (int I0, int J0, int I1, int J1) q, Grid g, double target)
    {
        int w = q.I1 - q.I0, l = q.J1 - q.J0;
        double area = w * l;
        if (area < target * 0.55 || area > target * 1.8)
            return double.MinValue;
        var sc = -2.5 * Math.Abs(area - target) / target;
        sc += 3 * Hug(g, q);
        var aspect = Math.Max(w, l) / (double)Math.Min(w, l);
        var maxAspect = sp.Kind is "Hold" or "Engineering" ? 4.5 : 3;
        if (aspect > maxAspect)
            sc -= (aspect - maxAspect) * 0.8;
        // Its zone along the ship (fraction of the deck's length), or its socket.
        var zf = ((q.J0 + q.J1) / 2.0 - g.J0) / Math.Max(1, g.J1 - g.J0);
        sc -= (sp.Kind is "Bridge" or "Engineering" ? 12 : sp.Kind == "Reactor" ? 7 : 4) * Math.Abs(zf - sp.Zone);
        if (sp.Anchor is { } at)
        {
            double cx = g.X(q.I0) + w * g.S / 2, cz = g.Z(q.J0) + l * g.S / 2;
            // A room behind a socket reaches its door: the nearest point of the box to it.
            double dx = Math.Max(0, Math.Max(g.X(q.I0) - at[0], at[0] - g.X(q.I1))), dz = Math.Max(0, Math.Max(g.Z(q.J0) - at[1], at[1] - g.Z(q.J1)));
            sc -= Math.Sqrt(dx * dx + dz * dz) * 1.5 + Math.Abs(cz - at[1]) * 0.1 + 0 * cx;
            sc += sp.Deck == g.Deck ? 0 : -3;
        }
        if (sp.Deck != g.Deck)
            sc -= 5 * Math.Abs(DeckRank(d, gs, sp.Deck) - DeckRank(d, gs, g.Deck));
        foreach (var o in rooms)
            if (o.Deck == g.Deck && Shared(o, q.I0, q.J0, q.I1, q.J1) > 0)
                sc += Likes(sp.Kind, o.Kind);
        return sc;
    }

    private static int DeckRank(ShipDesign d, List<Grid> gs, int deck) => Enumerable.Range(0, gs.Count).Count(k => gs[k].Usable > 0 && d.Decks[k].Floor < d.Decks[deck].Floor);

    // ---- what is left over

    /// <summary>
    /// The floor left over (Karl, 2026-12-02): beside each room, the longest clear stretch with a box as wide as its narrowest point. One
    /// that lines up with a room's whole side joins it; else it is a store of its own. Biggest first, until nothing worth a room is left.
    /// </summary>
    private static void Leftovers(ShipDesign d, List<Grid> gs, List<R> rooms, double crewNeed)
    {
        var s = gs[0].S;
        var minSide = (int)Math.Ceiling(1.0 / s - 1e-6);
        var ov = (int)Math.Ceiling(DoorWall / s - 1e-6);
        var minArea = 2.0 / (s * s);
        var cap = Math.Max(MaxLeftover, gs.Sum(g => g.Usable) * s * s / 40) / (s * s); // (a big ship's stores are bigger: the room cap is 120)
        var crewArea = rooms.Where(q => q.Kind == "Cabin").Sum(q => q.W * q.L) * s * s;
        for (var guard = 0; guard < 400 && rooms.Count < ShipDesign.MaxRooms; guard++)
        {
            double best = 0;
            (R A, int Deck, (int, int, int, int) Q)? pick = null;
            foreach (var a in rooms)
            {
                if (!a.Reached)
                    continue;
                var g = gs[a.Deck];
                Around(g, a, minSide, g.Nv, ov, (rect, deep, len) =>
                {
                    if (deep < 1)
                        return;
                    var q = rect(Math.Min(deep, Math.Max(1, (int)(cap / len))));
                    var (i0, j0, i1, j1) = q;
                    double area = (i1 - i0) * (j1 - j0);
                    // A sliver under a room's least side joins the room beside it only: never a room of its own.
                    var thin = Math.Min(i1 - i0, j1 - j0) < minSide;
                    if (area < (thin ? 1 : minArea) || area > cap)
                        return;
                    var sc = area * (1 + Hug(g, q));
                    if (sc > best)
                        (best, pick) = (sc, (a, a.Deck, q));
                });
            }
            if (pick is not { } p)
                return;
            var (I0, J0, I1, J1) = p.Q;
            var gr = gs[p.Deck];
            // Join the room it lines up with along a whole side, if any can grow (not a shaft, corridor or airlock).
            // (a room grows by at most half again, or 4 m2, and never past MaxLeftover or its own kind's sense: no 300 m2 cabin)
            var add = (I1 - I0) * (J1 - J0);
            var join = rooms.FirstOrDefault(o => o.Deck == p.Deck && !o.Kept && !o.Circ && o.Kind is not ("Airlock room" or "Bridge") &&
                ((o.J0 == J0 && o.J1 == J1 && (o.I1 == I0 || o.I0 == I1)) || (o.I0 == I0 && o.I1 == I1 && (o.J1 == J0 || o.J0 == J1))) &&
                (o.W * o.L + add <= Math.Max(o.W * o.L * 1.5, o.W * o.L + 4 / (s * s)) && o.W * o.L + add <= cap || Math.Min(I1 - I0, J1 - J0) < minSide));
            var thinQ = Math.Min(I1 - I0, J1 - J0) < minSide;
            if (join is not null)
            {
                (join.I0, join.J0, join.I1, join.J1) = (Math.Min(join.I0, I0), Math.Min(join.J0, J0), Math.Max(join.I1, I1), Math.Max(join.J1, J1));
                gr.Mark(join, 2);
            }
            else if (thinQ)
            {
                // A strip too thin for a room that no room lines up with: left to the rooms out to the hull, or empty.
                var r0 = new R { Deck = p.Deck, I0 = I0, J0 = J0, I1 = I1, J1 = J1 };
                for (var j = J0; j < J1; j++)
                    for (var i = I0; i < I1; i++)
                        if (gr.C[j * gr.Nu + i] == 1)
                            gr.C[j * gr.Nu + i] = 3; // (spent: no longer free, not a room)
                _ = r0;
            }
            else
            {
                // A cabin while the crew is short of bunks, else a store.
                var a = (I1 - I0) * (J1 - J0) * s * s;
                var kind = crewArea < crewNeed && a <= 14 ? "Cabin" : "Hold";
                if (kind == "Cabin")
                    crewArea += a;
                var r = new R { Deck = p.Deck, I0 = I0, J0 = J0, I1 = I1, J1 = J1, Kind = kind, Label = kind == "Hold" ? "Store" : "", Reached = true };
                rooms.Add(r);
                gr.Mark(r, 2);
            }
            gr.Prefix();
        }
    }

    // ---- into rooms

    private static void Emit(ShipDesign d, List<Grid> gs, List<R> rooms, Plan plan, bool corridors)
    {
        var s = gs[0].S;
        var fresh = rooms.Where(q => !q.Kept).ToList();
        var idx = new Dictionary<R, int>();
        var cab = 0;
        foreach (var q in fresh.OrderBy(q => q.Deck).ThenBy(q => q.J0).ThenBy(q => q.I0))
        {
            var g = gs[q.Deck];
            var label = q.Label;
            if (q.Kind == "Cabin")
                label = $"Cabin {++cab}";
            var r = new Room { Deck = q.Deck, X0 = Math.Round(g.X(q.I0), 3), X1 = Math.Round(g.X(q.I1), 3), Z0 = Math.Round(g.Z(q.J0), 3), Z1 = Math.Round(g.Z(q.J1), 3), Kind = q.Kind, Label = label };
            r.KindDefaults();
            idx[q] = plan.Rooms.Count;
            plan.Rooms.Add(r);
        }
        // Out to the hull: a room with no room beyond a side (on its deck, over its length) follows the skin there; a room at the deck's
        // fore or aft end with nothing past it runs on into the nose or the stern.
        foreach (var q in fresh)
        {
            if (q.Kind == "Shaft")
                continue;
            bool Beyond(Func<R, bool> side) => rooms.Any(o => o != q && o.Deck == q.Deck && Math.Min(q.J1, o.J1) - Math.Max(q.J0, o.J0) > 0 && side(o));
            bool left = !Beyond(o => o.I1 <= q.I0), right = !Beyond(o => o.I0 >= q.I1);
            var r = plan.Rooms[idx[q]];
            // (the designer doesn't know a mount's reserve: a side with only a reserve beyond it would go out through it, so not at all)
            bool Real(Func<R, bool> side) => rooms.Any(o => o != q && o.Kind != "Reserve" && o.Deck == q.Deck && Math.Min(q.J1, o.J1) - Math.Max(q.J0, o.J0) > 0 && side(o));
            var through = !left && !Real(o => o.I1 <= q.I0) || !right && !Real(o => o.I0 >= q.I1);
            r.ToHull = (left || right) && !through;
            if (!r.ToHull)
                continue;
            bool Past(Func<R, bool> end) => rooms.Any(o => o != q && o.Deck == q.Deck && Math.Min(q.I1, o.I1) - Math.Max(q.I0, o.I0) > 0 && end(o));
            var g = gs[q.Deck];
            r.RunOn = !Past(o => o.J1 <= q.J0) && !AnyFloor(g, q.I0, q.I1, q.J0 - 2, q.J0 - 1);
            r.RunAft = !Past(o => o.J0 >= q.J1) && !AnyFloor(g, q.I0, q.I1, q.J1 + 1, q.J1 + 2);
        }
        // In a corridor layout two rooms that both open off a corridor or a shaft get no door between them (cabins aren't walk-throughs).
        if (corridors)
        {
            var ov = (int)Math.Ceiling(DoorWall / s - 1e-6);
            bool OffCirc(R a) => rooms.Any(o => o.Circ && o.Deck == a.Deck && Shared(o, a.I0, a.J0, a.I1, a.J1) >= ov);
            for (var x = 0; x < fresh.Count; x++)
                for (var y = x + 1; y < fresh.Count; y++)
                {
                    var (a, b) = (fresh[x], fresh[y]);
                    if (a.Deck == b.Deck && !a.Circ && !b.Circ && Shared(a, b.I0, b.J0, b.I1, b.J1) >= ov && OffCirc(a) && OffCirc(b)
                        && !(a.Kind == b.Kind && a.Kind is "Hold" or "Engineering") && Likes(a.Kind, b.Kind) < 1)
                        plan.Walls.Add((idx[a], idx[b]));
                }
        }
        plan.CoveredM2 = fresh.Sum(q => q.W * q.L) * s * s + rooms.Where(q => q.Kept && q.Kind != "Reserve").Sum(q => Math.Max(0, q.W * q.L)) * s * s;
    }

    /// <summary>Is any cell in columns [i0,i1) of rows [ja, jb] floor (free or not)?</summary>
    private static bool AnyFloor(Grid g, int i0, int i1, int ja, int jb)
    {
        for (var j = ja; j <= jb; j++)
            for (var i = i0; i < i1; i++)
                if (g.Floor(i, j))
                    return true;
        return false;
    }

    /// <summary>
    /// Puts a plan in the design (the <c>fillRooms</c> op): without keep, every room, door and passage goes first (pieces' rooms cleared).
    /// The new rooms get ids, and the doors the layout takes out are Wall markers (or, with manual doors, the layout's doors are placed).
    /// Returns the first new room's id (0 if none).
    /// </summary>
    public static int Apply(ShipDesign d, Plan plan, bool keep)
    {
        if (!keep)
        {
            d.Rooms.Clear();
            d.Doors.Clear();
            d.Passages.Clear();
            foreach (var p in d.Pieces)
                p.Room = 0;
        }
        var first = 0;
        var made = new List<Room>();
        foreach (var src in plan.Rooms)
        {
            if (d.Rooms.Count >= ShipDesign.MaxRooms)
                break;
            var r = Room.FromJson(src.ToJson(), d.NewId());
            if (first == 0)
                first = r.Id;
            d.Rooms.Add(r);
            made.Add(r);
        }
        var walls = new HashSet<(int, int)>(plan.Walls.Where(w => w.A < made.Count && w.B < made.Count));
        foreach (var (a, b) in walls)
            if (!d.ManualDoors)
                d.Doors.Add(new RoomDoor { Id = d.NewId(), A = made[a].Id, B = made[b].Id, Kind = "Wall" });
        if (d.ManualDoors)
        {
            // Placed doors on every wall the layout opens: rooms side by side with a door's width of wall.
            for (var x = 0; x < made.Count; x++)
                for (var y = x + 1; y < made.Count; y++)
                {
                    var (a, b) = (made[x], made[y]);
                    if (a.Deck != b.Deck || walls.Contains((x, y)))
                        continue;
                    var oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
                    var ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                    var side = oz >= DoorWall - 0.01 && (Math.Abs(a.X1 - b.X0) < 0.02 || Math.Abs(b.X1 - a.X0) < 0.02)
                        || ox >= DoorWall - 0.01 && (Math.Abs(a.Z1 - b.Z0) < 0.02 || Math.Abs(b.Z1 - a.Z0) < 0.02);
                    if (side)
                        d.Doors.Add(new RoomDoor { Id = d.NewId(), A = a.Id, B = b.Id, Kind = "Door", W = 0.9, H = 2.1 });
                }
        }
        return first;
    }

    /// <summary>The layouts as data for a page or a panel: name, note, rooms (as the design saves them), cover and what is missing.</summary>
    public static JsonObject ToJson(Plan p) => new()
    {
        ["layout"] = p.Layout, ["note"] = p.Note, ["crew"] = p.Crew, ["role"] = p.Role,
        ["usable"] = Math.Round(p.UsableM2, 1), ["covered"] = Math.Round(p.CoveredM2, 1),
        ["rooms"] = new JsonArray([.. p.Rooms.Select(r => (JsonNode)r.ToJson())]),
        ["missing"] = new JsonArray([.. p.Missing.Select(m => (JsonNode)m)]),
        ["remarks"] = new JsonArray([.. p.Remarks.Select(m => (JsonNode)m)]),
    };

    // ---- one room in the free floor

    /// <summary>
    /// The room "Add a room here" lays: the biggest box of free floor on the deck that holds the cell under the pointer (plan point u, v),
    /// bounded by the hull and the rooms already there, and whether it goes out to the hull and on into the nose or the stern as the fill's
    /// rooms do. Null when there is no free floor there (a stacked ship, a point off the floor or in a room).
    /// </summary>
    public static (double X0, double X1, double Z0, double Z1, bool ToHull, bool RunOn, bool RunAft)? FreeBox(ShipDesign d, int deck, double u, double v)
    {
        if (d.Stacked || deck < 0 || deck >= d.Decks.Count)
            return null;
        var gs = Grids(d, true, []);
        if (gs is null)
            return null;
        Reserves(d, gs, []);
        var g = gs[deck];
        var s = g.S;
        int ic = (int)Math.Floor((u - g.U0) / s), jc = (int)Math.Floor((v - g.V0) / s);
        if (!g.Free(ic, jc))
        {
            // (a point on a wall or just past a room's edge: the nearest free cell within half a metre)
            var reach = (int)Math.Ceiling(0.5 / s);
            var near = int.MaxValue;
            var (bi, bj) = (ic, jc);
            for (var dj = -reach; dj <= reach; dj++)
                for (var di = -reach; di <= reach; di++)
                    if (di * di + dj * dj < near && g.Free(ic + di, jc + dj))
                        (near, bi, bj) = (di * di + dj * dj, ic + di, jc + dj);
            if (near == int.MaxValue)
                return null;
            (ic, jc) = (bi, bj);
        }
        // Each row's free run left and right of the pointer's column, then every band of rows through the pointer's row: the band as
        // wide as its narrowest row; the biggest wins (the squarer on a tie).
        int Left(int j)
        {
            if (!g.Free(ic, j))
                return -1;
            var n = 0;
            while (g.Free(ic - n - 1, j))
                n++;
            return n;
        }
        int Right(int j)
        {
            if (!g.Free(ic, j))
                return -1;
            var n = 0;
            while (g.Free(ic + n + 1, j))
                n++;
            return n;
        }
        var lf = new int[g.Nv];
        var rt = new int[g.Nv];
        for (var j = 0; j < g.Nv; j++)
            (lf[j], rt[j]) = (Left(j), Right(j));
        double best = -1;
        (int I0, int J0, int I1, int J1) q = (ic, jc, ic + 1, jc + 1);
        int l0 = int.MaxValue, r0 = int.MaxValue;
        for (var ja = jc; ja >= 0 && lf[ja] >= 0; ja--)
        {
            (l0, r0) = (Math.Min(l0, lf[ja]), Math.Min(r0, rt[ja]));
            int l = l0, r = r0;
            for (var jb = jc; jb < g.Nv && lf[jb] >= 0; jb++)
            {
                (l, r) = (Math.Min(l, lf[jb]), Math.Min(r, rt[jb]));
                int w = l + r + 1, len = jb - ja + 1;
                var sc = w * len - 0.001 * Math.Abs(w - len);
                if (sc > best)
                    (best, q) = (sc, (ic - l, ja, ic + r + 1, jb + 1));
            }
        }
        var (i0, j0, i1, j1) = q;
        // Out to the hull on a side with no room beyond it over the box's length; on into the nose or the stern past an end with no floor.
        bool Taken(int a, int b)
        {
            for (var j = j0; j < j1; j++)
                for (var i = Math.Max(a, 0); i < Math.Min(b, g.Nu); i++)
                    if (g.C[j * g.Nu + i] == 2)
                        return true;
            return false;
        }
        bool left = !Taken(0, i0), right = !Taken(i1, g.Nu);
        var toHull = left || right;
        var runOn = toHull && !AnyFloor(g, i0, i1, j0 - 2, j0 - 1);
        var runAft = toHull && !AnyFloor(g, i0, i1, j1 + 1, j1 + 2);
        return (Math.Round(g.X(i0), 3), Math.Round(g.X(i1), 3), Math.Round(g.Z(j0), 3), Math.Round(g.Z(j1), 3), toHull, runOn, runAft);
    }
}
