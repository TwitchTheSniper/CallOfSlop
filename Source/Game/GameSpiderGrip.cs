using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// What a Spider's wearer hears and reads of its feet (ConstructRideCling.cs): torn off a face by a pull past its grip, the magnets let go
/// with a clank and the HUD says why; drawn back onto a face, they bite again with a smaller one. Local, every frame, nothing sent: the
/// torn bit is the wearer's own state (predicted, and in its snapshot).
/// </summary>
public sealed partial class Game
{
    private bool _spiderTorn;

    private void SpiderGripFrame(Player me)
    {
        if (!ShellFrames.Clings(me.ShellFrame) || me.Sim.RideBody == 0)
        {
            _spiderTorn = false;
            return;
        }
        var torn = (me.Sim.Cling & ConstructRide.ClingTorn) != 0;
        if (torn == _spiderTorn)
            return;
        _spiderTorn = torn;
        var at = me.RenderPosition;
        if (torn)
        {
            Audio.Effect3DPitched(Sfx.DockRelease, at, 0.7f, 1.9f);
            var legs = ConstructRide.LegsLost(me.Sim);
            SandboxSay(legs > 0 ? $"TORN OFF: the pull is past your feet's grip ({legs} leg{(legs == 1 ? "" : "s")} lost: 15% less each)" : "TORN OFF: the pull is past your feet's grip (steel 4 g, stone 1.5 g, glass 0.4 g)", 4);
        }
        else
            Audio.Effect3DPitched(Sfx.DockClamp, at, 0.5f, 2.2f);
    }
}
