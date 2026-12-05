using System.Numerics;
using CallOfSlop.Space;

namespace CallOfSlop;

/// <summary>
/// The crash start's rules (Sean, 2026-12-05, the Tangle crash: docs/story/STARTS.md "A crash start"; an opening with
/// <c>"crashAt"</c>, GameSiteStart.cs builds the site and the wreck): people wake at the crash site, far from the site; in
/// Survival they carry the sidearm alone with <c>"sidearmMags"</c> spare magazines and a Cap Lamp in the backpack; a death
/// before they have a bunk to wake in brings them back to the wreck, the sidearm and its magazines full again; and a new
/// world's clock is set so the sun goes down <c>"sunsetIn"</c> minutes after the start. Server, apart from the slots
/// (<see cref="CarriedReserves"/>), which each client works out from its <see cref="Msg.Fate"/>.
/// </summary>
public sealed partial class Game
{
    private bool _opClockDue; // a fresh crash world: the clock is set once the map's space is up (OpeningClock)
    private readonly bool[] _opGearDue = new bool[256]; // killed on the opening's card: the start's gear comes with their next spawn

    /// <summary>The world plays a crash start: people wake at the crash site and come back to it.</summary>
    private bool OpeningCrashOn => _opOn && _opShip == 0 && OpScript is { Problem.Length: 0, CrashAt.Set: true };

    /// <summary>Server: survival people carry the start's sidearm alone, with this many spare magazines (-1: the usual guns, endless).</summary>
    private int OpeningSidearmMags => SandboxOn && !SandboxInfiniteParts && _opOn && OpScript is { Problem.Length: 0, SidearmOnly: true } s ? s.SidearmMags : -1;

    /// <summary>
    /// Server: a person's guns as the start says: the sidearm in both slots (no rifle; one gun, one magazine on the client,
    /// <see cref="SyncLocalSlots"/>). Now and for every spawn after.
    /// </summary>
    private void OpeningArm(Player p)
    {
        if (p.Bot != null || OpeningSidearmMags < 0 || p.BuiltPrimary != null || p.BuiltSecondary != null)
            return; // (a gun built at a Gun Workbench is theirs: it stays through a death, KeepBuiltGuns)
        var side = Weapons.DefaultSecondary;
        p.WantPrimary = p.WantSecondary = side.Id;
        p.WantPrimaryKit = p.WantSecondaryKit = Attachments.DefaultKit(side);
        if (p.Primary == side.Id && p.Secondary == side.Id)
            return;
        p.Primary = p.Secondary = p.Weapon = side.Id;
        p.PrimaryKit = p.SecondaryKit = p.WantPrimaryKit;
        p.BuiltPrimary = p.BuiltSecondary = null;
    }

    /// <summary>Server, as a person wakes from the opening for the first time: the start's Cap Lamp into their backpack (Survival).</summary>
    private void OpeningGear(Player p)
    {
        if (p.Bot != null || SandboxInfiniteParts || !_opOn || OpScript is not { Problem.Length: 0, CapLamp: true })
            return;
        if (!p.Alive)
        {
            _opGearDue[p.Id] = true; // (killed lying there: given as they come back, OpeningGearDue)
            return;
        }
        _opGearDue[p.Id] = false;
        if (ConstructParts.Find("Cap Lamp") is not { } lamp)
        {
            Log("[opening] no Cap Lamp part: none given");
            return;
        }
        if (SandboxHands.PackHolds(p.Id, (ushort)lamp.Id))
            return;
        var went = SandboxHands.PackGive(Constructs, p.Id, lamp, p.Eye);
        Log($"[opening] {p.Name}: a Cap Lamp ({went})");
    }

    /// <summary>Server, a spawn: the start's gear owed to someone killed on the opening's card.</summary>
    private void OpeningGearDue(Player p)
    {
        if (_opGearDue[p.Id])
            OpeningGear(p);
    }

    /// <summary>
    /// Server, a respawn with no bunk to wake in (GameSandboxDeath.cs): at the crash site with the others' wake spot, as on
    /// the first day. False: this world has no crash start.
    /// </summary>
    private bool OpeningCrashRespawn(Player p)
    {
        if (!OpeningCrashOn)
            return false;
        OpeningToWake(p);
        Log($"[opening] {p.Name}: back at the crash site");
        return true;
    }

    /// <summary>A spot within <paramref name="radius"/> m round a ground point on a planetoid, on the ground and a little over it.</summary>
    private Vector3 OpeningScatter(Vector3 at, float radius)
    {
        var up = GravityFrames.UpAt(at);
        var t1 = Vector3.Normalize(Vector3.Cross(up, MathF.Abs(up.X) < 0.9f ? Vector3.UnitX : Vector3.UnitZ));
        var t2 = Vector3.Cross(up, t1);
        var a = SbRand() * MathF.Tau;
        var r = MathF.Sqrt(SbRand()) * radius;
        var g = ConstructWorld.Ground(World.Query, at + (t1 * MathF.Cos(a) + t2 * MathF.Sin(a)) * r + up * 2f);
        return (g - at).LengthSquared() < 9f ? g + up * 0.5f : at + up * 0.5f; // (not down a hole or up a trunk)
    }

    /// <summary>
    /// Server, the first ticks of a fresh crash world (once its space is up): the clock moved on, under one turn of the
    /// planet, to where the sun sets <c>"sunsetIn"</c> minutes later at the wake spot. Polar day or night: left as it is.
    /// </summary>
    private void OpeningClock()
    {
        if (Space is not { Flight: { } f } sp || !ReferenceEquals(_spaceMap, World.Map))
            return; // (the next tick)
        _opClockDue = false;
        var period = sp.Bubble.BodyInfo.RotationPeriod;
        if (!(period > 0))
        {
            Log("[opening] the clock: this world doesn't turn; left as it is");
            return;
        }
        var lead = (long)(OpScript.SunsetIn * 60 * SpaceTime.NsPerSecond);
        var now = f.Clock.Now;
        const int steps = 720;
        var step = (long)(period * SpaceTime.NsPerSecond / steps);
        var at = _opWake;
        var prev = sp.Bubble.SunElevation(new SpaceTime(now.Ns + lead), at);
        for (var k = 1; k <= steps; k++)
        {
            var s = new SpaceTime(now.Ns + lead + k * step);
            var e = sp.Bubble.SunElevation(s, at);
            if (prev >= 0 && e < 0)
            {
                long lo = s.Ns - step, hi = s.Ns; // (the setting to a second)
                while (hi - lo > SpaceTime.NsPerSecond)
                {
                    var mid = lo + (hi - lo) / 2;
                    if (sp.Bubble.SunElevation(new SpaceTime(mid), at) >= 0)
                        lo = mid;
                    else
                        hi = mid;
                }
                var start = new SpaceTime(lo - lead);
                f.Clock.Set(start);
                Log($"[opening] the clock: {(start.Ns - now.Ns) / (double)SpaceTime.NsPerSecond / 3600:0.00} h on, the sun {sp.Bubble.SunElevation(start, at):0.0} deg up at the wake spot, setting in {OpScript.SunsetIn:0} min (a day {period / 3600:0.00} h)");
                return;
            }
            prev = e;
        }
        Log("[opening] the clock: the sun doesn't set at the wake spot within a turn; left as it is");
    }

    /// <summary>
    /// Client: the spare rounds the local slots carry under the world's rule (the Fate's magazines): the sidearm's spares when
    /// the start limits them, else endless as the Sandbox has always been. From <see cref="SyncLocalSlots"/> and as the rule arrives.
    /// </summary>
    private void CarriedReserves()
    {
        if (!SandboxOn || SandboxCarriedMags < 0)
            return;
        var side = Weapons.DefaultSecondary.Id;
        foreach (var s in Slots)
            if (s.Def.Id == side && !s.Def.IsLauncher)
                s.Reserve = s.Def.Mag * SandboxCarriedMags; // (the start's sidearm only: a built gun keeps the Sandbox's endless reserve)
    }

    /// <summary>Client: spare magazines the local person carries under the start's rule (-1: endless).</summary>
    public int SandboxCarriedMags { get; private set; } = -1;
}
