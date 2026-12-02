using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The crowd's roar on this PC (docs/sandbox/MASS-HORDE.md, "Audio"; <see cref="CrowdRoar"/>): every frame on a crowd
/// map the crowd's cells (the surface's counts: the host's own, a client's picture) feed the roar director with the
/// listener at the local player's ear. Off crowd maps the director never runs; when the crowd is gone the voices fade.
/// </summary>
public sealed partial class Game
{
    public readonly CrowdRoar Roar = new();

    private bool _roarWas;

    /// <summary>Client and host, each frame (from <see cref="UpdateZombiesFrame"/>).</summary>
    private void CrowdRoarFrame(float dt)
    {
        var on = (Mode == GameMode.Zombies || SandboxOn) && ZRules.Crowd.Roar && CrowdSurfaceBind(); // (the Sandbox's crowds too: a nest's horde is heard before it is seen, WILDS.md "Signs and loot")
        if (!on)
        {
            if (_roarWas)
                Roar.Clear(Audio);
            _roarWas = false;
            return;
        }
        _roarWas = true;
        Roar.Full = ZRules.Crowd.RoarFull;
        var ear = Local is { } me ? me.Eye : Audio.ListenerPosition;
        var frame = IsServer && CrowdOn && Crowd.Ready ? Crowd.Frame : CrowdSeen.Frame; // (a round world's window: its cells are in its tangent frame)
        Roar.Frame(Audio, CrowdGround, frame.ToLocal(ear), dt, frame);
    }

    /// <summary>Self-test: one frame of the roar director with the ear at <paramref name="ear"/>.</summary>
    public void SelfTestCrowdRoarFrame(Vector3 ear, float dt)
    {
        if (!CrowdSurfaceBind())
            return;
        Roar.Frame(Audio, CrowdGround, ear, dt);
    }
}
