namespace CallOfSlop;

/// <summary>
/// The character's flashlight (Karl, 2026-12-02): on its key (L by default) in Sandbox. In Survival it is the Cap Lamp's (Sean 2026-12-02,
/// mining brief K2: no free light): it lights only while a Cap Lamp is in the backpack (the server sends no beam otherwise), a weaker, wider
/// beam; Creative keeps the flashlight. The local player's state is
/// <see cref="FlashlightOn"/>, sent to the server as <see cref="CActKind.Flashlight"/>; the server keeps it on the player
/// (<see cref="Player.Flashlight"/>) and every snapshot's fast entry carries it, so others see the beam. The beam itself is
/// a spot light of the frame's dynamic lights (Program.Lighting.cs, <c>AddFlashlights</c>).
/// </summary>
public sealed partial class Game
{
    public bool FlashlightOn { get; private set; }

    /// <summary>
    /// Does the local character wear a light now? In Creative always (the flashlight); in Survival only with a Cap Lamp in the backpack
    /// (Sean 2026-12-02, mining brief K2: no free light under ground; <see cref="PilotGear.CapLamp"/>, worked out with the rest of the gear).
    /// </summary>
    public bool WearsLamp => Local is { } me && (me.Sim.Gear & PilotGear.CapLamp) != 0;

    /// <summary>Is the light a player wears the Cap Lamp's weaker, wider beam (Survival) rather than the flashlight (Creative)?</summary>
    public bool CapLampBeam => !SandboxInfiniteParts;

    /// <summary>The flashlight's key: flips it, tells the server and says so. In Survival it needs a Cap Lamp carried.</summary>
    public void FlashlightToggle()
    {
        if (!FlashlightOn && !WearsLamp)
        {
            SandboxSay("No Cap Lamp: press one on a Housing die and carry it", 2.5f);
            return;
        }
        FlashlightOn = !FlashlightOn;
        SandboxSay(CapLampBeam ? FlashlightOn ? "Cap Lamp ON" : "Cap Lamp OFF" : FlashlightOn ? "Flashlight ON" : "Flashlight OFF", 1.5f);
        SandboxSendFlashlight(FlashlightOn);
    }

    private void SandboxSendFlashlight(bool on)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Flashlight).U8((byte)(on ? 1 : 0));
        SandboxSendBuilt(w);
    }
}
