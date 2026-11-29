using System.Numerics;

namespace CallOfSlop;

/// <summary>
/// The immediate-mode drawing of another player's box body (torso and head from <see cref="BodyModel"/>), gun and arms.
/// The game now draws players through the scene graph (<see cref="PlayerRig"/>); this stays as the reference the
/// self-test compares the scene graph with, and as the fallback when the scene graph is switched off.
/// </summary>
public static class PlayerRender
{
    /// <summary>
    /// A player's body frame (feet at the origin, -Z = facing) in the world: turned by the render yaw (on a planet, standing
    /// on its curve), or seated (Sandbox) in the seat's frame, tilting and turning with the construct.
    /// </summary>
    public static Matrix4x4 BodyFrame(Player p)
    {
        if (p.RenderSeat != SeatKind.None)
            return Matrix4x4.CreateFromQuaternion(p.RenderSeatRot) * Matrix4x4.CreateTranslation(p.RenderPosition);
        if (p.RenderLadder && p.Alive)
            return LadderAnim.BodyFrame(p); // (on a ladder: facing it)
        if (p.RenderRide)
            return Matrix4x4.CreateRotationY(-p.RenderRideYaw) * Matrix4x4.CreateFromQuaternion(p.RenderRideRot) * Matrix4x4.CreateTranslation(p.RenderPosition); // (contraption space: standing in the construct)
        var rot = Matrix4x4.CreateRotationY(-p.RenderYaw);
        var at = Matrix4x4.CreateTranslation(p.RenderPosition);
        return GravityFrames.Curved ? rot * GravityFrames.Basis(p.RenderPosition) * at : rot * at; // a planet: standing on its curve
    }

    /// <summary>Draws <paramref name="p"/> at its render pose. <paramref name="time"/> is the game clock (Glfw.Time).</summary>
    public static void DrawImmediate(Renderer g, Player p, double time)
    {
        var rot = Matrix4x4.CreateRotationY(-p.RenderYaw);
        if (GravityFrames.Curved)
            rot *= GravityFrames.Basis(p.RenderPosition); // a planet: standing on its curve
        if (p.RenderSeat != SeatKind.None && p.Alive)
            rot = Matrix4x4.CreateFromQuaternion(p.RenderSeatRot); // seated: in the seat's frame
        else if (p.RenderRide && p.Alive)
            rot = Matrix4x4.CreateRotationY(-p.RenderRideYaw) * Matrix4x4.CreateFromQuaternion(p.RenderRideRot); // contraption space: standing in the construct
        if (p.RenderLadder && p.Alive && p.RenderSeat == SeatKind.None)
            rot = LadderAnim.BodyRot(p); // on a ladder: facing it (LadderAnim.cs)
        var at = Matrix4x4.CreateTranslation(p.RenderPosition);
        var color = p.Color;
        var hat = HatRender.HatFor(p); // a uniform's cap (HatRender.cs)

        if (!p.Alive)
        {
            if (Ragdolls.OwnsBody(p.Id))
                return; // the body is a ragdoll (Source/Render/Ragdolls.cs), drawn with the debris
            g.Draw(Matrix4x4.CreateScale(0.8f, 0.25f, 1.8f) * Matrix4x4.CreateTranslation(0, 0.125f, 0) * rot * at, color * 0.4f);
            if (hat != null)
                HatRender.Draw(g, hat, HatRender.OnGround(hat) * rot * at);
            return;
        }

        var body = rot * at;
        var legs = LegAnimator.Animate(p, time);
        var up = legs.Upper * body; // torso, head, gun and arms ride on the hips (Source/Render/LegAnimator.cs)
        // Torso and head (Source/Render/BodyModel.cs), in the old torso and head boxes: prone lies flat along the facing,
        // body behind, head and gun out front.
        var stance = BodyModel.StanceIndex(p.RenderStance);
        var s = BodyModel.Stances[stance];
        BodyBloodRender.PlacePlayer(p, legs, body, stance); // blood marks by health (Source/Render/BodyBloodRender.cs)
        BodyBloodRender.Bind(g);
        BodyModel.DrawImmediate(g, p, stance, up, hat != null);
        if (hat != null)
            HatRender.Draw(g, hat, HatRender.OnHead(hat, s.HeadSize, p, time) * BodyModel.TalkHead(stance, p.Id) * up);
        DrawLegs(g, legs, body, BodyModel.LegsFor(p));
        var (gunAt, barY) = stance switch
        {
            2 => (new Vector3(0.25f, 0.3f, -0.9f), 0.9f),
            1 => (new Vector3(0.3f, 0.82f, -0.3f), 1.45f),
            _ => (new Vector3(0.3f, 1.3f, -0.25f), 2.05f),
        };
        gunAt.X += ThirdPersonArms.ShellSpread(p); // (as PlayerRig)
        var gunPose = (p.RenderSeat != SeatKind.None ? ThirdPersonArms.SeatedGun(p) : Matrix4x4.CreateScale(1.3f) * Matrix4x4.CreateRotationX(p.RenderPitch) * Matrix4x4.CreateTranslation(gunAt)) * up;
        if (BackpackRender.Wears(p, out var pack))
        {
            var po = new ToolGfxOut(g);
            BackpackRender.Emit(ref po, pack!, BackpackRender.OnBack(p) * up); // Sandbox: the backpack and what it holds (before the gun and arms, as the rig orders it)
        }
        if (EvaRender.Wears(p))
        {
            var eo = new ToolGfxOut(g);
            EvaRender.Emit(ref eo, EvaRender.OnBack(p) * up, p.Sim.Canopy == PilotGear.Burning, time, EvaRender.Strapped(p)); // Sandbox: a spacewalker's MMU on the suit's back
        }
        else if (p.Sim.Canopy != 0 && p.RenderSeat == SeatKind.None)
        {
            var co = new ToolGfxOut(g);
            CanopyRender.Emit(ref co, p.Sim.Canopy, up); // Sandbox: a pilot's gear in the air
        }
        if (p.RenderLadder && p.RenderSeat == SeatKind.None)
        {
            // On a ladder: both hands on its rungs, nothing in them (LadderAnim.cs).
            LadderAnim.Hands(p, LadderAnim.Weight(p), body, out var rh, out var lh);
            ThirdPersonArms.PoseHands(p, rh, lh, up);
            ThirdPersonArms.Draw(g);
        }
        else if (p.RenderHandsUp && p.RenderSeat == SeatKind.None)
        {
            // Surrendered (Sandbox crew, GameCrewHandsUp.cs): no gun, both hands up over the head, shaking.
            HandsUp(p, up, time, out var rh, out var lh);
            ThirdPersonArms.PoseHands(p, rh, lh, up);
            ThirdPersonArms.Draw(g);
        }
        else if (p.RenderSeat == SeatKind.Driver)
        {
            // Both hands on the steering wheel, no gun (Sandbox).
            ThirdPersonArms.Animate(p, p.WeaponDef, gunPose, up, time);
            ThirdPersonArms.WheelHands(p, up);
            ThirdPersonArms.Draw(g);
        }
        else
            DrawArmed(g, p, gunPose, up, time);

        var frac = Math.Clamp(p.Health / (float)World.MaxHealth, 0f, 1f);
        g.Draw(Matrix4x4.CreateScale(0.8f * frac, 0.06f, 0.06f) * Matrix4x4.CreateTranslation(0, barY, 0) * rot * at,
            Vector3.Lerp(new Vector3(1, 0.1f, 0.1f), new Vector3(0.2f, 1, 0.2f), frac), 1f, mode: 2);
        BodyBloodRender.Unbind(g);
    }

    /// <summary>
    /// The APPEARANCE screen's model (Program.Appearance.cs): <paramref name="p"/> standing at the origin turned by its
    /// render yaw, drawn exactly like another player (the same torso, head, headwear, legs, hat, gun and arms) but with every
    /// detail part, no blood, no health bar and no foot IK against the world behind the menu.
    /// </summary>
    public static void DrawPreview(Renderer g, Player p, double time)
    {
        var viewer = LegAnimator.Viewer;
        LegAnimator.Viewer = new Vector3(1e7f); // far away: no foot rays into whatever map is behind the menu
        var hands = ToolRender.Hands;
        ToolRender.Hands = null; // (the menu's model holds its gun, whatever a Sandbox match left in the hands)
        try
        {
            var body = Matrix4x4.CreateRotationY(-p.RenderYaw) * Matrix4x4.CreateTranslation(p.RenderPosition);
            var legs = LegAnimator.Animate(p, time);
            var up = legs.Upper * body;
            var s = BodyModel.Stances[0];
            var hat = HatRender.HatFor(p);
            BodyBloodRender.Reset();
            BodyModel.DrawImmediate(g, p, 0, up, hat != null, detail: true);
            if (hat != null)
                HatRender.Draw(g, hat, HatRender.OnHead(hat, s.HeadSize, p, time) * BodyModel.TalkHead(0, p.Id) * up);
            DrawLegs(g, legs, body, BodyModel.LegsFor(p));
            var gunPose = Matrix4x4.CreateScale(1.3f) * Matrix4x4.CreateRotationX(p.RenderPitch) * Matrix4x4.CreateTranslation(0.3f, 1.3f, -0.25f) * up;
            DrawArmed(g, p, gunPose, up, time);
        }
        finally
        {
            LegAnimator.Viewer = viewer;
            ToolRender.Hands = hands;
        }
    }

    /// <summary>A crew member's face picture (CrewPortraits.cs): the torso, head and headwear standing still, no legs, nothing in the hands.</summary>
    public static void DrawBust(Renderer g, Player p, double time)
    {
        var viewer = LegAnimator.Viewer;
        LegAnimator.Viewer = new Vector3(1e7f);
        LegAnimator.Borrow(p.Id); // (the sitter's id may be a real player's in the match: their gait is left as it was)
        try
        {
            var body = Matrix4x4.CreateRotationY(-p.RenderYaw) * Matrix4x4.CreateTranslation(p.RenderPosition);
            var up = LegAnimator.Animate(p, time).Upper * body;
            var hat = HatRender.HatFor(p);
            BodyBloodRender.Reset();
            BodyModel.DrawImmediate(g, p, 0, up, hat != null, detail: true);
            if (hat != null)
                HatRender.Draw(g, hat, HatRender.OnHead(hat, BodyModel.Stances[0].HeadSize, p, time) * BodyModel.TalkHead(0, p.Id) * up);
        }
        finally
        {
            LegAnimator.GiveBack(p.Id);
            LegAnimator.Viewer = viewer;
        }
    }

    /// <summary>The legs posed by <see cref="LegAnimator.Animate"/>: pelvis, then per leg thigh, knee pad, shin, boot, sole (the rig's order).</summary>
    public static void DrawLegs(Renderer g, LegPose legs, in Matrix4x4 body, in LegColors c)
    {
        var pelvis = legs.PelvisLocal * body;
        var pp = LegAnimator.PelvisPart;
        g.Draw(Matrix4x4.CreateScale(pp.Size) * Matrix4x4.CreateTranslation(pp.Center) * pelvis, c.Of(pp.Paint));
        var parts = LegAnimator.LegParts;
        for (var i = 0; i < 2; i++)
        {
            var thigh = legs.ThighLocal[i] * pelvis;
            var shin = legs.ShinLocal[i] * thigh;
            var foot = legs.FootLocal[i] * shin;
            foreach (var part in parts)
            {
                var bone = part.Bone switch { 1 => thigh, 2 => shin, _ => foot };
                g.Draw(Matrix4x4.CreateScale(part.Size) * Matrix4x4.CreateTranslation(part.Center) * bone, c.Of(part.Paint));
            }
        }
    }

    /// <summary>
    /// A surrendered body's hands (<see cref="Player.RenderHandsUp"/>): palms out, a little over and either side of the head, each
    /// trembling on its own (a fast shake, out of step between the hands and between people).
    /// </summary>
    public static void HandsUp(Player p, in Matrix4x4 up, double time, out HandTarget right, out HandTarget left)
    {
        var rot = ThirdPersonArms.RotationOf(up);
        var t = (float)(time % 1000.0) * 23f + p.Id * 1.7f;
        right = left = default;
        for (var i = 0; i < 2; i++)
        {
            var side = i == 0 ? 1f : -1f;
            var k = t + i * 2.3f;
            var shake = new Vector3(0.022f * MathF.Sin(k), 0.018f * MathF.Sin(k * 1.37f + 0.9f), 0.012f * MathF.Sin(k * 0.71f + 2f));
            var at = Vector3.Transform(new Vector3(side * 0.3f, 1.98f, -0.06f) + shake, up);
            var palm = Quaternion.Concatenate(Quaternion.CreateFromAxisAngle(Vector3.UnitX, -MathF.PI / 2 + 0.25f * MathF.Sin(k * 0.5f)), rot); // (fingers up, palm out)
            var h = new HandTarget(at, palm, HandShape.Flat);
            if (i == 0)
                right = h;
            else
                left = h;
        }
    }

    /// <summary>Another player's gun with arms holding it (Source/Render/ThirdPersonArms.cs).</summary>
    private static void DrawArmed(Renderer g, Player p, in Matrix4x4 gunPose, in Matrix4x4 body, double time)
    {
        var tool = new ToolFrame();
        if (ToolRender.ThirdPerson(p, gunPose, body, time, ref tool))
        {
            // A Sandbox tool (or a carried part) in their hands instead of the gun (Source/Render/ToolRender.cs).
            var o = new ToolGfxOut(g);
            ToolRender.Emit(ref o, tool);
            ThirdPersonArms.Draw(g);
            return;
        }
        var def = p.WeaponDef;
        var shot = ThirdPersonArms.ShotFlash; // the muzzles of their last shot flash (Source/Game/GameMuzzle.cs)
        GunModel.FlashBarrels = shot != 0 ? shot : GunModel.AllBarrels;
        GunModel.Draw(g, def, ThirdPersonArms.Animate(p, def, gunPose, body, time), shot != 0, (float)time);
        GunModel.FlashBarrels = GunModel.AllBarrels;
        ThirdPersonArms.Draw(g);
    }
}
