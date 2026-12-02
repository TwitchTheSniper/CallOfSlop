using static CallOfSlop.PartKit.PartKitMath;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// A mine shaft's hoist pieces (terrain brief K5, Sean 2026-12-02; design https://claude.ai/artifact/8kEhhhcDpwAbVZcjocLtVK "Shaft"):
/// Constructs/Parts/Shaft. Each is the one catalogue size of a press pattern on a die there was, which presses it at any size; each is a
/// loose part and goes on a design as a Catalogue part piece. A headframe is not a part: a Drill Mast or beams with a Sheave on top and a
/// Hoist Drum at the foot (RigParts). Their working is ConstructShaft.cs:
///   Skip         a door scoop on a bail with an eye for the drum's rope: it tips at the headframe (ScoopParts.Shaft.cs; Bucket die).
///   Cage         a car with an eye on its roof: a person rides it up and down the shaft (Tank die, grown alike by its across).
///   Shaft Guide  rails and ladder rungs bolted down a shaft's wall, a lamp socket at its top: a Skip or a Cage beside it rides it without
///                swinging, and F climbs it, guide to guide (Beam die, stretched along its y).
/// Frames: x across, y up, z out of the wall into the shaft (a guide's rungs face +z, where a climber stands). No Assembler rows: they are
/// pressed (Assembling.cs SkipFolders).
/// </summary>
public sealed class ShaftParts : IPartGenerator
{
    public string Name => "shaft_parts";

    private const string Out = "Constructs/Parts/Shaft";
    private const string Steel = "#7c838c", Dark = "#30343a", Paint = "#d9a23d", Mesh = "#5d646c", Pin = "#8a8f98";

    /// <summary>The pieces in the order they are written.</summary>
    internal static readonly string[] Names = ["Skip", "Cage", "Shaft Guide"];

    public void Make(PartOutput o) => WriteParts(o, Out, [("", ScoopParts.Skip()), ("", Cage()), ("", ShaftGuide())]);

    private static Part New(string name, string desc, string role = "frame", string tool = "welder") =>
        new(name, Small, "Rigs", desc, role: role, tool: tool, material: "steel", color: Steel, group: "Gathering");

    /// <summary>The mass of a catalogue blank (kg) times the share a piece keeps of it.</summary>
    private static double BlankKg(string blank, double share) =>
        CallOfSlop.Pressed.VolumeMass(CallOfSlop.Pressed.ParseBlank(blank) ?? throw new InvalidOperationException($"shaft_parts: {blank} isn't a blank")).Mass * share;

    /// <summary>The Cage: 2 m square, 2.5 m tall inside its roof; mesh on three sides, open on +z with a toe board; its eye on a roof beam.</summary>
    private static Part Cage()
    {
        var p = New("Cage", "A mine shaft's cage: hang it by its roof eye from a Hoist Drum's rope over the headframe's sheave, beside Shaft Guides so it doesn't swing. Step in by its open side and ride it down and up as the drum's wire says.");
        double x0 = Small.Lo(), x1 = Small.Hi(8), y0 = Small.Lo(), y1 = Small.Hi(11), z0 = Small.Lo(), z1 = Small.Hi(8);
        double mx = (x0 + x1) / 2, mz = (z0 + z1) / 2, post = 0.1, floor = 0.1, roof = y1 - 0.12;
        p.Add(Box([x0, y0, z0], [x1, y0 + floor, z1], Dark)); // the floor
        p.Add(Box([x0 + 0.05, y0 + floor, z0 + 0.05], [x1 - 0.05, y0 + floor + 0.012, z1 - 0.05], Mesh, detail: true)); // its tread plate
        foreach (var x in new[] { x0, x1 - post })
            foreach (var z in new[] { z0, z1 - post })
                p.Add(Box([x, y0 + floor, z], [x + post, roof, z + post])); // the corner posts
        p.Add(Box([x0, roof, z0], [x1, y1 - 0.06, z1], Steel)); // the roof
        p.Add(Box([x0 + 0.1, y1 - 0.06, mz - 0.1], [x1 - 0.1, y1, mz + 0.1], Paint)); // the roof's eye beam
        // Mesh on the back (-z) and the sides, a solid panel each (what stops a rider), a frame of rails over it.
        p.Add(Box([x0 + post, y0 + floor, z0 + 0.02], [x1 - post, roof, z0 + 0.05], Mesh));
        p.Add(Box([x0 + 0.02, y0 + floor, z0 + post], [x0 + 0.05, roof, z1 - post], Mesh));
        p.Add(Box([x1 - 0.05, y0 + floor, z0 + post], [x1 - 0.02, roof, z1 - post], Mesh));
        foreach (var y in new[] { y0 + 1.0, y0 + 1.9 })
        {
            p.Add(Box([x0 + post, y, z0 - 0.004], [x1 - post, y + 0.06, z0 + 0.02], Steel, detail: true));
            p.Add(Box([x0 - 0.004, y, z0 + post], [x0 + 0.02, y + 0.06, z1 - post], Steel, detail: true));
            p.Add(Box([x1 - 0.02, y, z0 + post], [x1 + 0.004, y + 0.06, z1 - post], Steel, detail: true));
        }
        p.Add(Box([x0 + post, y0 + floor, z1 - 0.05], [x1 - post, y0 + floor + 0.15, z1 - 0.02], Paint)); // the toe board at the open side
        p.Add(Box([x0 + post + 0.004, roof - 0.12, z1 - 0.06], [x1 - post - 0.004, roof - 0.004, z1 - 0.004], Paint, detail: true)); // the head bar
        p.Add(Box([mx - 0.07, y1 + 0.002, mz - 0.07], [mx + 0.07, y1 + 0.16, mz + 0.07], Pin, detail: true, shape: Kw(("shape", "cylinder"), ("segments", 12), ("front", "+x")))); // the eye
        foreach (var x in new[] { x0 - 0.08, x1 })
            foreach (var y in new[] { y0 + 0.2, roof - 0.3 })
                p.Add(Box([x, y, z0 + 0.4], [x + 0.08, y + 0.2, z0 + 0.6], Dark, detail: true)); // the guide shoes
        p.Sock("under", [mx, y0, mz], "-y");
        p.Sock("back", [mx, y0 + 1.25, z0], "-z");
        p.Sock("roof", [mx, y1, mz], "+y");
        p.Sock("lamp", [mx, roof, mz], "-y");
        p.Set(("rig", Kw(("kind", "cage"), ("eye", Vec(mx, y1 - 0.03, mz)))), ("collider", "boxes")); // (the eye's point within the roof beam: a part's points stay inside its solid bounds)
        p.Stats(BlankKg("hollow 200x200x250 steel", 0.12), 1400, 20);
        return p;
    }

    /// <summary>The Shaft Guide: 0.5 m wide, 4 m up its y; two rails (the ladder's stiles) on a bracket off the wall, rungs every 0.3 m.</summary>
    private static Part ShaftGuide()
    {
        var p = New("Shaft Guide", "A mine shaft's guide: bolt guides end to end down the shaft's wall. A Skip or a Cage hanging beside them rides them without swinging, and F climbs their rungs, guide to guide. A lamp socket at its top.");
        double x0 = Small.Lo(), x1 = Small.Hi(2), y0 = Small.Lo(), y1 = Small.Hi(16), z0 = Small.Lo(), z1 = Small.Hi(2);
        double mx = (x0 + x1) / 2, rail = 0.06;
        p.Add(Box([mx - 0.12, y0, z0], [mx + 0.12, y1, z0 + 0.05], Dark)); // the backing strap on the wall
        foreach (var y in new[] { y0 + 0.4, y0 + 2.0, y1 - 0.4 })
            p.Add(Box([x0 + 0.02, y - 0.06, z0 + 0.05], [x1 - 0.02, y + 0.06, z0 + 0.3], Steel)); // the buntons to the rails
        foreach (var x in new[] { x0, x1 - rail })
            p.Add(Box([x, y0, z0 + 0.3], [x + rail, y1, z1])); // the rails (the stiles)
        for (var y = y0 + 0.2; y < y1 - 0.05; y += 0.3)
            p.Add(Box([x0 + rail, y, z1 - 0.07], [x1 - rail, y + 0.035, z1 - 0.035], Pin, detail: true)); // a rung
        p.Add(Box([x1 + 0.004, y1 - 0.28, z1 - 0.16], [x1 + 0.03, y1 - 0.12, z1 - 0.04], Paint, detail: true)); // the lamp's bracket on the +x rail
        p.Sock("-y", [mx, y0, z0 + 0.25], "-y");
        p.Sock("+y", [mx, y1, z0 + 0.25], "+y");
        p.Sock("wall", [mx, (y0 + y1) / 2, z0], "-z");
        p.Sock("lamp", [x1, y1 - 0.2, z1 - 0.1], "+x");
        p.Set(("ladder", R(y1)), ("rig", Kw(("kind", "guide"))), ("collider", "boxes"));
        p.Stats(BlankKg("hollow 50x50x400 steel", 0.4), 600, 20);
        return p;
    }
}
