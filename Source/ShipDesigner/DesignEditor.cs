using System.Text.Json.Nodes;

namespace CallOfSlop.ShipDesigner;

/// <summary>
/// The designer's edits: one command at a time, as JSON (<c>{"op": "movePiece", "id": 7, ...}</c>), each kept for undo. A drag sends many commands
/// with <c>"merge": true</c> after its first, so one drag is one undo step. The page and the game send the same commands.
/// </summary>
public sealed class DesignEditor
{
    public ShipDesign Design { get; private set; }
    private readonly List<string> _undo = [], _redo = [];
    private const int MaxUndo = 200;

    public DesignEditor(ShipDesign d) => Design = d;

    public bool CanUndo => _undo.Count > 0;
    public bool CanRedo => _redo.Count > 0;
    /// <summary>The id created or selected by the last successful <see cref="Apply"/> (0 when none).</summary>
    public int LastId { get; private set; }

    public bool Undo()
    {
        if (_undo.Count == 0)
            return false;
        _redo.Add(Design.ToJson(false));
        Design = ShipDesign.FromJson(_undo[^1]);
        _undo.RemoveAt(_undo.Count - 1);
        LastId = 0;
        return true;
    }

    public bool Redo()
    {
        if (_redo.Count == 0)
            return false;
        _undo.Add(Design.ToJson(false));
        Design = ShipDesign.FromJson(_redo[^1]);
        _redo.RemoveAt(_redo.Count - 1);
        LastId = 0;
        return true;
    }

    /// <summary>Runs one command; returns "" when it worked, else why it didn't (the design is left as it was).</summary>
    public string Apply(string json)
    {
        LastId = 0;
        JsonObject o;
        try { o = JsonNode.Parse(json)!.AsObject(); }
        catch (Exception e) { return "bad command: " + e.Message; }
        var before = Design.ToJson(false);
        string why;
        try { why = Run(o); if (why.Length == 0) DesignHangar.Fit(Design); }
        catch (Exception e) { why = e.Message; }
        if (why.Length > 0)
        {
            Design = ShipDesign.FromJson(before);
            return why;
        }
        LastId = (int?)o["id"] ?? 0;
        // Ids are made afresh when a design is read back, so undo keeps the design's text, and the ids stay as long as nothing is undone.
        if (!((bool?)o["merge"] ?? false))
        {
            _undo.Add(before);
            if (_undo.Count > MaxUndo)
                _undo.RemoveAt(0);
            _redo.Clear();
        }
        return "";
    }

    private static double D(JsonObject o, string k, double or = 0) => o[k] is null ? or : (double)o[k]!;
    private static int I(JsonObject o, string k, int or = 0) => o[k] is null ? or : (int)o[k]!;
    private static string Str(JsonObject o, string k, string or = "") => (string?)o[k] ?? or;
    /// <summary>The default door for each pair of rooms on one deck that share a door's width of wall and have a door or a Wall marker
    /// of no kind yet (Karl, 2026-12-02: a taken-out door is not made again). None in manual placement. Returns how many it made.</summary>
    private static int AutoDoors(ShipDesign d)
    {
        var n = 0;
        foreach (var a in d.ManualDoors ? Enumerable.Empty<Room>() : d.Rooms) // (manual placement: the player places every door)
            foreach (var b in d.Rooms)
            {
                if (a.Id >= b.Id || a.Deck != b.Deck || a.Group != 0 && a.Group == b.Group || d.Doors.Any(q => (q.Kind == "Door" || q.Kind == "Wall") && q.Joins(a, b)))
                    continue;
                var oz = Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0);
                var ox = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0);
                var alongZ = oz >= 0.89 && (Math.Abs(a.X1 - b.X0) < 0.02 || Math.Abs(b.X1 - a.X0) < 0.02);
                var alongX = ox >= 0.89 && (Math.Abs(a.Z1 - b.Z0) < 0.02 || Math.Abs(b.Z1 - a.Z0) < 0.02);
                if (!alongZ && !alongX || d.Doors.Count >= ShipDesign.MaxRooms * 2)
                    continue;
                d.Doors.Add(new RoomDoor { Id = d.NewId(), A = a.Id, B = b.Id, Kind = "Door", W = 0.9, H = 2.1 });
                n++;
            }
        return n;
    }

    private static double Snap(double v, double step) => step <= 0 ? v : Math.Round(v / step) * step;

    private string Run(JsonObject o)
    {
        var d = Design;
        var op = Str(o, "op");
        HullBody H() => d.Hull(I(o, "hull")) ?? throw new InvalidOperationException("no such hull");
        Piece P() => d.PieceById(I(o, "id")) ?? throw new InvalidOperationException("no such piece");
        Room Rm() => d.RoomById(I(o, "id")) ?? throw new InvalidOperationException("no such room");
        switch (op)
        {
            case "load":
                Design = ShipDesign.FromJson(Str(o, "json"));
                return "";
            case "start":
                Design = DesignTemplates.Start(Str(o, "name", "New Horizon"));
                return "";
            case "rename":
                d.Name = Str(o, "name", d.Name).Trim();
                if (d.Name.Length is 0 or > 60)
                    return "a name is 1 to 60 characters";
                return "";

            // ---- hulls
            case "addHull":
            {
                if (d.Hulls.Count >= ShipDesign.MaxHulls)
                    return $"at most {ShipDesign.MaxHulls} hull bodies";
                var h = DesignTemplates.Body(d, Str(o, "preset", "Main hull"));
                if (o["x"] is not null) { h.X = D(o, "x"); h.Y = D(o, "y"); h.Z = D(o, "z"); }
                d.Hulls.Add(h);
                return "";
            }
            case "connect":
            {
                // A connection lofted from a skin point to another (Karl, 2026-11-24): to a point on a body already there, or to a new body
                // set out along the first point's normal at a distance. Placed again as the page's sliders move: "replace" names the
                // last placing's join and body, which go first.
                if (d.JoinById(I(o, "replaceJoin")) is { } oldJ)
                    d.Joins.Remove(oldJ);
                if (I(o, "replaceHull") is var rh and > 0 && d.Hull(rh) is { } oldH && d.Hulls.Count > 1)
                {
                    d.Hulls.Remove(oldH);
                    d.Pieces.RemoveAll(p => p.Hull == oldH.Id);
                    d.Joins.RemoveAll(j => j.A.Hull == oldH.Id || j.B.Hull == oldH.Id);
                }
                if (d.Joins.Count >= ShipDesign.MaxJoins)
                    return $"at most {ShipDesign.MaxJoins} connections";
                var ao = o["a"]?.AsObject() ?? throw new InvalidOperationException("no first point");
                var ha = d.Hull(I(ao, "hull")) ?? throw new InvalidOperationException("no such hull");
                var j = new HullJoin { Id = d.NewId(), Section = Str(o, "section", "Round"), WA = D(o, "w", 1.2), HA = D(o, "h", 1.2), Segments = I(o, "segments", 6),
                    Twist = D(o, "twist", 0), RotA = D(o, "rotA", 0), RotB = D(o, "rotB", 0), SweepUp = D(o, "sweepUp", 0), SweepFore = D(o, "sweepFore", 0), Bias = D(o, "bias", 0),
                    Mirror = (bool?)o["mirror"] ?? false, Flare = D(o, "flare", 1.6), SquareHole = (bool?)o["squareHole"] ?? false, Buttress = D(o, "buttress", 0.8), Follow = (bool?)o["follow"] ?? false, OpenA = D(o, "openA", 0.9), OpenB = D(o, "openB", 0.9),
                    LeaveA = D(o, "leaveA", 0), LeaveB = D(o, "leaveB", 0), LeaveForeA = D(o, "leaveForeA", 0), LeaveForeB = D(o, "leaveForeB", 0), TanA = D(o, "tanA", 0.9), TanB = D(o, "tanB", 0.9),
                    Collar = (bool?)o["collar"] ?? true, CollarHeight = D(o, "collarHeight", 0.22), CollarMargin = D(o, "collarMargin", 0.25), CollarBevel = D(o, "collarBevel", 0.05) };
                j.WB = D(o, "wb", j.WA);
                j.HB = D(o, "hb", j.HA);
                j.A = HullJoin.At(ha, I(ao, "copy"), D(ao, "x"), D(ao, "y"), D(ao, "z"), (string?)ao["face"]);
                if (o["b"] is JsonObject bo)
                {
                    var hb = d.Hull(I(bo, "hull")) ?? throw new InvalidOperationException("no such hull");
                    j.B = HullJoin.At(hb, I(bo, "copy"), D(bo, "x"), D(bo, "y"), D(bo, "z"), (string?)bo["face"]);
                }
                else
                {
                    var no = o["body"]?.AsObject() ?? throw new InvalidOperationException("no second point or body");
                    if (d.Hulls.Count >= ShipDesign.MaxHulls)
                        return $"at most {ShipDesign.MaxHulls} hull bodies";
                    var (pa, na) = HullJoin.World(d, j.A)!.Value;
                    var bw = D(no, "w", 3);
                    var bh = D(no, "h", 3);
                    var len = D(no, "len", 12);
                    var body = DesignTemplates.Sized(d, Str(no, "section", "Barrel"), bw, bh, len, I(no, "segments", 4));
                    // Its middle out along the normal: the gap, then half its own reach that way (along z too, off a cap).
                    var reach = Math.Sqrt(Math.Pow(na[0] * bw / 2, 2) + Math.Pow(na[1] * bh / 2, 2) + Math.Pow(na[2] * len / 2, 2));
                    var gap = Math.Clamp(D(no, "dist", 4), 0, 100) + reach;
                    body.X = Math.Round(pa[0] + na[0] * gap, 2);
                    body.Y = Math.Round(pa[1] + na[1] * gap - bh / 2, 2);
                    body.Z = Math.Round(pa[2] + na[2] * gap - len / 2 + D(no, "slide", 0), 2);
                    body.Mirror = j.Mirror && Math.Abs(body.X) > 0.3;
                    body.Skin = ha.Skin;
                    d.Hulls.Add(body);
                    o["hullId"] = body.Id;
                    // The second end: the new body's skin point that faces the first.
                    j.B = HullJoin.At(body, 0, pa[0], pa[1], pa[2]);
                }
                j.Tidy();
                d.Joins.Add(j);
                o["id"] = j.Id;
                return "";
            }
            case "setJoin":
            {
                var j = d.JoinById(I(o, "id")) ?? throw new InvalidOperationException("no such connection");
                j.Section = Str(o, "section", j.Section);
                j.WA = D(o, "w", j.WA);
                j.HA = D(o, "h", j.HA);
                j.WB = D(o, "wb", j.WB);
                j.HB = D(o, "hb", j.HB);
                j.Twist = D(o, "twist", j.Twist);
                j.RotA = D(o, "rotA", j.RotA);
                j.RotB = D(o, "rotB", j.RotB);
                j.SweepUp = D(o, "sweepUp", j.SweepUp);
                j.SweepFore = D(o, "sweepFore", j.SweepFore);
                j.Bias = D(o, "bias", j.Bias);
                j.LeaveA = D(o, "leaveA", j.LeaveA);
                j.LeaveB = D(o, "leaveB", j.LeaveB);
                j.LeaveForeA = D(o, "leaveForeA", j.LeaveForeA);
                j.LeaveForeB = D(o, "leaveForeB", j.LeaveForeB);
                j.TanA = D(o, "tanA", j.TanA);
                j.TanB = D(o, "tanB", j.TanB);
                j.Segments = I(o, "segments", j.Segments);
                j.Mirror = (bool?)o["mirror"] ?? j.Mirror;
                j.OpenA = D(o, "openA", j.OpenA);
                j.Flare = D(o, "flare", j.Flare);
                j.SquareHole = (bool?)o["squareHole"] ?? j.SquareHole;
                j.Buttress = D(o, "buttress", j.Buttress);
                j.Follow = (bool?)o["follow"] ?? j.Follow;
                j.OpenB = D(o, "openB", j.OpenB);
                j.Collar = (bool?)o["collar"] ?? j.Collar;
                j.CollarHeight = D(o, "collarHeight", j.CollarHeight);
                j.CollarMargin = D(o, "collarMargin", j.CollarMargin);
                j.CollarBevel = D(o, "collarBevel", j.CollarBevel);
                if (o["clad"] is not null)
                {
                    if (!HullBody.CladKinds.Contains(Str(o, "clad")))
                        return $"unknown cladding {Str(o, "clad")}";
                    j.Clad = Str(o, "clad");
                }
                if (o["cladSeed"] is not null) j.CladSeed = Math.Clamp(I(o, "cladSeed"), 0, 99999);
                if (o["cladSize"] is not null) j.CladSize = Math.Clamp(Snap(D(o, "cladSize"), 0.05), HullBody.CladSizeMin, HullBody.CladSizeMax);
                if (o["cladDepth"] is not null) j.CladDepth = Math.Clamp(Snap(D(o, "cladDepth"), 0.05), HullBody.CladDepthMin, HullBody.CladDepthMax);
                if (o["buttressClad"] is not null)
                {
                    if (!HullBody.CladKinds.Contains(Str(o, "buttressClad")))
                        return $"unknown buttress cladding {Str(o, "buttressClad")}";
                    j.ButtressClad = Str(o, "buttressClad");
                }
                if (o["buttressSeed"] is not null) j.ButtressSeed = Math.Clamp(I(o, "buttressSeed"), 0, 99999);
                if (o["buttressSize"] is not null) j.ButtressSize = Math.Clamp(Snap(D(o, "buttressSize"), 0.05), HullBody.CladSizeMin, HullBody.CladSizeMax);
                if (o["matchClad"] is not null) j.MatchClad = (bool)o["matchClad"]!;
                if (o["matchButtress"] is not null) j.MatchButtress = (bool)o["matchButtress"]!;
                if (o["matchColour"] is not null) j.MatchColour = (bool)o["matchColour"]!;
                j.SetOwnPaint(o["paint"] as JsonObject);
                if (o["buttressDepth"] is not null) j.ButtressDepth = Math.Clamp(Snap(D(o, "buttressDepth"), 0.05), HullBody.CladDepthMin, HullBody.CladDepthMax);
                j.Tidy();
                return "";
            }
            case "delJoin":
            {
                var j = d.JoinById(I(o, "id")) ?? throw new InvalidOperationException("no such connection");
                d.Joins.Remove(j);
                return "";
            }
            case "copyHull":
            {
                if (d.Hulls.Count >= ShipDesign.MaxHulls)
                    return $"at most {ShipDesign.MaxHulls} hull bodies";
                var h = H().Clone(d.NewId());
                h.Name += " copy";
                h.X += 4;
                d.Hulls.Add(h);
                return "";
            }
            case "pasteHullStyle":
            {
                // Another body's settings onto this one (Karl, 2026-11-27): profile, cladding, paint and the rest, not its place,
                // name or mirroring.
                var h = H();
                var from = d.Hull(I(o, "from")) ?? throw new InvalidOperationException("no such hull to copy from");
                if (from == h)
                    return "";
                h.PasteStyle(from);
                if (h.CladFrom != 0 && (d.Hull(h.CladFrom) is not { } src || !d.CanMatchClad(h, src)))
                    h.CladFrom = 0;
                return "";
            }
            case "delHull":
            {
                if (d.Hulls.Count == 1)
                    return "a ship keeps at least one hull";
                var h = H();
                d.Hulls.Remove(h);
                d.Pieces.RemoveAll(p => p.Hull == h.Id);
                d.Joins.RemoveAll(j => j.A.Hull == h.Id || j.B.Hull == h.Id);
                foreach (var o2 in d.Hulls)
                    if (o2.CladFrom == h.Id)
                        o2.CladFrom = 0;
                return "";
            }
            case "moveHull":
            {
                var h = H();
                h.X = Snap(D(o, "x", h.X), 0.05); h.Y = Snap(D(o, "y", h.Y), 0.05); h.Z = Snap(D(o, "z", h.Z), 0.05);
                if (Math.Abs(h.X) > 200 || Math.Abs(h.Y) > 200 || Math.Abs(h.Z) > 400)
                    return "too far from the ship";
                return "";
            }
            case "setHull":
            {
                var h = H();
                if (o["name"] is not null) h.Name = Str(o, "name");
                if (o["mirror"] is not null) h.Mirror = (bool)o["mirror"]!;
                if (o["cut"] is not null) h.Cut = (bool)o["cut"]!;
                if (o["skin"] is not null) h.Skin = Room.Colour(Str(o, "skin"), h.Skin);
                if (o["clad"] is not null)
                {
                    if (!HullBody.CladKinds.Contains(Str(o, "clad")))
                        return $"cladding is one of {string.Join(", ", HullBody.CladKinds)}";
                    h.Clad = Str(o, "clad");
                }
                if (o.ContainsKey("cladFrom"))
                {
                    var f = o["cladFrom"] is null ? 0 : I(o, "cladFrom");
                    if (f == 0) h.CladFrom = 0;
                    else if (d.Hull(f) is not { } src) return "no such body to match";
                    else if (!d.CanMatchClad(h, src)) return "that would match the cladding round in a loop";
                    else h.CladFrom = f;
                }
                if (o["cladSeed"] is not null) h.CladSeed = Math.Clamp(I(o, "cladSeed"), 0, 99999);
                if (o["cladSize"] is not null) h.CladSize = Math.Clamp(Snap(D(o, "cladSize"), 0.05), HullBody.CladSizeMin, HullBody.CladSizeMax);
                if (o["roundFore"] is not null) h.RoundFore = Math.Clamp(Snap(D(o, "roundFore"), 0.05), 0, HullBody.RoundMax);
                if (o["roundAft"] is not null) h.RoundAft = Math.Clamp(Snap(D(o, "roundAft"), 0.05), 0, HullBody.RoundMax);
                if (o["accent"] is not null) h.Accent = Room.Colour(Str(o, "accent"), h.Accent);
                if (o["accentAmount"] is not null) h.AccentAmount = Math.Clamp(D(o, "accentAmount"), 0, 1);
                if (o["pattern"] is not null)
                {
                    if (!HullBody.PaintPatterns.Contains(Str(o, "pattern")))
                        return "the pattern is Blocks, Stripes or Bands";
                    h.Pattern = Str(o, "pattern");
                }
                if (o["stripe"] is not null) h.Stripe = Math.Clamp(Snap(D(o, "stripe"), 0.05), HullBody.StripeMin, HullBody.StripeMax);
                if (o["wear"] is not null) h.Wear = Math.Clamp(D(o, "wear"), 0, 1);
                if (o["paintSeed"] is not null) h.PaintSeed = Math.Clamp(I(o, "paintSeed"), 0, 99999);
                if (o["cladDepth"] is not null) h.CladDepth = Math.Clamp(Snap(D(o, "cladDepth"), 0.05), HullBody.CladDepthMin, HullBody.CladDepthMax);
                if (o["cladFore"] is not null) h.CladFore = (bool?)o["cladFore"] ?? true;
                if (o["cladSmooth"] is not null) h.CladSmooth = (bool?)o["cladSmooth"] ?? false;
                if (o["cladAft"] is not null) h.CladAft = (bool?)o["cladAft"] ?? true;
                if (o["material"] is not null)
                {
                    if (!HullBody.Materials.Contains(Str(o, "material")))
                        return "unknown material " + Str(o, "material");
                    h.Material = Str(o, "material");
                }
                if (o["cladMaterial"] is not null)
                {
                    if (Str(o, "cladMaterial") != "Hull" && !HullBody.Materials.Contains(Str(o, "cladMaterial")))
                        return "unknown cladding material " + Str(o, "cladMaterial");
                    h.CladMaterial = Str(o, "cladMaterial");
                }
                if (o["damage"] is not null) h.Damage = Math.Clamp(Math.Round(D(o, "damage"), 2), 0, 1);
                if (o["damageSeed"] is not null) h.DamageSeed = Math.Clamp(I(o, "damageSeed"), 0, 99999);
                return "";
            }
            case "moveStation":
            {
                var h = H();
                var i = I(o, "i");
                if (i < 0 || i >= h.Stations.Count)
                    return "no such station";
                var z = Snap(D(o, "z"), 0.05);
                var lo = i == 0 ? -500 : h.Stations[i - 1].Z + HullBody.MinGap;
                var hi = i == h.Stations.Count - 1 ? 500 : h.Stations[i + 1].Z - HullBody.MinGap;
                h.Stations[i].Z = Math.Clamp(z, lo, hi);
                h.MarkDirty();
                KeepPieces(h);
                return "";
            }
            case "setPoint":
            {
                var h = H();
                var i = I(o, "i");
                var k = I(o, "k");
                if (i < 0 || i >= h.Stations.Count || k < 0 || k >= h.Stations[i].P.Count)
                    return "no such point";
                var p = h.Stations[i].P;
                var lo = k == 0 ? -100 : p[k - 1].Y + 0.05;
                var hi = k == p.Count - 1 ? 100 : p[k + 1].Y - 0.05;
                if (hi < lo)
                    return "no room between its neighbours";
                p[k] = (Math.Clamp(Snap(D(o, "h"), 0.05), 0.05, 16), Math.Clamp(Snap(D(o, "y"), 0.05), lo, hi));
                if ((bool?)o["all"] ?? false) // the same point on every station (a whole run of the hull)
                    foreach (var s in h.Stations)
                        if (s != h.Stations[i] && k < s.P.Count)
                            s.P[k] = (p[k].H, Math.Clamp(p[k].Y, k == 0 ? -100 : s.P[k - 1].Y + 0.05, k == s.P.Count - 1 ? 100 : s.P[k + 1].Y - 0.05));
                h.Tidy();
                return "";
            }
            case "scaleStation":
            {
                var h = H();
                var i = I(o, "i");
                if (i < 0 || i >= h.Stations.Count)
                    return "no such station";
                double sx = D(o, "sx", 1), sy = D(o, "sy", 1);
                if (sx <= 0.05 || sy <= 0.05)
                    return "too small";
                var p = h.Stations[i].P;
                var mid = (p[0].Y + p[^1].Y) / 2;
                for (var k = 0; k < p.Count; k++)
                    p[k] = (p[k].H * sx, mid + (p[k].Y - mid) * sy);
                h.Tidy();
                return "";
            }
            case "pasteShape":
            {
                // Another station's cross-section onto this one (Karl, 2026-11-27): its points, this station keeps its place.
                var h = H();
                var i = I(o, "i");
                if (i < 0 || i >= h.Stations.Count)
                    return "no such station";
                var src = d.Hull(I(o, "fromHull")) ?? throw new InvalidOperationException("no such hull to copy from");
                var j = I(o, "from");
                if (j < 0 || j >= src.Stations.Count)
                    return "the copied station is gone";
                h.Stations[i].P = [.. src.Stations[j].P];
                h.Tidy();
                return "";
            }
            case "shiftStation":
            {
                // The whole cross-section up or down (Karl, 2026-11-27).
                var h = H();
                var i = I(o, "i");
                if (i < 0 || i >= h.Stations.Count)
                    return "no such station";
                var dy = D(o, "dy", 0);
                var p = h.Stations[i].P;
                for (var k = 0; k < p.Count; k++)
                    p[k] = (p[k].H, p[k].Y + dy);
                h.Tidy();
                return "";
            }
            case "addStation":
            {
                var h = H();
                if (h.Stations.Count >= ShipDesign.MaxStations)
                    return $"at most {ShipDesign.MaxStations} stations a body";
                var i = Math.Clamp(I(o, "i"), 0, h.Stations.Count - 1);
                Station s;
                if (i < h.Stations.Count - 1) // halfway to the next
                {
                    var a = h.Stations[i];
                    var b = h.Stations[i + 1];
                    if (b.Z - a.Z < 2 * HullBody.MinGap)
                        return "too close to the next station to split";
                    s = new Station { Z = (a.Z + b.Z) / 2 };
                    var bp = b.P.Count == a.P.Count ? b.P : DesignTemplates.Resample(b.P, a.P.Count); // the new station keeps the fore one's count
                    for (var k = 0; k < a.P.Count; k++)
                        s.P.Add(((a.P[k].H + bp[k].H) / 2, (a.P[k].Y + bp[k].Y) / 2));
                    h.Stations.Insert(i + 1, s);
                }
                else // a new segment past the end, the same shape
                {
                    var len = D(o, "len", 4);
                    s = h.Stations[^1].Clone();
                    s.Z += Math.Max(HullBody.MinGap, len);
                    h.Stations.Add(s);
                }
                if (Str(o, "preset").Length > 0)
                    ApplySection(h, h.Stations.IndexOf(s), Str(o, "preset"));
                h.Tidy();
                return "";
            }
            case "addStationFront":
            {
                var h = H();
                if (h.Stations.Count >= ShipDesign.MaxStations)
                    return $"at most {ShipDesign.MaxStations} stations a body";
                var s = h.Stations[0].Clone();
                s.Z -= Math.Max(HullBody.MinGap, D(o, "len", 4));
                h.Stations.Insert(0, s);
                if (Str(o, "preset").Length > 0)
                    ApplySection(h, 0, Str(o, "preset"));
                h.Tidy();
                return "";
            }
            case "delStation":
            {
                var h = H();
                if (h.Stations.Count <= 2)
                    return "a body keeps at least two stations";
                var i = I(o, "i");
                if (i < 0 || i >= h.Stations.Count)
                    return "no such station";
                h.Stations.RemoveAt(i);
                h.MarkDirty();
                KeepPieces(h);
                return "";
            }
            case "section":
            {
                var h = H();
                var i = I(o, "i");
                if (i < 0 || i >= h.Stations.Count)
                    return "no such station";
                ApplySection(h, i, Str(o, "preset"));
                h.Tidy();
                return "";
            }
            case "points":
            {
                var h = H();
                var n = I(o, "n");
                if (n < HullBody.MinPoints || n > HullBody.MaxPoints)
                    return $"a profile has {HullBody.MinPoints} to {HullBody.MaxPoints} points";
                var only = I(o, "i", -1); // one station, or every station when none is given
                if (only >= h.Stations.Count)
                    return "no such station";
                foreach (var s in h.Stations)
                    if (only < 0 || s == h.Stations[only])
                        s.P = DesignTemplates.Resample(s.P, n);
                h.Tidy();
                return "";
            }

            // ---- pieces
            case "addPiece":
            {
                if (d.Pieces.Count >= ShipDesign.MaxPieces)
                    return $"at most {ShipDesign.MaxPieces} pieces";
                var kind = PieceKinds.Find(Str(o, "kind")) ?? throw new InvalidOperationException("no such piece");
                if (kind.Socket == "interior")
                    return $"{(DesignDoors.IsPiece(kind.Name) ? "a door" : "an Interior window")} goes in a wall between two rooms: place it in the Interior tab's Cutaway or Top view";
                var p = new Piece { Id = d.NewId(), Kind = kind.Name, Mirror = (bool?)o["mirror"] ?? false, Pair = (bool?)o["pair"] ?? false, Size = Math.Clamp(D(o, "size", 1), 0.25, 4), Recess = Math.Clamp(D(o, "recess", 0), 0, 2) };
                if (DesignWindowPieces.Is(p))
                    p.Size = 1; // (a window's own width and height size it: DesignWindowPieces)
                d.Pieces.Add(p);
                Attach(p, o);
                DesignHangar.Init(d, p);
                DesignSeats.Init(d, p);
                DesignLightBars.Init(p);
                if (DesignArmour.Is(p)) DesignArmour.Plain(p);
                PieceWeapons.Init(p); // the spinal socket's gun (brief F, 2026-12-02)
                DesignEngines.Init(p); // an engine's working train (Karl, 2026-12-01)
                DesignRealParts.Init(p); // a piece built as a game part: its own size (brief A, 2026-12-02)
                o["id"] = p.Id;
                return "";
            }
            case "movePiece":
            {
                // Dragged on the skin: a piece put on a floor in the Plan tab goes back to its skin spot.
                var mp = P();
                Attach(mp, o);
                mp.At = null;
                return "";
            }
            case "placeInside":
            case "moveInside":
            {
                // The Plan tab (Karl, 2026-11-28): a seat or an interior piece put on a room's floor at a world point {x, y, z} (placeInside:
                // a new one of "kind", with "size" and "turn"; moveInside: piece "id" moved there). It stands in "room", else the room under
                // the point. Its skin spot follows (the hull the room is in, beside it), so the rest of the model has one as before.
                var make = Str(o, "op") == "placeInside";
                if (make && d.Pieces.Count >= ShipDesign.MaxPieces)
                    return $"at most {ShipDesign.MaxPieces} pieces";
                double[] at = [D(o, "x"), D(o, "y"), D(o, "z")];
                var room = d.RoomById(I(o, "room")) ?? DesignScene.RoomAt(d, at) ?? throw new InvalidOperationException("no room there");
                var kind = make ? PieceKinds.Find(Str(o, "kind")) ?? throw new InvalidOperationException("no such piece") : PieceKinds.Find(P().Kind)!;
                if (!DesignSeats.Placeable(kind.Name))
                    return $"a {kind.Name} goes on the hull, not on a floor";
                var p = make ? new Piece { Id = d.NewId(), Kind = kind.Name, Size = Math.Clamp(D(o, "size", 1), 0.25, 4), Turn = Snap(D(o, "turn"), 5) % 360 } : P();
                p.Mirror = false;
                p.Pair = false;
                p.Room = room.Id;
                p.At = [Snap(at[0], 0.05), Snap(at[1], 0.05), Snap(at[2], 0.05)];
                var hull = (d.Decks.ElementAtOrDefault(room.Deck)?.Hull is > 0 and var dh ? d.Hull(dh) : null)
                    ?? d.Hulls.FirstOrDefault(b => b.Depth(at[0], at[1], at[2]) > 0) ?? d.Hulls.FirstOrDefault() ?? throw new InvalidOperationException("no hull");
                if (make)
                    d.Pieces.Add(p);
                Attach(p, new JsonObject { ["hull"] = hull.Id, ["copy"] = hull.Copies == 2 && Math.Abs(at[0] - hull.CopyX(1)) < Math.Abs(at[0] - hull.CopyX(0)) ? 1 : 0, ["surface"] = "skin", ["x"] = at[0], ["y"] = at[1], ["z"] = at[2] });
                if (make)
                {
                    DesignSeats.Init(d, p);
                    DesignLightBars.Init(p);
                    o["id"] = p.Id;
                }
                return "";
            }
            case "placeWindow":
            {
                // The Plan tab (Karl, 2026-11-29): a Hull window put on the outside wall of the room at a floor point {x, y, z} (in "room", else
                // the room under the point), its glass on the skin straight out from that wall (DesignWindowPieces.SkinOut). A new one, or
                // window "id" moved there. It opens into that room alone: no mirrored or paired copy unless the player asks for one.
                var make = I(o, "id") == 0;
                if (make && d.Pieces.Count >= ShipDesign.MaxPieces)
                    return $"at most {ShipDesign.MaxPieces} pieces";
                double[] at = [D(o, "x"), D(o, "y"), D(o, "z")];
                var room = d.RoomById(I(o, "room")) ?? DesignScene.RoomAt(d, at) ?? throw new InvalidOperationException("no room there");
                var p = make ? new Piece { Id = d.NewId(), Kind = DesignWindowPieces.Kind } : P();
                if (!DesignWindowPieces.Is(p))
                    return "only a Hull window goes on a room's outside wall";
                var (err, hull, copy, skin) = DesignWindowPieces.SkinOut(d, room, at, p.GlassH);
                if (err.Length > 0)
                    return err;
                if (make)
                {
                    d.Pieces.Add(p);
                    (p.Mirror, p.Pair) = (false, false); // (a window moved keeps the mirror or pair the player gave it)
                }
                (p.Room, p.At) = (room.Id, null);
                Attach(p, new JsonObject { ["hull"] = hull!.Id, ["copy"] = copy, ["surface"] = "skin", ["x"] = skin[0], ["y"] = skin[1], ["z"] = skin[2] });
                o["id"] = p.Id;
                return "";
            }
            case "placeInteriorWindow":
            {
                // The Plan tab (Karl, 2026-11-29): an Interior window put in the wall two rooms share nearest a floor point {x, y, z} on
                // "deck": a new one, or window "id" (a RoomDoor of kind Window) moved there.
                double[] at = [D(o, "x"), D(o, "y"), D(o, "z")];
                var k = I(o, "id") == 0 ? null : d.Doors.Find(q => q.Id == I(o, "id") && q.Kind == "Window") ?? throw new InvalidOperationException("no such window");
                var (a, b, t) = DesignWindowPieces.WallBetween(d, at, I(o, "deck"), k?.W ?? 1.2, I(o, "room"));
                if (a is null || b is null)
                    return "an Interior window goes in a wall two rooms share";
                if (k is null)
                    d.Doors.Add(k = new RoomDoor { Id = d.NewId(), Kind = "Window", W = 1.2, H = 0.8 });
                (k.A, k.B, k.T) = (a.Id, b.Id, t);
                o["id"] = k.Id;
                return "";
            }
            case "placeInteriorDoor":
            {
                // A door piece from the palette (Karl, 2026-12-02: doors dragged in from the pieces list), put in the wall two rooms share
                // nearest a floor point {x, y, z} on "deck": a new door of "kind" (Door: hinged; Sliding door), or door "id" moved there.
                // One door a pair of rooms: a wall whose rooms have another door already is refused (drag that one instead).
                double[] at = [D(o, "x"), D(o, "y"), D(o, "z")];
                var k = I(o, "id") == 0 ? null : d.Doors.Find(q => q.Id == I(o, "id") && q.Kind == "Door") ?? throw new InvalidOperationException("no such door");
                var (a, b, t) = DesignWindowPieces.WallBetween(d, at, I(o, "deck"), k?.W ?? 0.9, I(o, "room"),
                    // (from the menu, a room's walls whose other room has a door already are passed over, so the next wall along is used)
                    I(o, "room") != 0 ? (ra, rb) => d.Doors.Any(q => q != k && q.Kind == "Door" && q.Joins(ra, rb)) : null);
                if (a is null || b is null)
                    return I(o, "room") != 0 ? "this room has no wall shared with another room that a door fits in and that has no door yet" : "a door goes in a wall two rooms share";
                if (d.Doors.Any(q => q != k && q.Kind == "Door" && q.Joins(a, b)))
                    return $"{DesignScene.Name(a)} and {DesignScene.Name(b)} have a door already: drag that one, or pick it to change it";
                if (k is null)
                {
                    if (d.Doors.Count >= ShipDesign.MaxRooms * 2)
                        return "no more doors";
                    d.Doors.Add(k = DesignDoors.New(d, Str(o, "kind")));
                }
                // (a Wall marker for the pair stays: a placed door wins over it, and a drag that passes on or is let go off the plan leaves
                // the automatic door the player took out still out)
                if (k.A != a.Id && k.A != b.Id || k.B != a.Id && k.B != b.Id)
                    k.Into = 0; // (a door moved to another pair of rooms opens into the bigger again)
                (k.A, k.B, k.T) = (a.Id, b.Id, t);
                o["id"] = k.Id;
                return "";
            }
            case "setWindowShape":
            {
                // A Hull window's own corners (Sean, 2026-12-02): "pts" [x, z, ...] in metres in its frame (x up its height, z along its
                // width) and "bends" one per edge from each corner to the next (DesignWindowCorners). Refused when it would fold in.
                var p = P();
                if (!DesignWindowPieces.Is(p))
                    return "only a hull window has corners to move";
                var pts = (o["pts"] as JsonArray)?.Select(v => (double)v!).ToList() ?? [];
                var bends = (o["bends"] as JsonArray)?.Select(v => (double)v!).ToList() ?? [];
                if (pts.Count % 2 != 0)
                    return "corners come in pairs";
                var c = new List<(double X, double Z)>();
                for (var i = 0; i + 1 < pts.Count; i += 2)
                    c.Add((pts[i], pts[i + 1]));
                return DesignWindowCorners.Set(p, c, bends);
            }
            case "setPiece":
            {
                var p = P();
                if (o["mirror"] is not null) p.Mirror = (bool)o["mirror"]!;
                if (o["pair"] is not null) p.Pair = (bool)o["pair"]!;
                if (o["size"] is not null && !DesignWindowPieces.Is(p) && !DesignEngines.Is(p.Kind) && !DesignRealParts.Is(p.Kind) && !DesignReactors.Is(p.Kind)) p.Size = Math.Clamp(Snap(D(o, "size"), 0.05), 0.25, 4);
                var (gw, gh) = (p.GlassW, p.GlassH);
                if (o["glassW"] is not null) gw = Math.Clamp(Snap(D(o, "glassW"), 0.05), DesignWindowPieces.MinSide, DesignWindowPieces.MaxW);
                if (o["glassH"] is not null) gh = Math.Clamp(Snap(D(o, "glassH"), 0.05), DesignWindowPieces.MinSide, DesignWindowPieces.MaxH);
                if (DesignWindowCorners.CheckSize(p, gw, gh) is { Length: > 0 } sizeErr)
                    return sizeErr; // (a Custom window's corners scale with it: one squashed until it folds in is refused, as a corner's drag is)
                (p.GlassW, p.GlassH) = (gw, gh);
                if (o["shape"] is not null && WindowShapes.All.Contains(Str(o, "shape")))
                {
                    if (Str(o, "shape") == DesignWindowCorners.Shape)
                        DesignWindowCorners.Start(p); // (from a rectangle of its size, or the corners it had last time it was Custom)
                    else
                        p.Shape = Str(o, "shape");
                }
                if (o["recess"] is not null) p.Recess = Math.Clamp(Snap(D(o, "recess"), 0.05), 0, 2);
                if (o["clad"] is not null) p.Clad = Math.Clamp(Snap(D(o, "clad"), 0.05), 0, 2);
                if (o["recessClad"] is not null) p.RecessClad = (bool)o["recessClad"]!;
                if (o["cladHull"] is not null) p.CladHull = (bool)o["cladHull"]!;
                if (o["revealClad"] is not null) p.RevealClad = (bool)o["revealClad"]!;
                if (o["turn"] is not null) p.Turn = Snap(D(o, "turn"), 5) % 360;
                if (o["gap"] is not null) p.Gap = D(o, "gap") < 0 ? -1 : Math.Clamp(Snap(D(o, "gap"), 0.01), 0, 2);
                if (o["hole"] is not null) p.Hole = Math.Clamp(Snap(D(o, "hole"), 0.05), 0.5, 2.5);
                if (o["depth"] is not null) p.Depth = Math.Clamp(Snap(D(o, "depth"), 0.01), 0.05, 1);
                if (o["double"] is not null) p.Double = (bool)o["double"]!;
                if (o["wrap"] is not null) p.Wrap = DesignWindowPieces.Is(p) && (bool)o["wrap"]!;
                if (o["mullions"] is not null) p.Mullions = (bool)o["mullions"]!;
                if (o["frameW"] is not null) p.FrameW = Math.Clamp((double)o["frameW"]!, DesignWindowPieces.MinFrameW, DesignWindowPieces.MaxFrameW);
                if (o["mullionW"] is not null) p.MullionW = Math.Clamp((double)o["mullionW"]!, DesignWindowPieces.MinFrameW, DesignWindowPieces.MaxFrameW);
                if (DesignReactors.Set(p, o) is { Length: > 0 } xerr)
                    return xerr;
                if ((string?)o["module"] is { } module && !DesignReactors.Is(p.Kind))
                {
                    if (module.Length > 0 && !PieceWeapons.IsModuleSocket(p.Kind))
                        return "only a module socket takes a weapon design";
                    if (module.Length > Piece.MaxModuleName)
                        return "that weapon design's name is too long";
                    var md = (string?)o["moduleDesign"] ?? "";
                    if (md.Length > Piece.MaxModuleDesign)
                        return "that weapon design is too big";
                    (p.Module, p.ModuleDesign) = (module, module.Length > 0 ? md : ""); // (a shipped turret: no design text; a player's: its JSON)
                }
                if (o["feed"] is not null)
                {
                    var fid = I(o, "feed");
                    if (fid != 0 && (d.Pieces.Find(q => q.Id == fid) is not { } f || PieceKinds.Find(f.Kind)?.Group != "Weapons" || PieceWeapons.IsFeeder(f.Kind)))
                        return "no such weapon";
                    p.Feed = fid;
                }
                if (DesignHangar.Set(d, p, o) is { Length: > 0 } herr)
                    return herr;
                if (DesignFittings.Set(p, o) is { Length: > 0 } ferr)
                    return ferr;
                if (DesignCatalogue.Set(p, o) is { Length: > 0 } cerr)
                    return cerr;
                if (DesignRealParts.Set(p, o) is { Length: > 0 } rperr)
                    return rperr; // (a piece built as a game part: its size picked from the game's, no mirror of a one-sided part)
                if (DesignEngines.Set(p, o) is { Length: > 0 } eerr)
                    return eerr;
                if (DesignShrouds.Set(p, o) is { Length: > 0 } sherr)
                    return sherr;
                if (p.Kind is DesignRamp.Kind or DesignRamp.HatchKind && DesignRamp.Set(p, o) is { Length: > 0 } rerr)
                    return rerr;
                if (DesignSeats.IsSeat(p.Kind) && DesignSeats.Set(p, o) is { Length: > 0 } serr)
                    return serr;
                if (DesignLightBars.Set(p, o) is { Length: > 0 } lerr)
                    return lerr;
                if (DesignArmour.Set(p, o) is { Length: > 0 } aerr)
                    return aerr;
                if (o["room"] is not null)
                {
                    var rid = I(o, "room");
                    if (rid != 0 && d.RoomById(rid) is null)
                        return "no such room";
                    p.Room = rid;
                }
                return "";
            }
            case "centrePiece":
            {
                // Onto the ship's centreline (Karl, 2026-11-24): on a hull's end, across to x 0; on the skin, to the keel's or the
                // spine's middle, whichever is nearer. One piece there, so no mirrored twin.
                var p = P();
                var h = d.Hull(p.Hull) ?? throw new InvalidOperationException("no such hull");
                if (p.Surface is "aft" or "fore")
                    p.U = Math.Round(-h.CopyX(Math.Min(p.Copy, h.Copies - 1)), 3);
                else
                    p.T = p.T < 0.5 ? 0 : 1;
                p.Mirror = false;
                if ((bool?)o["single"] ?? false)
                    p.Pair = false; // (a tow point's fix: one point, not one on each body of a pair either)
                return "";
            }
            case "autoRoom":
                return AutoRoom(P());
            case "fix":
            {
                // One problem's automatic fix (DesignFixes.cs): {op:"fix", text, what, n}, the issue as the scene listed it.
                var c = DesignScene.Run(d);
                return DesignFixes.Find(c, Str(o, "text"), Str(o, "what"), I(o, "n")) is { } i ? TryFix(i, c, out _) : "that problem is gone or has no fix";
            }
            case "fixAll":
                return FixAll();
            case "fillRooms":
            {
                // The hull filled with rooms (DesignRoomFill.cs, Karl 2026-12-02): {op:"fillRooms", layout 0-3, crew (0: from its floor),
                // role, keep (true: fill only the floor round the rooms there)}. One undo step; it adds to the ship, so never in Fix all.
                var role = Str(o, "role");
                var keep = (bool?)o["keep"] ?? false;
                var plan = DesignRoomFill.Make(d, new DesignRoomFill.Brief(I(o, "layout"), Math.Clamp(I(o, "crew"), 0, DesignRoomFill.MaxCrew),
                    DesignRoomFill.Roles.Contains(role) ? role : DesignRoomFill.RoleOf(d), keep));
                if (plan.Rooms.Count == 0)
                    return plan.Missing.FirstOrDefault() ?? "no free floor to fill";
                o["id"] = DesignRoomFill.Apply(d, plan, keep);
                o["missing"] = new JsonArray([.. plan.Missing.Select(m => (JsonNode)m)]); // (read back by the panels: what didn't fit)
                return "";
            }
            case "fitRoom":
            {
                // A room that pokes through the skin, its sides brought in as a deck move fits it (DesignScene.FitRoom); its plan (Want) kept.
                var r = Rm();
                if (r.Group != 0)
                    return "a room in parts is fitted a part at a time: drag its sides in";
                return DesignScene.FitRoom(d, r, DesignFixes.MaxRoomMove) ? "" : $"it doesn't fit the skin with its walls at most {DesignFixes.MaxRoomMove:0} m in: drag its sides in yourself, or move it";
            }
            case "pastePiece":
            {
                // A copy of a piece, moved along its hull (Ctrl+V).
                if (d.Pieces.Count >= ShipDesign.MaxPieces)
                    return $"at most {ShipDesign.MaxPieces} pieces";
                var src = P();
                var h = d.Hull(src.Hull)!;
                var p = Piece.FromJson(src.ToJson(), d.NewId());
                p.Hull = src.Hull;
                if (src.At is { } sa)
                {
                    // Along its floor; the other way when that leaves the room, and it takes the room it lands in.
                    double[] Along(double dz) => d.Stacked ? [sa[0], sa[1] + dz, sa[2]] : [sa[0], sa[1], sa[2] + dz];
                    var dz = D(o, "dz", 2);
                    var room = DesignScene.RoomAt(d, Along(dz));
                    if (room is null && DesignScene.RoomAt(d, Along(-dz)) is { } back)
                        (room, dz) = (back, -dz);
                    p.At = Along(dz);
                    if (room is not null)
                        p.Room = room.Id;
                }
                p.Z = Math.Clamp(p.Z + D(o, "dz", 2), h.Front, h.Back);
                p.U += p.Surface == "skin" ? 0 : D(o, "dz", 2);
                d.Pieces.Add(p);
                o["id"] = p.Id;
                return "";
            }
            case "pasteRoom":
            {
                if (d.Rooms.Count >= ShipDesign.MaxRooms)
                    return $"at most {ShipDesign.MaxRooms} rooms";
                var src = Rm();
                var r = Room.FromJson(src.ToJson(), d.NewId());
                var len = r.Z1 - r.Z0;
                r.Z0 += len; r.Z1 += len; // laid next to it, sharing a wall
                d.Rooms.Add(r);
                o["id"] = r.Id;
                return "";
            }
            case "delPiece":
            {
                var p = P();
                d.Pieces.Remove(p);
                foreach (var q in d.Pieces)
                {
                    if (q.Link == p.Id) q.Link = 0;
                    if (q.Feed == p.Id) q.Feed = 0;
                }
                return "";
            }

            // ---- decks and rooms
            case "orient":
            {
                // Lay the decks the other way: the rooms go (undo brings them back), and fresh decks fill the first hull.
                var stacked = (bool?)o["stacked"] ?? !d.Stacked;
                if (stacked == d.Stacked)
                    return "";
                d.Stacked = stacked;
                d.Rooms.Clear();
                d.Decks.Clear();
                var b = d.Hulls[0].Bounds();
                if (!stacked)
                    for (var f = Math.Ceiling((b.Y0 + 0.4) * 4) / 4; f + 3 < b.Y1 - 0.3 && d.Decks.Count < 3; f += 3.25)
                        d.Decks.Add(new Deck { Floor = f, Height = 3 });
                else
                    for (var f = Math.Floor((b.Z1 - 1.5) * 4) / 4; f - 3 > b.Z0 + 2 && d.Decks.Count < ShipDesign.MaxDecks; f -= 3.25)
                        d.Decks.Add(new Deck { Floor = f, Height = 3 });
                if (d.Decks.Count == 0)
                    d.Decks.Add(new Deck { Floor = stacked ? b.Z1 - 1 : 0.25, Height = 3 });
                return "";
            }
            case "addDeck":
            {
                if (d.Decks.Count >= ShipDesign.MaxDecks)
                    return $"at most {ShipDesign.MaxDecks} decks";
                // A deck in a body (Karl, 2026-11-26: a side pod's own decks): the first goes 40 cm over its keel, the next over the
                // last of that body's; its rooms clip to that body.
                if (I(o, "hull") is var bh and > 0)
                {
                    BodyDeck(d.Hull(bh) ?? throw new InvalidOperationException("no such hull"));
                    return "";
                }
                if (d.Stacked)
                {
                    var fore = d.Decks.Count == 0 ? null : d.Decks.MinBy(k => k.Floor);
                    d.Decks.Add(new Deck { Floor = fore is null ? d.Hulls[0].Bounds().Z1 - 1 : fore.Floor - fore.Height - 0.25, Height = fore?.Height ?? 3 });
                    return "";
                }
                var top = d.Decks.Count == 0 ? null : d.Decks.MaxBy(k => k.Floor);
                d.Decks.Add(new Deck { Floor = top is null ? 0.25 : top.Ceiling + 0.25, Height = top?.Height ?? 3 });
                return "";
            }
            case "fillHull":
                return FillHull(o);
            case "setDeck":
            {
                var i = I(o, "deck");
                if (i < 0 || i >= d.Decks.Count)
                    return "no such deck";
                if (o["floor"] is not null) d.Decks[i].Floor = Snap(D(o, "floor"), 0.05);
                if (o["height"] is not null) d.Decks[i].Height = Math.Clamp(Snap(D(o, "height"), 0.05), d.Ground ? DesignVehicles.MinDeck : 2.2, 8);
                if (o["by"] is not null) d.Decks[i].Floor = Snap(d.Decks[i].Floor + D(o, "by"), 0.05);
                DesignScene.FitDeck(d, i);
                return "";
            }
            case "delDeck":
            {
                var i = I(o, "deck");
                if (i < 0 || i >= d.Decks.Count)
                    return "no such deck";
                d.Decks.RemoveAt(i);
                d.Rooms.RemoveAll(r => r.Deck == i);
                foreach (var r in d.Rooms)
                    if (r.Deck > i)
                        r.Deck--;
                foreach (var k in d.Risers)
                {
                    if (k.From == i) k.From = -1; else if (k.From > i) k.From--;
                    if (k.To == i) k.To = -1; else if (k.To > i) k.To--;
                }
                d.Risers.RemoveAll(k => k.From < 0 || k.To < 0 || k.From == k.To);
                d.Passages.RemoveAll(k => d.RoomById(k.A) is null || d.RoomById(k.B) is null);
                return "";
            }
            case "setDeckHull":
            {
                var i = I(o, "deck");
                if (i < 0 || i >= d.Decks.Count)
                    return "no such deck";
                d.Decks[i].Hull = I(o, "hull") is var sh and > 0 ? (d.Hull(sh) ?? throw new InvalidOperationException("no such hull")).Id : 0;
                return "";
            }
            // ---- passages through an arm between bodies (Karl, 2026-11-26)
            case "addPassage":
            {
                if (d.Passages.Count >= ShipDesign.MaxPassages)
                    return $"at most {ShipDesign.MaxPassages} passages";
                var (a, b) = (d.RoomById(I(o, "a")), d.RoomById(I(o, "b")));
                if (a is null || b is null || a == b)
                    return "pick two rooms";
                if (d.Passages.Any(q => q.Joins(a.Id, b.Id)))
                    return "those rooms already have a passage between them";
                var k = new Passage { Id = d.NewId(), A = a.Id, B = b.Id, Kind = Passage.Kinds.Contains(Str(o, "kind")) ? Str(o, "kind") : "Lift" };
                var (why, lay) = DesignScene.LayPassage(d, k);
                if (lay is null)
                    return why;
                k.Join = lay.Join.Id;
                d.Passages.Add(k);
                o["id"] = k.Id;
                return "";
            }
            case "setPassage":
            {
                var k = d.Passages.Find(q => q.Id == I(o, "id")) ?? throw new InvalidOperationException("no such passage");
                if (o["kind"] is not null && Passage.Kinds.Contains(Str(o, "kind"))) k.Kind = Str(o, "kind");
                return "";
            }
            case "delPassage":
                d.Passages.RemoveAll(q => q.Id == I(o, "id"));
                return "";
            // ---- ladders and lifts between decks (Karl, 2026-11-24)
            case "addRiser":
            {
                if (d.Risers.Count >= ShipDesign.MaxRisers)
                    return $"at most {ShipDesign.MaxRisers} ladders and lifts";
                var k = new Riser { Id = d.NewId(), Kind = Str(o, "kind") == "Lift" ? "Lift" : "Ladder", X = Snap(D(o, "x"), 0.25), Z = Snap(D(o, "z"), 0.25), From = I(o, "from"), To = I(o, "to") };
                if (k.From < 0 || k.To < 0 || k.From >= d.Decks.Count || k.To >= d.Decks.Count || k.From == k.To)
                    return "pick two different decks";
                d.Risers.Add(k);
                o["id"] = k.Id;
                return "";
            }
            case "setRiser":
            {
                var k = d.Risers.Find(q => q.Id == I(o, "id")) ?? throw new InvalidOperationException("no such ladder or lift");
                if (o["kind"] is not null) k.Kind = Str(o, "kind") == "Lift" ? "Lift" : "Ladder";
                if (o["x"] is not null) k.X = Snap(D(o, "x"), 0.25);
                if (o["z"] is not null) k.Z = Snap(D(o, "z"), 0.25);
                if (o["w"] is not null) k.W = Math.Clamp((int)Math.Round(D(o, "w")), 1, 8);
                if (o["l"] is not null) k.L = Math.Clamp((int)Math.Round(D(o, "l")), 1, 8);
                var (f, t) = (o["from"] is null ? k.From : I(o, "from"), o["to"] is null ? k.To : I(o, "to"));
                if (f < 0 || t < 0 || f >= d.Decks.Count || t >= d.Decks.Count || f == t)
                    return "pick two different decks";
                (k.From, k.To) = (f, t);
                return "";
            }
            // ---- every room still unset takes the defaults (Karl, 2026-11-27): interior cladding Off becomes Clean, and each pair of
            // rooms on one deck that share a door's width of wall (not segments of one room) without a placed door gets the default one.
            // Rooms and doors already set are kept.
            case "doorPlacement":
            {
                // Automatic or manual doors between rooms (Karl, 2026-11-27); the doors already placed stay either way.
                var manual = (bool?)o["manual"] ?? !d.ManualDoors;
                if (manual == d.ManualDoors)
                    return "";
                d.ManualDoors = manual;
                return "";
            }
            case "fillUnset":
            {
                int clad = 0;
                foreach (var r in d.Rooms)
                    if (r.Interior == "Off" && r.Kind != "Shaft")
                    {
                        r.Interior = "Clean";
                        clad++;
                    }
                var doors = AutoDoors(d);
                return clad + doors == 0 ? (d.ManualDoors ? "every room already has its cladding" : "every room already has its cladding and doors") : "";
            }
            // ---- the automatic doorways as placed doors (Karl, 2026-12-02), so each can be picked and removed
            case "autoDoors":
                return d.ManualDoors ? "doors are in manual placement" : AutoDoors(d) == 0 ? "every automatic doorway is already a placed door" : "";
            // ---- a door taken out (Karl, 2026-12-02): in automatic placement a Wall marker keeps the automatic one from coming back
            case "noDoor":
            {
                var k = d.Doors.Find(q => q.Id == I(o, "id") && q.Kind == "Door") ?? throw new InvalidOperationException("no such door");
                if (d.ManualDoors)
                    d.Doors.Remove(k);
                else
                    (k.Kind, k.T) = ("Wall", 0.5);
                return "";
            }
            // ---- doors placed between rooms (Karl, 2026-11-24)
            case "addDoor":
            {
                var (a, b) = (d.RoomById(I(o, "a")), d.RoomById(I(o, "b")));
                if (a is null || b is null || a == b)
                    return "pick two rooms";
                // One door a pair of rooms (placing it again moves it); windows, as many as fit.
                var window = Str(o, "kind") == "Window";
                if (!window)
                    d.Doors.RemoveAll(q => q.Kind == "Wall" && q.Joins(a, b)); // (a door put back where one was taken out)
                var k = window ? null : d.Doors.Find(q => q.Kind == "Door" && q.Joins(a, b));
                if (k is null)
                    d.Doors.Add(k = new RoomDoor { Id = d.NewId(), A = a.Id, B = b.Id, Kind = window ? "Window" : "Door", W = window ? 1.2 : 0.9, H = window ? 0.8 : 2.1 });
                k.T = Math.Clamp(D(o, "t", k.T), 0, 1);
                o["id"] = k.Id;
                return "";
            }
            case "setDoor":
            {
                var k = d.Doors.Find(q => q.Id == I(o, "id")) ?? throw new InvalidOperationException("no such door");
                if (o["t"] is not null) k.T = Math.Clamp(D(o, "t"), 0, 1);
                if (o["w"] is not null) k.W = Math.Clamp(Snap(D(o, "w"), 0.05), 0.3, 6);
                if (o["h"] is not null) k.H = Math.Clamp(Snap(D(o, "h"), 0.05), 0.3, 3);
                if (o["sill"] is not null) k.Sill = Math.Clamp(Snap(D(o, "sill"), 0.05), 0, 3);
                if (o["shape"] is not null && RoomDoor.Shapes.Contains(Str(o, "shape"))) k.Shape = Str(o, "shape");
                if (o["style"] is not null && k.Kind == "Door") k.Style = Str(o, "style") == DesignDoors.Hinged ? DesignDoors.Hinged : DesignDoors.Sliding;
                if (o["leaves"] is not null) k.Leaves = Math.Clamp(I(o, "leaves"), 1, 2);
                if (o["into"] is not null) k.Into = I(o, "into") is var into && (into == k.A || into == k.B) ? into : 0;
                if (o["hinge"] is not null) k.Hinge = Math.Sign(I(o, "hinge"));
                return "";
            }
            case "delDoor":
            {
                d.Doors.RemoveAll(q => q.Id == I(o, "id"));
                return "";
            }
            case "delRiser":
            {
                d.Risers.RemoveAll(q => q.Id == I(o, "id"));
                return "";
            }
            case "addRoom":
            {
                if (d.Rooms.Count >= ShipDesign.MaxRooms)
                    return $"at most {ShipDesign.MaxRooms} rooms";
                var deck = I(o, "deck");
                if (deck < 0 || deck >= d.Decks.Count)
                    return "no such deck";
                var r = new Room { Id = d.NewId(), Deck = deck, Kind = RoomKinds.Find(Str(o, "kind"))?.Name ?? "Cabin" };
                r.KindDefaults();
                SetBox(r, o);
                d.Rooms.Add(r);
                o["id"] = r.Id;
                return "";
            }
            case "setRoom":
            {
                var r = Rm();
                SetBox(r, o);
                // A room in parts is one room: its kind, name and way to the skin go to every part.
                foreach (var q in d.Rooms.Where(q => q == r || (r.Group != 0 && q.Group == r.Group)))
                {
                    if (o["kind"] is not null) { q.Kind = RoomKinds.Find(Str(o, "kind"))?.Name ?? q.Kind; if (o["wallStyle"] is null && o["floor"] is null) q.KindDefaults(); }
                    if (o["label"] is not null) q.Label = Str(o, "label");
                    if (o["toHull"] is not null) q.ToHull = (bool)o["toHull"]!;
                    if (o["runOn"] is not null) q.RunOn = (bool)o["runOn"]!;
                    if (o["runAft"] is not null) q.RunAft = (bool)o["runAft"]!;
                    if (o["wallThick"] is not null) q.WallThick = Math.Clamp(Snap(D(o, "wallThick"), 0.01), 0, Room.WallThickMax);
                    if (o["interior"] is not null) q.Interior = Room.InteriorStyles.FirstOrDefault(k => string.Equals(k, Str(o, "interior"), StringComparison.OrdinalIgnoreCase)) ?? q.Interior;
                    if (o["ribSpacing"] is not null) q.RibSpacing = Math.Clamp(Snap(D(o, "ribSpacing"), 0.25), Room.RibSpacingMin, Room.RibSpacingMax);
                    if (o["panelColour"] is not null) q.PanelColour = Room.Colour(Str(o, "panelColour"), q.PanelColour);
                    if (o["trimColour"] is not null) q.TrimColour = Room.Colour(Str(o, "trimColour"), q.TrimColour);
                    if (o["lights"] is not null) q.Lights = (bool)o["lights"]!;
                    if (o["wallStyle"] is not null) q.WallStyle = Room.WallStyles.FirstOrDefault(k => string.Equals(k, Str(o, "wallStyle"), StringComparison.OrdinalIgnoreCase)) ?? q.WallStyle;
                    if (o["wallColour"] is not null) q.WallColour = Str(o, "wallColour") is { Length: > 0 } wc ? Room.Colour(wc, q.WallColour) : "";
                    if (o["seed"] is not null) q.Seed = Math.Clamp((int)Math.Round(D(o, "seed")), 0, Room.SeedMax);
                    if (o["wear"] is not null) q.Wear = Room.WearKinds.FirstOrDefault(k => string.Equals(k, Str(o, "wear"), StringComparison.OrdinalIgnoreCase)) ?? q.Wear;
                    if (o["floor"] is not null) q.Floor = Room.FloorKinds.FirstOrDefault(k => string.Equals(k, Str(o, "floor"), StringComparison.OrdinalIgnoreCase)) ?? q.Floor;
                }
                // Its glass walls and canopy (DesignRoomGlass.cs): this room's own, not its group's (each part has its own walls).
                if (o["glass"] is JsonObject go)
                    r.Glass.Set(go);
                // Its own height, snapped to 25 cm; its deck's height (or 0) clears it.
                if (o["height"] is not null)
                {
                    var hgt = Snap(Math.Clamp(D(o, "height"), d.Ground ? DesignVehicles.MinDeck : 2.2, 40), 0.25);
                    hgt -= r.Below; // a room merged down through the deck under it counts its height from its own deck's floor
                    r.Height = r.Below == 0 && Math.Abs(hgt - d.Decks[r.Deck].Height) < 0.01 || D(o, "height") <= 0 ? 0 : hgt;
                }
                if (o["deck"] is not null && I(o, "deck") >= 0 && I(o, "deck") < d.Decks.Count) r.Deck = I(o, "deck");
                return "";
            }
            case "dragRoom":
            {
                // A room's handle dragged (DesignHandles.cs): the room as it was when grabbed, the handle and how far along it.
                var rm = Rm();
                if (DesignHandles.ExtOf(Str(o, "handle")) is { } eh)
                {
                    // An extension's handle: the extension as it was when grabbed (ed, ew, et), on its wall as the room is now.
                    if (eh.I < 0 || eh.I >= rm.Exts.Count)
                        return "no such extension";
                    var side = rm.Exts[eh.I].Side;
                    var len = side is "x0" or "x1" ? rm.Z1 - rm.Z0 : rm.X1 - rm.X0;
                    var fe = DesignHandles.DragExt(eh.Part, D(o, "d"), D(o, "ed"), D(o, "ew"), D(o, "et"), len);
                    fe["op"] = "setExt";
                    fe["id"] = I(o, "id");
                    fe["i"] = eh.I;
                    return Run(fe);
                }
                var f = DesignHandles.Drag(Str(o, "handle"), D(o, "d"), D(o, "x0"), D(o, "x1"), D(o, "z0"), D(o, "z1"), D(o, "height"));
                f["op"] = "setRoom";
                f["id"] = I(o, "id");
                return Run(f);
            }
            case "mergeRoom":
            {
                // Two rooms made one (Karl, 2026-11-24): when together they make a rectangle, one box; otherwise one group
                // of segments, open to each other with no door. Its sockets, doors and windows move to the room kept.
                var (a, b) = (d.RoomById(I(o, "a")), d.RoomById(I(o, "b")));
                if (a is null || b is null || a == b)
                    return "pick two rooms";
                const double e = 0.02;
                if (a.Deck != b.Deck)
                {
                    // Across decks (Karl, 2026-11-24): one tall room through both, on the deck the player picks ("owner": "a" or "b").
                    // It keeps the owner's plan; the other room goes.
                    if (!d.Neighbours(a.Deck, b.Deck))
                        return "merge rooms on decks next to each other (one at a time)";
                    if (Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0) < 0.5 || Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0) < 0.5)
                        return "they don't overlap from above: line one up over the other first";
                    var own = Str(o, "owner") == "b" ? b : a;
                    var other = own == a ? b : a;
                    var (lo, hi) = d.Under(a.Deck, b.Deck) ? (a, b) : (b, a);
                    var (dl, dh) = (d.DeckOf(lo), d.DeckOf(hi));
                    double bottom = dl.Floor, top = d.Stacked ? dh.Floor - dh.Height : dh.Floor + dh.Height; // world floor of the lower, roof of the upper
                    var span = Math.Abs(top - bottom);
                    var ownFloor = d.Decks[own.Deck].Floor;
                    own.Below = Math.Round(Math.Abs(ownFloor - bottom), 3);
                    own.Height = Math.Round(span - own.Below, 3);
                    d.Doors.RemoveAll(k => k.Joins(a, b));
                    d.Rooms.Remove(other);
                    foreach (var p in d.Pieces)
                        if (p.Room == other.Id)
                            p.Room = own.Id;
                    foreach (var k in d.Doors)
                    {
                        if (k.A == other.Id) k.A = own.Id;
                        if (k.B == other.Id) k.B = own.Id;
                    }
                    foreach (var k in d.Passages)
                    {
                        if (k.A == other.Id) k.A = own.Id;
                        if (k.B == other.Id) k.B = own.Id;
                    }
                    o["id"] = own.Id;
                    return "";
                }
                var rect = (Math.Abs(a.Z0 - b.Z0) < e && Math.Abs(a.Z1 - b.Z1) < e && (Math.Abs(a.X1 - b.X0) < e || Math.Abs(b.X1 - a.X0) < e))
                        || (Math.Abs(a.X0 - b.X0) < e && Math.Abs(a.X1 - b.X1) < e && (Math.Abs(a.Z1 - b.Z0) < e || Math.Abs(b.Z1 - a.Z0) < e));
                var touch = Math.Min(a.X1, b.X1) - Math.Max(a.X0, b.X0) >= -e && Math.Min(a.Z1, b.Z1) - Math.Max(a.Z0, b.Z0) >= -e;
                if (!touch)
                    return "they don't touch: move one against the other first";
                d.Doors.RemoveAll(k => k.Joins(a, b));
                if (rect)
                {
                    (a.X0, a.X1, a.Z0, a.Z1) = (Math.Min(a.X0, b.X0), Math.Max(a.X1, b.X1), Math.Min(a.Z0, b.Z0), Math.Max(a.Z1, b.Z1));
                    a.Height = Math.Max(a.Height, b.Height);
                    a.Want = null;
                    if (b.Group != 0)
                        foreach (var r in d.Rooms)
                            if (r != b && r.Group == b.Group)
                                r.Group = a.Group != 0 ? a.Group : (a.Group = d.NewId());
                    d.Rooms.Remove(b);
                    foreach (var p in d.Pieces)
                        if (p.Room == b.Id)
                            p.Room = a.Id;
                    foreach (var k in d.Doors)
                    {
                        if (k.A == b.Id) k.A = a.Id;
                        if (k.B == b.Id) k.B = a.Id;
                    }
                    foreach (var k in d.Passages)
                    {
                        if (k.A == b.Id) k.A = a.Id;
                        if (k.B == b.Id) k.B = a.Id;
                    }
                    return "";
                }
                var g = a.Group != 0 ? a.Group : b.Group != 0 ? b.Group : d.NewId();
                foreach (var r in d.Rooms)
                    if (r == a || r == b || (r.Group != 0 && (r.Group == a.Group || r.Group == b.Group)))
                        (r.Group, r.Kind, r.ToHull) = (g, a.Kind, a.ToHull); // one room: one kind, one way to the skin
                return "";
            }
            // ---- a room grown out of a wall or up through its ceiling (Karl, 2026-11-24; replaces the cubby)
            case "addExt":
            {
                var r = Rm();
                if (r.Exts.Count >= RoomExt.Max)
                    return $"at most {RoomExt.Max} extensions a room";
                var side = Str(o, "side");
                if (!RoomExt.Sides.Contains(side))
                    return "no such side";
                var shape = Str(o, "shape");
                var e = new RoomExt { Side = side, Shape = RoomExt.ShapesFor(side).Contains(shape) ? shape : RoomExt.ShapesFor(side)[0],
                    Depth = Math.Clamp(Snap(D(o, "depth", side == "up" ? 1 : 1.5), 0.05), 0.25, 12), Width = Math.Clamp(Snap(D(o, "width", 2), 0.05), 0.5, 40) };
                r.Exts.Add(e);
                return "";
            }
            case "setExt":
            {
                var r = Rm();
                var i = I(o, "i");
                if (i < 0 || i >= r.Exts.Count)
                    return "no such extension";
                var e = r.Exts[i];
                if (o["shape"] is not null && RoomExt.ShapesFor(e.Side).Contains(Str(o, "shape"))) e.Shape = Str(o, "shape");
                if (o["depth"] is not null) e.Depth = Math.Clamp(Snap(D(o, "depth"), 0.05), 0.25, 12);
                if (o["width"] is not null) e.Width = Math.Clamp(Snap(D(o, "width"), 0.05), 0.5, 40);
                if (o["t"] is not null) e.T = Math.Clamp(D(o, "t"), 0, 1);
                return "";
            }
            case "delExt":
            {
                var r = Rm();
                var i = I(o, "i");
                if (i >= 0 && i < r.Exts.Count)
                    r.Exts.RemoveAt(i);
                return "";
            }
            case "mount":
            {
                // A socket mounted from a room (Karl, 2026-11-24): from a point on the room's wall, floor or ceiling, out along that face's
                // normal to where the line leaves the hull; the piece goes on the skin there and opens into the room. "replace" names the
                // last preview's piece, which goes first.
                if (d.PieceById(I(o, "replace")) is { } old)
                    d.Pieces.Remove(old);
                var room = d.RoomById(I(o, "room")) ?? throw new InvalidOperationException("no such room");
                var kind = PieceKinds.Find(Str(o, "kind")) ?? throw new InvalidOperationException("no such piece");
                if (kind.Where != "skin")
                    throw new InvalidOperationException($"a {kind.Name} goes on an end of a hull, not from a room");
                if (d.Pieces.Count >= ShipDesign.MaxPieces)
                    return $"at most {ShipDesign.MaxPieces} pieces";
                double x = D(o, "x"), y = D(o, "y"), z = D(o, "z"), nx = D(o, "nx"), ny = D(o, "ny"), nz = D(o, "nz");
                var nl = Math.Sqrt(nx * nx + ny * ny + nz * nz);
                if (nl < 1e-6)
                    return "no direction to cut in";
                (nx, ny, nz) = (nx / nl, ny / nl, nz / nl);
                HullBody? inside = null;
                double ex = 0, ey = 0, ez = 0;
                for (var f = 0.0; f < 60; f += 0.05)
                {
                    double px = x + nx * f, py = y + ny * f, pz = z + nz * f;
                    var h = d.Hulls.FirstOrDefault(b => b.Depth(px, py, pz) > 0);
                    if (h is null)
                    {
                        if (inside is not null)
                            break;
                        continue;
                    }
                    inside = h;
                    (ex, ey, ez) = (px, py, pz);
                }
                if (inside is null)
                    return "no hull that way";
                var p = new Piece { Id = d.NewId(), Kind = kind.Name, Mirror = (bool?)o["mirror"] ?? false, Pair = (bool?)o["pair"] ?? false, Size = Math.Clamp(D(o, "size", 1), 0.25, 4), Recess = Math.Clamp(D(o, "recess", 0), 0, 2), Room = room.Id };
                var copy = inside.Copies == 2 && Math.Abs(ex - inside.CopyX(1)) < Math.Abs(ex - inside.CopyX(0)) ? 1 : 0;
                d.Pieces.Add(p);
                Attach(p, new JsonObject { ["hull"] = inside.Id, ["copy"] = copy, ["surface"] = "skin", ["x"] = ex, ["y"] = ey, ["z"] = ez });
                o["id"] = p.Id;
                return "";
            }
            case "splitRoom":
            {
                // A room cut in two across its longer side; the parts stay one room (a group), each sized on its own.
                if (d.Rooms.Count >= ShipDesign.MaxRooms)
                    return $"at most {ShipDesign.MaxRooms} rooms";
                var r = Rm();
                var alongX = r.X1 - r.X0 >= r.Z1 - r.Z0;
                var len = alongX ? r.X1 - r.X0 : r.Z1 - r.Z0;
                if (len < 2)
                    return "a room needs 2 m to split (each part keeps a metre)";
                if (r.Group == 0)
                    r.Group = d.NewId();
                var n = Room.FromJson(r.ToJson(), d.NewId());
                n.Height = r.Height;
                var mid = Snap((alongX ? r.X0 : r.Z0) + len / 2, 0.25);
                if (alongX) { r.X1 = mid; n.X0 = mid; } else { r.Z1 = mid; n.Z0 = mid; }
                d.Rooms.Add(n);
                o["id"] = n.Id;
                return "";
            }
            case "delRoom":
            {
                var r = Rm();
                d.Rooms.Remove(r);
                d.Doors.RemoveAll(q => q.A == r.Id || q.B == r.Id);
                d.Passages.RemoveAll(q => q.A == r.Id || q.B == r.Id);
                d.Cabinets.RemoveAll(q => q.Room == r.Id); // (its hull cabinets go with it)
                foreach (var p in d.Pieces)
                    if (p.Room == r.Id)
                        p.Room = 0;
            }
                return "";
            // ---- slicing into production pieces (DesignSlice.cs; Sean, 2026-11-28). A cut's "at" is in design metres.
            case "setSlice":
            {
                var sl = d.Slice;
                if (o["dir"] is not null) sl.Dir = Str(o, "dir") == "v" ? "v" : "h";
                if (o["size"] is not null) sl.Size = Math.Clamp(D(o, "size"), SliceSettings.MinSize, SliceSettings.MaxSize);
                if (o["snap"] is not null) sl.Snap = (bool)o["snap"]!;
                if (o["length"] is not null) sl.Length = SliceSettings.ClampLength(D(o, "length"));
                if (o["joints"] is not null) sl.Joints = Str(o, "joints") == "parallel" ? "parallel" : "stagger";
                if (o["deckPiece"] is not null) sl.DeckPiece = Math.Clamp(D(o, "deckPiece"), 0, SliceSettings.MaxDeckPiece);
                if (o["limit"] is not null)
                {
                    if (!SliceSettings.Limits.Contains(Str(o, "limit")))
                        return "the largest piece is oven, ovenXL or section";
                    sl.Limit = Str(o, "limit");
                }
                return "";
            }
            case "addCut":
            {
                var h = H();
                if (d.Slice.Cuts.Count >= SliceSettings.MaxCuts)
                    return $"a design has at most {SliceSettings.MaxCuts} hand cuts";
                var dir = Str(o, "dir") == "h" ? "h" : "v";
                var c = new SliceCut { Id = d.Slice.NewCutId(), Hull = h.Id, Dir = dir, At = DesignSlice.FromDesign(d, h.Id, dir, D(o, "at")) };
                d.Slice.Cuts.Add(c);
                o["id"] = c.Id;
                return CutPlace(d, h, c);
            }
            case "moveCut":
            {
                var c = d.Slice.Cuts.Find(k => k.Id == I(o, "id")) ?? throw new InvalidOperationException("no such cut");
                c.At = DesignSlice.FromDesign(d, c.Hull, c.Dir, D(o, "at"));
                return CutPlace(d, d.Hull(c.Hull)!, c);
            }
            case "delCut":
                if (d.Slice.Cuts.RemoveAll(k => k.Id == I(o, "id")) == 0)
                    return "no such cut";
                return "";
            case "resetCuts":
                d.Slice.Cuts.Clear();
                return "";
            case "netNook" or "netRiser" or "netCrawlway" or "netRail" or "netShells": // the Service layer (DesignNetwork.Service.cs)
                return DesignNetwork.Edit(d, o);
            case "addCabinet" or "setCabinet" or "delCabinet": // hull cabinets (DesignCabinets.cs)
                return DesignCabinets.Edit(d, o);
            default:
                return "unknown command " + op;
        }
    }

    /// <summary>
    /// Runs one issue's fix command and keeps it only if it holds (<see cref="DesignFixes.Holds"/>); else the design goes back as it was
    /// and the answer says why. <paramref name="after"/>: the checks as the design now stands (after the fix, or <paramref name="before"/>
    /// when it was taken back), so Fix all needn't run them again.
    /// </summary>
    private string TryFix(DesignScene.Issue i, DesignScene.Check before, out DesignScene.Check after)
    {
        after = before;
        var fix = JsonNode.Parse(i.Fix)!.AsObject();
        if ((string?)fix["op"] is "fix" or "fixAll")
            return "a fix can't run another fix";
        var snap = Design.ToJson(false);
        string why;
        try { why = Run(fix); if (why.Length == 0) DesignHangar.Fit(Design); }
        catch (Exception e) { why = e.Message; }
        if (why.Length == 0)
        {
            var now = DesignScene.Run(Design);
            if (DesignFixes.Holds(i, before, now))
                after = now;
            else
                why = "the fix didn't clear it without making something else wrong, so it was taken back";
        }
        if (why.Length > 0)
            Design = ShipDesign.FromJson(snap);
        return why;
    }

    /// <summary>
    /// Every problem that has a fix, one at a time, the checks carried on from each (a fix can clear or change others). A fix that doesn't
    /// hold is passed over (of two alike, only the one that failed); one that adds to the ship (<see cref="DesignScene.Issue.Alone"/>) is
    /// left to its own button. At most <see cref="DesignFixes.MaxAll"/> fixes, and <see cref="DesignFixes.MaxAllMs"/> of work: the page and
    /// the game run it on their one thread, so a big ship gets the rest on the next press. One editor command, so one undo step; refused
    /// when nothing was fixed.
    /// </summary>
    private string FixAll()
    {
        var failed = new Dictionary<(string, string), int>(); // (text, what) -> how many alike were tried and failed
        var done = 0;
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var c = DesignScene.Run(Design);
        for (var k = 0; k < DesignFixes.MaxAll && clock.ElapsedMilliseconds < DesignFixes.MaxAllMs; k++)
        {
            DesignScene.Issue? pick = null;
            var seen = new Dictionary<(string, string), int>();
            foreach (var q in c.Issues)
            {
                if (q.Fix.Length == 0 || q.Alone)
                    continue;
                var n = seen.GetValueOrDefault((q.Text, q.What));
                seen[(q.Text, q.What)] = n + 1;
                if (n >= failed.GetValueOrDefault((q.Text, q.What)))
                {
                    pick = q;
                    break;
                }
            }
            if (pick is null)
                break;
            if (TryFix(pick, c, out c).Length == 0)
                done++;
            else
                failed[(pick.Text, pick.What)] = failed.GetValueOrDefault((pick.Text, pick.What)) + 1;
        }
        return done > 0 ? "" : "nothing here can be fixed automatically";
    }

    /// <summary>
    /// A hand cut kept on its body and clear of the pieces on its skin. Moving off a piece is not an error, so the cut stays; the
    /// editor's answer has no room for a note, so the scene's cut shows where it went.
    /// </summary>
    private static string CutPlace(ShipDesign d, HullBody h, SliceCut c)
    {
        if (c.Dir == "v")
            c.At = Math.Clamp(c.At, h.Front, h.Back);
        else
            c.At = Math.Clamp(c.At, h.Ring.Min(s => s.P.Min(q => q.Y)), h.Ring.Max(s => s.P.Max(q => q.Y)));
        DesignSlice.Clear(d, c);
        return "";
    }

    /// <summary>
    /// An airlock's chamber: an Airlock room 2.5 m square behind a socket on a side, on the deck its door opens onto, set in from the skin
    /// until it fits (no room is made when one is already in reach).
    /// </summary>
    private string AutoRoom(Piece p)
    {
        var d = Design;
        var kind = PieceKinds.Find(p.Kind)!;
        var (at, n) = DesignScene.Spots(d, p).First();
        // The door's place and its outward normal on the deck's plane (u across, v the floor's other way), and its height off the floor.
        var (pu, pv, nu, nv, nUp) = d.Stacked ? (at[0], at[1], n[0], n[1], n[2]) : (at[0], at[2], n[0], n[2], n[1]);
        if (Math.Abs(nUp) > 0.7)
            return "an airlock room goes behind a door in a wall; through a floor or a ceiling, lay the room yourself";
        if (d.Rooms.Count >= ShipDesign.MaxRooms)
            return $"at most {ShipDesign.MaxRooms} rooms";
        // The deck its door opens onto: of decks at that height, one in the socket's own body first, then one in any body.
        bool At(Deck k) => d.Stacked ? at[2] <= k.Floor + 0.6 && at[2] >= k.Floor - k.Height : at[1] >= k.Floor - 0.6 && at[1] <= k.Ceiling;
        var deck = d.Decks.FindIndex(k => At(k) && k.Hull == p.Hull);
        if (deck < 0)
            deck = d.Decks.FindIndex(k => At(k) && k.Hull == 0);
        if (deck < 0)
            deck = d.Decks.FindIndex(At);
        if (deck < 0)
            return "the door is on no deck: move it to a deck";
        var dk = d.Decks[deck];
        var across = Math.Abs(nu) >= Math.Abs(nv);
        var sgn = Math.Sign(across ? nu : nv);
        for (var off = 0.25; off <= 3.01; off += 0.25)
        {
            double edge = Snap((across ? pu : pv) - sgn * off, 0.25), far = edge - sgn * 2.5, mid = Snap(across ? pv : pu, 0.25);
            var r = across ? new Room { X0 = edge, X1 = far, Z0 = mid - 1.25, Z1 = mid + 1.25 } : new Room { Z0 = edge, Z1 = far, X0 = mid - 1.25, X1 = mid + 1.25 };
            r.Normalise();
            var fits = true;
            foreach (var up in new[] { 0.05, dk.Height - 0.02 })
                foreach (var u in new[] { r.X0, r.X1 })
                    foreach (var v in new[] { r.Z0, r.Z1 })
                    {
                        var w = d.World(dk, u, v, up);
                        fits &= d.Hulls.Any(h => h.Depth(w[0], w[1], w[2]) >= 0.06);
                    }
            if (!fits)
                continue;
            if (d.Rooms.Any(o => o.Deck == deck && Math.Min(r.X1, o.X1) - Math.Max(r.X0, o.X0) > 0.01 && Math.Min(r.Z1, o.Z1) - Math.Max(r.Z0, o.Z0) > 0.01))
                return ""; // a room is already there: the airlock opens into it
            r.Id = d.NewId();
            r.Deck = deck;
            r.Kind = "Airlock room";
            d.Rooms.Add(r);
            return "";
        }
        return $"no 2.5 m airlock room fits behind the {kind.Name} on deck {deck + 1}";
    }

    /// <summary>A new deck in a body (Karl, 2026-11-26: a side pod's own decks): the first 40 cm over its keel, the next over the last
    /// of that body's; its rooms clip to that body. Returns its index.</summary>
    private int BodyDeck(HullBody hb)
    {
        var d = Design;
        var bb = hb.Bounds();
        var own = d.Decks.Where(k => k.Hull == hb.Id).ToList();
        Deck nd;
        if (d.Stacked)
        {
            var fore = own.MinBy(k => k.Floor);
            nd = new Deck { Floor = fore is null ? Snap(bb.Z1 - 1, 0.25) : fore.Floor - fore.Height - 0.25, Height = fore?.Height ?? 3 };
        }
        else
        {
            var last = own.MaxBy(k => k.Floor);
            var room = bb.Y1 - bb.Y0 - 0.8;
            nd = new Deck { Floor = last is null ? Math.Ceiling((bb.Y0 + 0.4) * 4) / 4 : last.Ceiling + 0.25, Height = last?.Height ?? Math.Clamp(Math.Floor(room * 4) / 4, d.Ground ? DesignVehicles.MinDeck : 2.2, 3) };
        }
        nd.Hull = hb.Id;
        d.Decks.Add(nd);
        return d.Decks.Count - 1;
    }

    /// <summary>
    /// Fills a secondary body (a side pod, a nacelle) with one room (Karl, 2026-11-28): <c>hull</c>, which <c>copy</c> of a mirrored body,
    /// the <c>deck</c> (one of that body's; otherwise its first, or a new one), the room's <c>kind</c>, and <c>mirror</c>: the same room in
    /// its partner too (a mirrored body's other copy, or a body of its own placed opposite, at -x). The room runs out to the skin at its
    /// sides and on into the nose and the stern, as long as the body's floor reaches, so it takes the whole body at that deck.
    /// </summary>
    private string FillHull(JsonObject o)
    {
        var d = Design;
        var h = d.Hull(I(o, "hull")) ?? throw new InvalidOperationException("no such hull");
        if (d.Hulls.Count > 0 && h == d.Hulls[0])
            return "the main hull holds the whole ship's decks: fill a side pod or a nacelle, or lay its rooms yourself";
        var copy = Math.Clamp(I(o, "copy"), 0, h.Copies - 1);
        var kind = RoomKinds.Find(Str(o, "kind"))?.Name ?? "Cabin";
        var deck = I(o, "deck", -1);
        if (deck < 0 || deck >= d.Decks.Count || d.Decks[deck].Hull != h.Id)
            deck = d.Decks.FindIndex(k => k.Hull == h.Id);
        if (deck < 0)
        {
            if (d.Decks.Count >= ShipDesign.MaxDecks)
                return $"at most {ShipDesign.MaxDecks} decks";
            deck = BodyDeck(h);
        }
        var why = FillOne(h, copy, deck, kind, out var room);
        if (why.Length > 0)
            return why;
        o["id"] = room!.Id;
        if (!((bool?)o["mirror"] ?? false))
            return "";
        // Its partner: the mirrored body's other copy, on the same deck, or a body of its own at -x with the same height and place along.
        if (h.Copies == 2)
            return FillOne(h, 1 - copy, deck, kind, out _);
        var p = d.Hulls.Find(q => q != h && q != d.Hulls[0] && q.Copies == 1 && Math.Abs(q.X + h.X) < 0.05 && Math.Abs(q.Y - h.Y) < 0.05 && Math.Abs(q.Z - h.Z) < 0.05);
        if (p is null || Math.Abs(h.X) < 0.05)
            return $"{h.Name} has no mirrored partner: tick Mirror on the body, or set a body opposite it";
        // The partner's deck of the same rank (its first if ours is its first), or a new one.
        var rank = d.Decks.Take(deck).Count(k => k.Hull == h.Id);
        var theirs = d.Decks.Select((k, i) => (k, i)).Where(q => q.k.Hull == p.Id).Select(q => q.i).ToList();
        int pd;
        if (rank < theirs.Count)
            pd = theirs[rank];
        else if (d.Decks.Count >= ShipDesign.MaxDecks)
            return $"at most {ShipDesign.MaxDecks} decks";
        else
        {
            pd = BodyDeck(p);
            var mine = d.Decks[deck];
            (d.Decks[pd].Floor, d.Decks[pd].Height) = (mine.Floor, mine.Height); // level with ours
        }
        return FillOne(p, 0, pd, kind, out _);
    }

    /// <summary>One room filling one copy of a body on one of its decks; refused when a room is already there or none fits.</summary>
    private string FillOne(HullBody h, int copy, int deck, string kind, out Room? room)
    {
        room = null;
        var d = Design;
        if (d.Rooms.Count >= ShipDesign.MaxRooms)
            return $"at most {ShipDesign.MaxRooms} rooms";
        var cx = h.CopyX(copy);
        var b = h.Bounds();
        var half = b.X1 - Math.Max(h.CopyX(0), h.CopyX(h.Copies - 1)); // the widest half width of one copy
        var (v0, v1) = d.Stacked ? (b.Y0, b.Y1) : (b.Z0, b.Z1);
        var name = h.Name;
        if (d.Rooms.Any(q => q.Deck == deck && Math.Min(q.X1, cx + half) - Math.Max(q.X0, cx - half) > 0.01))
            return $"{name} already has rooms on deck {deck + 1}: delete them first, or pick another deck";
        // A metre wide at the copy's middle: its sides go out to the skin by themselves (ToHull). Its ends come in a quarter metre at a
        // time from whichever end pokes out, then run on into the nose and the stern (RunOn, RunAft).
        var r = new Room
        {
            Id = d.NewId(), Deck = deck, Kind = kind, ToHull = true, RunOn = true, RunAft = true,
            X0 = Snap(cx, 0.25) - 0.5, X1 = Snap(cx, 0.25) + 0.5, Z0 = Math.Ceiling((v0 + 0.25) * 4) / 4, Z1 = Math.Floor((v1 - 0.25) * 4) / 4,
        };
        r.KindDefaults();
        if (r.Z1 - r.Z0 < 1)
            return $"{name} is too short for a room";
        d.Rooms.Add(r);
        var outs = new List<(double X, double Z)>();
        for (var k = 0; k < 400 && DesignScene.Outside(d, r, outs) > 0; k++)
        {
            if (r.Z1 - r.Z0 < 1.25)
                break;
            var mid = (r.Z0 + r.Z1) / 2;
            int fore = outs.Count(q => q.Z < mid), aft = outs.Count - fore;
            if (fore >= aft) r.Z0 += 0.25;
            else r.Z1 -= 0.25;
            outs.Clear();
        }
        outs.Clear();
        if (DesignScene.Outside(d, r, outs) > 0)
        {
            d.Rooms.Remove(r);
            return $"no room fits in {name} on deck {deck + 1} ({d.Decks[deck].Height:0.##} m tall): move the deck, lower it, or make the body roomier";
        }
        room = r;
        return "";
    }

    private static void SetBox(Room r, JsonObject o)
    {
        if (o["x0"] is not null) r.X0 = Snap(D(o, "x0"), 0.25);
        if (o["x1"] is not null) r.X1 = Snap(D(o, "x1"), 0.25);
        if (o["z0"] is not null) r.Z0 = Snap(D(o, "z0"), 0.25);
        if (o["z1"] is not null) r.Z1 = Snap(D(o, "z1"), 0.25);
        if (o["x0"] is not null || o["x1"] is not null || o["z0"] is not null || o["z1"] is not null)
            r.Want = null; // drawn anew: this is its plan now
        r.Normalise();
    }

    private static void ApplySection(HullBody h, int i, string preset)
    {
        var sec = Array.Find(DesignTemplates.Sections, s => s.Name == preset);
        if (sec.P is null)
            throw new InvalidOperationException("no such section shape");
        h.Stations[i].P = DesignTemplates.Resample(sec.P, h.Stations[i].P.Count);
    }

    /// <summary>
    /// Puts a piece where the page's pointer met a hull: <c>hull</c>, <c>copy</c>, <c>surface</c> (skin, fore, aft) and the world point <c>x y z</c>.
    /// </summary>
    private void Attach(Piece p, JsonObject o)
    {
        var h = Design.Hull(I(o, "hull", p.Hull)) ?? throw new InvalidOperationException("no such hull");
        var kind = PieceKinds.Find(p.Kind)!;
        var surface = Str(o, "surface", "skin");
        if (kind.Where != "skin" && surface == "skin")
            throw new InvalidOperationException($"a {p.Kind} goes on an end of a hull (its stern or bow face)");
        p.Hull = h.Id;
        p.Copy = Math.Clamp(I(o, "copy"), 0, h.Copies - 1);
        p.Surface = surface;
        var lx = D(o, "x") - h.CopyX(p.Copy);
        var ly = D(o, "y") - h.Y;
        var lz = D(o, "z") - h.Z;
        if (surface == "skin")
        {
            p.Z = Snap(Math.Clamp(lz, h.Front, h.Back), 0.1);
            p.Side = lx < -0.01 ? -1 : 1;
            p.T = Math.Round(h.NearestT(lx, ly, p.Z), 4);
        }
        else
        {
            p.U = Snap(lx, 0.1);
            p.V = Snap(ly, 0.1);
        }
    }

    /// <summary>After a station moves, a piece past the body's ends stays on its end.</summary>
    private void KeepPieces(HullBody h)
    {
        foreach (var p in Design.Pieces)
            if (p.Hull == h.Id && p.Surface == "skin")
                p.Z = Math.Clamp(p.Z, h.Front, h.Back);
    }
}
