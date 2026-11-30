using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// Skin bakes (the ship slicer, Sean 2026-11-28: "Send pieces to works"): a sliced design's pieces are plain hull skins
/// (<c>Hull Section (... - 0 - | ...)</c>, HullLoft.Section.cs) that a Panel Former forms. At Zero Day Works II the main station's network
/// holds no Panel Former: every former stands on a line whose runs end at that line's own station, and the only way from a line to the main
/// station's pick pads is its Bake Oven's roll-out. So a station whose own Panel Formers can't bring it a skin orders the skin of an oven
/// instead (<see cref="ConstructStation.PlaceKind"/>): the order <c>Skin bake Hull Section (...)</c>, its Part the skin's id here (as a
/// sub-assembly's is, and never on the wire or in a save: its key is). The oven's kit is the skin alone (<c>Skin bake Hull Section (...) kit</c>),
/// which the line's station orders of its own Panel Former as any kit's piece; the bake hands the skin on as it is (<see cref="SkinBaked"/>),
/// and the oven rolls it out to the main station's pads. A Laser Cutter's cut plate (a sliced design's deck strip) goes the same way. Dressing the skin on the way is a later step. Docs: production.md "Skin bakes".
/// </summary>
public static partial class BakeKits
{
    public const string SkinPrefix = "Skin bake ";

    /// <summary>Is this an oven's skin order's name (<see cref="SkinPrefix"/> and a plain skin's key)? Allocates nothing.</summary>
    public static bool IsSkinName(string? name) =>
        name != null && name.StartsWith(SkinPrefix, StringComparison.Ordinal)
        && (name.AsSpan(SkinPrefix.Length).StartsWith(HullLoft.SectionPrefix, StringComparison.Ordinal) && name.Contains(" - 0 - | ", StringComparison.Ordinal)
            || name.AsSpan(SkinPrefix.Length).StartsWith(HullLoft.CutPlatePrefix, StringComparison.Ordinal)); // (the key was read whole where the order was made: SkinOrder)

    /// <summary>Is this a key a skin bake hands on: a plain hull skin's or a cut plate's?</summary>
    private static bool IsSkinKey(string name) => HullLoft.IsPlainSectionName(name) || name.StartsWith(HullLoft.CutPlatePrefix, StringComparison.Ordinal) && HullLoft.IsCutName(name);

    /// <summary>Is this part a plain hull skin an oven may hand on (<see cref="SkinOrder"/>)?</summary>
    public static bool IsSkin(ConstructPartDef d) => d.IsNamedRuntime && IsSkinKey(d.Name) && d.Name.Length + SkinPrefix.Length <= ConstructParts.MaxRuntimeName;

    /// <summary>
    /// Is this body a skin kit an oven holds still on its hearth: one plain hull skin, alone or dressed (a sliced skin with its dress welded
    /// on, GameSandboxSliceDecks.Dressed)? Its curved face tips it off the hearth when let go (2026-11-28 for lone skins, 2026-11-30 for
    /// dressed ones). A deck piece (two cut plates or more) lies flat and isn't one. Allocates nothing.
    /// </summary>
    public static bool IsSkinKit(Construct b)
    {
        if (b.PartCount == 1)
            return IsSkin(b.DefOf(0)); // (a lone skin or cut plate: a skin bake's kit)
        var skins = 0;
        for (var i = 0; i < b.PartCount && skins < 2; i++)
            if (IsSkin(b.DefOf(i)))
                skins += HullLoft.IsPlainSectionName(b.DefOf(i).Name) ? 1 : 2; // (a cut plate in a group is a deck piece's: never held)
        return skins == 1;
    }

    /// <summary>The skin key of an oven's skin order's name (null: not one).</summary>
    public static string? SkinKey(string? name) => IsSkinName(name) ? name![SkinPrefix.Length..] : null;

    /// <summary>An oven's order for a plain skin by its key, its id this process's own (null: not a plain skin's key, or its part can't be made).</summary>
    public static WorkOrder? SkinOrder(string key, int count) =>
        IsSkinKey(key) && ConstructParts.Find(key) is { } d && IsSkin(d)
            ? new WorkOrder { Name = SkinPrefix + key, Part = (ushort)d.Id, Count = (ushort)Math.Clamp(count, 1, WorkOrders.MaxCount) }
            : null;

    /// <summary>The skin an oven's skin order bakes (null: not one).</summary>
    public static ConstructPartDef? SkinDef(in WorkOrder o) =>
        SkinKey(o.Name) is not { } key ? null : ConstructParts.Get(o.Part) is { } got && got.Name == key ? got : ConstructParts.Find(key);

    private static readonly Dictionary<string, ConstructBuild.Blueprint?> SkinPrints = new(StringComparer.Ordinal);

    /// <summary>A skin bake's kit blueprint, <c>Skin bake {key} kit</c>: the skin alone, at the origin and unturned. Made once a key.</summary>
    public static ConstructBuild.Blueprint? SkinPrint(ConstructPartDef d)
    {
        if (!IsSkin(d))
            return null;
        lock (Gate)
        {
            if (SkinPrints.TryGetValue(d.Name, out var have))
                return have;
            var bp = PrintOf(SkinPrefix + d.Name + KitSuffix, [new Piece(default, Vector3.Zero, 0, 0, "", d.Name)]);
            SkinPrints[d.Name] = bp;
            return bp;
        }
    }

    /// <summary>The skin whose kit a blueprint name is (<c>Skin bake {key} kit</c>), or null.</summary>
    private static ConstructPartDef? SkinOfPrint(string name) =>
        name.StartsWith(SkinPrefix, StringComparison.Ordinal) && name.EndsWith(KitSuffix, StringComparison.Ordinal)
        && name[SkinPrefix.Length..^KitSuffix.Length] is var key && IsSkinKey(key) && ConstructParts.Find(key) is { } d && IsSkin(d) ? d : null;

    /// <summary>
    /// Server, a bake (<see cref="BakedParts.Bake"/>): the skin a lone part on the bed is handed on as, when the oven's order (<paramref name="want"/>)
    /// or another skin order in its queue is for that very skin (null: not a skin bake). Its paint and finish don't count: a former's skin is
    /// the order's whatever colour it came out.
    /// </summary>
    public static ConstructPartDef? SkinBaked(ConstructPartDef lone, ushort want, OrderList? queue)
    {
        if (!IsSkin(lone))
            return null;
        if (ConstructParts.Get(want) is { } wd && ReferenceEquals(wd, lone))
            return lone;
        if (queue is { Bill: false })
            for (var k = 0; k < queue.Count; k++)
                if (queue.Items[k].Name is { } n && n.Length == SkinPrefix.Length + lone.Name.Length && n.EndsWith(lone.Name, StringComparison.Ordinal) && IsSkinName(n))
                    return lone;
        return null;
    }
}
