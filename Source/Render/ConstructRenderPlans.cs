using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// A part-built body's missing parts (ConstructPlans.cs) drawn as ghosts where each goes: the part's own boxes, washed pale blue and
/// translucent, on its segment as the body is posed, so the player sees what to fit and where. Bodies past <see cref="PlanRange"/> are
/// skipped. Nothing here allocates.
/// </summary>
public static partial class ConstructRender
{
    /// <summary>How far from the eye a part-built body's ghosts are drawn (m, past its radius).</summary>
    public const float PlanRange = 80f;

    public static void DrawPlanGhosts(Renderer gfx, ConstructWorld world, double now)
    {
        var eye = gfx.CameraPosition;
        var pulse = 0.75f + 0.25f * MathF.Sin((float)now * 3f);
        var tint = new Vector3(0.55f, 0.8f, 1f);
        foreach (var c in world.Bodies)
        {
            if (c.Plans is not { Count: > 0 } plans || Vector3.Distance(c.WorldCom, eye) - c.Radius > PlanRange)
                continue;
            var body = Matrix4x4.CreateFromQuaternion(c.Rot) * Matrix4x4.CreateTranslation(c.Pos);
            for (var k = 0; k < plans.Count; k++)
            {
                var pl = plans[k];
                if (pl.Seg > c.JointCount)
                    continue;
                c.SegPose(pl.Seg, out var q, out var t);
                var seg = Matrix4x4.CreateFromQuaternion(q) * Matrix4x4.CreateTranslation(t) * body;
                var def = pl.Def;
                for (var b = 0; b < def.Boxes.Length; b++)
                {
                    ref readonly var box = ref def.Boxes[b];
                    if (box.Hidden || box.Bare || box.MergedOnly)
                        continue;
                    var bc = pl.Pos + Rot24.Apply(pl.Rot, box.Center);
                    gfx.Draw(Matrix4x4.CreateScale(1.01f) * box.Model(pl.Rot, bc) * seg, Vector3.Lerp(box.Color, tint, 0.6f), 0.3f * pulse, mode: 2, shape: box.Shape);
                }
            }
        }
    }
}
