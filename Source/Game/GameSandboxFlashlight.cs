namespace CallOfSlop;

/// <summary>
/// The character's flashlight (Karl, 2026-12-02): on its key (L by default) in Sandbox. The local player's state is
/// <see cref="FlashlightOn"/>, sent to the server as <see cref="CActKind.Flashlight"/>; the server keeps it on the player
/// (<see cref="Player.Flashlight"/>) and every snapshot's fast entry carries it, so others see the beam. The beam itself is
/// a spot light of the frame's dynamic lights (Program.Lighting.cs, <c>AddFlashlights</c>).
/// </summary>
public sealed partial class Game
{
    public bool FlashlightOn { get; private set; }

    /// <summary>The flashlight's key: flips it, tells the server and says so.</summary>
    public void FlashlightToggle()
    {
        FlashlightOn = !FlashlightOn;
        SandboxSay(FlashlightOn ? "Flashlight ON" : "Flashlight OFF", 1.5f);
        SandboxSendFlashlight(FlashlightOn);
    }

    private void SandboxSendFlashlight(bool on)
    {
        var w = SbW;
        w.Begin(Msg.CAct).U8((byte)CActKind.Flashlight).U8((byte)(on ? 1 : 0));
        SandboxSendBuilt(w);
    }
}
