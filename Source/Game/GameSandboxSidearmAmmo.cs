namespace CallOfSlop;

/// <summary>
/// Sidearm rounds from bulk ammo (survival start brief F, 2026-12-05): a hand gun with a counted reserve (the crash start's sidearm,
/// GameCrashStart.cs) that is short of a full magazine at a reload takes carried bulk <c>ammo</c> into its reserve,
/// <see cref="RoundsPerAmmoUnit"/> rounds a unit, as a Building Station's fill stage counts it. The same ammo a Foundry makes from steel,
/// or steel and bronze (production.md "Ammunition"). The client counts the rounds; the server takes the units from the backpack
/// (a byte after <see cref="Msg.Reload"/>'s weapon, protocol 575; the CAct kinds are full). Guns with the Sandbox's endless reserve never ask.
/// </summary>
public sealed partial class Game
{
    /// <summary>Rounds a unit of bulk ammo gives a hand gun's reserve.</summary>
    public const int RoundsPerAmmoUnit = 10;

    /// <summary>Client, as a reload starts: tops a counted reserve up from carried bulk ammo to what fills the magazine. Returns the units taken.</summary>
    private int SidearmTopUp(WeaponState w)
    {
        if (!SandboxOn || w.Reserve < 0 || LocalId == byte.MaxValue || w.Def.IsLauncher)
            return 0;
        var need = w.Def.Mag - w.Ammo - w.Reserve;
        var ammo = RecyclingTable.Current.IdOf("ammo");
        if (need <= 0 || ammo == 0)
            return 0;
        var inv = SandboxInv.Of(LocalId);
        var units = Math.Min(Math.Min((need + RoundsPerAmmoUnit - 1) / RoundsPerAmmoUnit, (int)inv.Materials[ammo]), byte.MaxValue);
        if (units <= 0)
            return 0;
        w.Reserve += units * RoundsPerAmmoUnit;
        if (!IsServer)
            inv.TakeMaterial(ammo, units); // (the server's take arrives with the next inventory; on the host StartReload takes it)
        return units;
    }

    /// <summary>Server: a person's reload took this many units of bulk ammo from their backpack.</summary>
    private void SandboxAmmoTopUp(Player p, int units)
    {
        var ammo = RecyclingTable.Current.IdOf("ammo");
        if (!SandboxOn || ammo == 0 || SandboxInfiniteParts)
            return;
        var got = SandboxInv.Of(p.Id).TakeMaterial(ammo, units);
        Log($"[ammo] {p.Name}'s reload took {got} bulk ammo{(got < units ? $" (asked {units})" : "")}");
    }
}
