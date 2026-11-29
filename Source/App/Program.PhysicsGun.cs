using System.Numerics;
using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The physics gun on this PC (docs/sandbox/CONSTRUCTS.md, "The physics gun"; the rules are ConstructGrab.cs and
/// GameSandboxPhysGun.cs): hold Fire on a construct, wreck or loose part to grab it (the beam keeps its offset and the
/// spring pulls it after the aim), the mouse wheel pulls it in or pushes it out, hold Interact (F) and move the mouse to
/// turn it (Sprint, Shift, snaps to 45 degree steps), Aim freezes it and lets go, letting go of Fire drops it, and two
/// presses of Reload within 0.35 s unfreeze everything you froze (the host with Sprint held: everything). The beams of
/// every player holding something, and the frozen snowflake on look-at.
/// </summary>
public static partial class Program
{
    private static float _pgDist; // the held thing's distance (the wheel changes it)
    private static Quaternion _pgRel = Quaternion.Identity; // ...and its turn relative to the look's yaw
    private static float _pgAccYaw, _pgAccPitch; // snapping: mouse movement not yet a whole step
    private static bool _pgSnapLock; // Shift held after a snapped turn: the piece keeps its WORLD turn (or the reference construct's) while the view turns
    private static Quaternion _pgSnapWorld = Quaternion.Identity;
    private static Quaternion _pgSnapFrame = Quaternion.Identity;
    private static Construct? _pgSnapRef;
    private static double _pgScroll;
    private static double _pgReloadAt = -10;
    private static double _pgRefusedUntil;
    private static Vector3 _pgRefusedAt;
    private static long _pgLookKey = -1;
    private static string _pgLookText = "";
    private static readonly List<Construct> _pgNear = new(32);

    /// <summary>The turn the held piece's relative turn is kept in (ConstructGrab.LookQ): the look's yaw in the gravity frame where it is measured (Game.LookFrame, the feet), or a rider's in their deck's frame.</summary>
    private static Quaternion PhysGunLookQ(Game g, float yaw) => ConstructGrab.LookQ(g.SandboxHands.Hand(g.LocalId), g.LookFrame, yaw);

    private static Quaternion _pgTangent = Quaternion.Identity, _pgLookWas = Quaternion.Identity;
    private static bool _pgTangentHave;

    /// <summary>
    /// Every frame while holding: the gravity frame the held piece's turn is kept in jumps when the frame does (gravity
    /// flipped, a Gravity Generator's field entered or left): the turn relative to the look is re-based by that jump, so the
    /// piece keeps its turn in the world and only the player's own look turns it. Walking round a planet moves the frame a
    /// little each frame and is followed as before. A rider's look is kept in their deck's frame (nothing to re-base).
    /// </summary>
    private static void PhysGunFrameKeep(Game g)
    {
        var lookQ = PhysGunLookQ(g, g.LookYaw);
        var tangent = g.SandboxHands.Hand(g.LocalId).RideBody != 0 ? Quaternion.Identity : ConstructGrab.TangentQ(g.LookFrame);
        if (_pgTangentHave && MathF.Abs(Quaternion.Dot(tangent, _pgTangent)) < MathF.Cos(FrameJumpDeg * MathF.PI / 360f))
            _pgRel = Quaternion.Normalize(Quaternion.Conjugate(lookQ) * _pgLookWas * _pgRel); // (the world turn it had a frame ago, in the new frame)
        (_pgTangent, _pgLookWas, _pgTangentHave) = (tangent, lookQ, true);
    }

    /// <summary>A change of the gravity frame larger than this in one frame (degrees) is a jump, not a walk round a world.</summary>
    private const float FrameJumpDeg = 3f;

    /// <summary>Radians the held thing turns per pixel of mouse movement.</summary>
    private const float PhysGunTurnPerPixel = 0.006f;

    private static bool PhysGunHolding()
    {
        return _game is { SandboxOn: true } gg && gg.Local is { Alive: true } me && gg.SandboxHands.Hand(me.Id) is { Tool: ConstructTool.PhysicsGun, GrabBody: not 0 } && _mouseCaptured && !MenusOpen;
    }

    /// <summary>Before the mouse look: with something held and Interact down, the mouse turns it instead of the view (returns true then).</summary>
    private static bool PhysGunMouse(double2 delta)
    {
        if (!PhysGunHolding() || !Down(GameAction.Interact))
            return false;
        var dyaw = (float)delta.X * PhysGunTurnPerPixel;
        var dpitch = (float)delta.Y * PhysGunTurnPerPixel;
        if (!float.IsFinite(dyaw + dpitch))
            return true;
        if (Down(GameAction.Sprint) && _game is { } g)
            PhysGunSnapTurn(g, dyaw, dpitch);
        else
            _pgRel = ConstructGrab.Turn(_pgRel, dyaw, dpitch);
        return true;
    }

    /// <summary>
    /// Shift + F + mouse (pw01): the piece's WORLD turn (the look's yaw times its turn relative to it) snaps to 45 degree
    /// steps about the world's axes (the player's gravity frame: PhysGunSnapSetup), and a whole step of mouse movement
    /// turns it one step about the frame's up (left/right) or the frame's horizontal axis nearest the look's right (up/down).
    /// </summary>
    private static void PhysGunSnapTurn(Game g, float dyaw, float dpitch)
    {
        var yaw = g.LookYaw;
        PhysGunSnapSetup(g);
        if (!_pgSnapLock)
        {
            _pgSnapLock = true;
            _pgSnapWorld = ConstructGrab.SnapIn(_pgSnapFrame, PhysGunLookQ(g, yaw) * _pgRel);
            _pgAccYaw = _pgAccPitch = 0;
        }
        _pgAccYaw += dyaw;
        _pgAccPitch += dpitch;
        const float step = ConstructGrab.SnapStep;
        var right = ConstructGrab.RightOf(PhysGunLookQ(g, yaw));
        for (var k = 0; k < 8 && MathF.Abs(_pgAccYaw) >= step; k++)
        {
            var s = MathF.Sign(_pgAccYaw) * step;
            _pgSnapWorld = ConstructGrab.TurnSnapped(_pgSnapWorld, _pgSnapFrame, s, 0, right);
            _pgAccYaw -= s;
        }
        for (var k = 0; k < 8 && MathF.Abs(_pgAccPitch) >= step; k++)
        {
            var s = MathF.Sign(_pgAccPitch) * step;
            _pgSnapWorld = ConstructGrab.TurnSnapped(_pgSnapWorld, _pgSnapFrame, 0, s, right);
            _pgAccPitch -= s;
        }
        _pgRel = ConstructGrab.RelOf(PhysGunLookQ(g, yaw), _pgSnapWorld);
    }

    /// <summary>
    /// The frame to snap in (user, 2026-11-10: the world by default, so two pieces snapped apart line up with each other).
    /// "The world" is the player's current gravity frame: the construct they ride (its deck is their floor), else a gravity
    /// generator's or the planet's up where the piece is, else the map's own axes. A construct within 2 m is used only with
    /// <see cref="ConstructGrab.SnapToNearby"/> on. The hint line says which.
    /// </summary>
    private static void PhysGunSnapSetup(Game g)
    {
        var hand = g.SandboxHands.Hand(g.LocalId);
        var held = hand.GrabBody;
        var c = held != 0 ? g.Constructs.Get(held) : null;
        var ride = hand.RideBody != 0 ? g.Constructs.Get(hand.RideBody) : null;
        var reference = ride ?? (c != null && ConstructGrab.SnapToNearby ? ConstructGrab.SnapReference(g.Constructs, c) : null);
        if (_pgSnapLock && reference != _pgSnapRef)
            reference = _pgSnapRef; // (the frame stays what it was while the lock holds, so the turn doesn't jump)
        var fresh = reference != _pgSnapRef || g.SandboxSnapLabel == null;
        if (fresh)
        {
            _pgSnapRef = reference;
            g.SandboxSnapLabel = reference == null ? "snap: world" : reference == ride ? "snap: deck" : $"snap: construct {reference.Id}";
        }
        if (reference != null)
            _pgSnapFrame = reference.Rot; // (a ridden or nearby construct turns: its axes are followed)
        else if (fresh || !_pgSnapLock)
            _pgSnapFrame = ConstructGrab.GravityFrame(c?.WorldCom ?? (g.Players.TryGetValue(g.LocalId, out var me) ? me.Position : Vector3.Zero));
    }

    /// <summary>Every frame while holding: Shift still down after a snapped turn keeps the piece's world turn as the view turns.</summary>
    private static void PhysGunSnapHold(Game g)
    {
        if (_pgSnapLock && Down(GameAction.Sprint))
        {
            _pgRel = ConstructGrab.RelOf(PhysGunLookQ(g, g.LookYaw), _pgSnapWorld);
            return;
        }
        PhysGunSnapEnd(g);
    }

    private static void PhysGunSnapEnd(Game g)
    {
        _pgSnapLock = false;
        _pgSnapRef = null;
        g.SandboxSnapLabel = null;
    }

    /// <summary>The mouse wheel: true when the physics gun holds something (the wheel is its distance, not the weapon swap).</summary>
    private static bool PhysGunScroll(double y)
    {
        if (!PhysGunHolding())
            return false;
        _pgScroll += y;
        return true;
    }

    /// <summary>Another tool is out: nothing of the physics gun's lingers.</summary>
    private static void PhysGunIdle()
    {
        _pgScroll = 0;
        _pgReloadAt = -10;
        _pgSnapLock = false;
        _pgSnapRef = null;
        if (_game != null)
            _game.SandboxSnapLabel = null;
    }


    private static long _pgStoredKey;
    private static string _pgStoredText = "";

    /// <summary>
    /// The physics gun on a piece a Piece Rack holds or a conveyor carries (they aren't bodies: the look ray finds them): the
    /// look line, and the beam's click asks the server to take it off and hand it to the beam (ConstructEditsRack.cs). True when it took the frame.
    /// </summary>
    private static bool PhysGunStoredPiece(Game g, Player me, in SandboxHand h, Vector3 eye, Vector3 dir, float reach, float range)
    {
        if (!g.Constructs.Raycast(eye, dir, reach, out var hit, look: true) || hit.RackPlus1 == 0 && hit.RiderPlus1 == 0)
            return false;
        var c = hit.Body;
        ConstructPartDef? piece = null;
        if (hit.RiderPlus1 > 0 && hit.RiderPlus1 <= c.ConveyedCount)
            piece = ConstructParts.Get(c.Conveyed[hit.RiderPlus1 - 1].Def);
        else if (g.Constructs.StoreOf(c, ConstructPads.Owner(c, hit.Part)) is { } st && hit.RackPlus1 <= st.SlabN)
            piece = ConstructParts.Get(st.Slabs![hit.RackPlus1 - 1].Def);
        if (piece == null)
            return false;
        var key = ((long)c.Id << 32) ^ ((long)piece.Id << 8) ^ (hit.RiderPlus1 > 0 ? 1 : 2);
        if (key != _pgStoredKey)
        {
            _pgStoredKey = key;
            _pgStoredText = SandboxKeys.Line(piece.IsExtrusion ? Extrusion.Label(piece.ExKey) : piece.Name, hit.RiderPlus1 > 0 ? "on a conveyor" : $"on the {c.DefOf(hit.Part).Name}", null, $"hold {SandboxKeys.Fire}: pull it off");
        }
        g.SandboxLookText = _pgStoredText;
        if (!Pressed(GameAction.Fire) || _swallowClick)
            return true;
        _pgDist = Math.Clamp(hit.Distance, ConstructGrab.MinDist, range);
        _pgRel = Quaternion.Identity;
        _pgAccYaw = _pgAccPitch = 0;
        PhysGunSnapEnd(g);
        if (hit.RiderPlus1 > 0)
            g.SandboxSend(CActKind.Rider, body: c.Id, part: (ushort)(hit.RoutePlus1 - 1), socket: (ushort)Math.Clamp((int)MathF.Round(c.Conveyed[hit.RiderPlus1 - 1].At * 100), 0, ushort.MaxValue), flags: 1);
        else
            g.SandboxGrab(c.Id, c.ToLocal(hit.Point), hit.Part); // (the server pulls the stack's top piece out and answers with it in the beam)
        return true;
    }

    /// <summary>The physics gun's keys and look text, every frame it is out (SandboxInput).</summary>
    private static void PhysGunInput(Game g, Player me, ref SandboxHand h, Vector3 eye, Vector3 dir, double now)
    {
        var creative = g.SandboxInfiniteParts;
        var range = g.SandboxHands.ReachOf(me.Id, creative); // (this player's, with their tool upgrades: ConstructEditsUpgrades.cs)
        var catchRange = g.SandboxHands.CatchOf(me.Id, creative); // (the tractor beam catches further and reels it in to the reach)
        var holding = h.GrabBody != 0 && g.Constructs.Get(h.GrabBody) != null;
        if (_pgModPull && (holding || !Down(GameAction.Fire)))
        {
            if (!holding)
            {
                g.SandboxSend(CActKind.ModControl, variant: 4); // (let go before it came clear: it slides back and seats again, ModuleGuide.cs)
                if (!g.IsServer)
                {
                    h.PullShip = h.PullBody = 0; // (the beam goes at once; the module still shakes as it slides back, as the server says)
                    h.GrabAskedAt = g.SandboxNow;
                }
            }
            _pgModPull = false; // (clear of its frame, the server handed it to the beam: held as anything is)
        }
        if (_pgModPull)
        {
            g.SandboxLookText = SandboxKeys.Line("Module", null, null, $"keep pulling (hold {SandboxKeys.Fire}): it slides out slowly, and seats again if you let go");
            return;
        }
        if (!holding && PhysGunStoredPiece(g, me, in h, eye, dir, MathF.Min(World.RaycastWorld(eye, dir, catchRange), catchRange), range))
            return; // (a piece stored on a Piece Rack or riding a conveyor: the beam pulls it off)
        if (!holding)
        {
            _pgScroll = 0;
            PhysGunSnapEnd(g);
            var wall = World.RaycastWorld(eye, dir, catchRange);
            var aimed = g.Constructs.Raycast(eye, dir, MathF.Min(wall, catchRange), out var hit);
            // A carriage or a free rotation part's moving side, or what hangs on one: the beam moves that alone (ConstructGrab.cs).
            var reach = aimed ? hit.Distance + 0.03f : MathF.Min(wall, catchRange);
            var leaf = ConstructGrab.AimLeaf(g.Constructs, eye, dir, reach, _pgNear, out var leafBody, out var leafPart, out var leafDist);
            var freeBody = leaf ? leafBody : aimed ? hit.Body : null;
            var freePart = leaf ? leafPart : aimed && ConstructGrab.LeafJoint(hit.Body, hit.Part, false) >= 0 ? hit.Part : -1;
            var free = freeBody != null && freePart >= 0;
            string? why = null;
            var piece = -1;
            if (free)
            {
                why = g.SandboxLeafRefusal(freeBody!, freePart, leaf, me.Id);
                if (!ConstructRender.AimHands || why != null) // (F still works what hands can: that glow stays)
                {
                    ConstructRender.AimBody = freeBody;
                    ConstructRender.AimPart = freePart;
                    ConstructRender.AimRefused = why != null;
                    ConstructRender.AimHands = false;
                }
                piece = ConstructGrab.PieceOf(freeBody!, freePart, leaf);
                var pieceCold = piece >= 0 && (piece == 0 ? freeBody!.Frozen : freeBody!.Joints[piece - 1].Frozen);
                if (!pieceCold && g.SandboxIsFrame(freeBody!, me.Id))
                    piece = -1; // (no freezing a piece of the body underfoot: it would hold still in the world while the rest moves on; unfreezing stays)
                var key = ((long)freeBody!.Id << 32) ^ (why?.GetHashCode() ?? 1) ^ ((long)freePart << 50) ^ (1L << 49) ^ ((long)(pieceCold ? 1 : 0) << 48);
                if (key != _pgLookKey)
                {
                    _pgLookKey = key;
                    var what = freeBody.DefOf(leaf ? freePart : freeBody.Joints[ConstructGrab.LeafJoint(freeBody, freePart, false)].Hinge).Name;
                    var coldKey = piece < 0 ? "" : $", {SandboxKeys.Aim}: {(pieceCold ? "unfreeze" : "freeze")} this piece";
                    _pgLookText = why != null ? SandboxKeys.Line(what, null, why) : SandboxKeys.Line(what, pieceCold ? "frozen piece" : "moving side", null, $"hold {SandboxKeys.Fire}: move it{coldKey}");
                }
                g.SandboxLookText = _pgLookText;
            }
            else if (aimed && FittedModule(hit.Body, hit.Part) is var modSock and >= 0)
            {
                // A fitted module: the beam pulls it off its socket, if the player pulls and keeps pulling (ModuleGuide.cs).
                var plate = hit.Body.ModSockets[modSock].Plate;
                why = ModuleSockets.Locked(hit.Body, plate) ? "its socket is locked: slide the lock on the plate's side off first" : null;
                ConstructRender.AimBody = hit.Body;
                ConstructRender.AimPart = hit.Part;
                ConstructRender.AimRefused = why != null;
                ConstructRender.AimHands = false;
                var key = ((long)hit.Body.Id << 32) ^ (why?.GetHashCode() ?? 1) ^ ((long)hit.Part << 50) ^ (3L << 45) ^ hit.Body.RebuildStamp;
                if (key != _pgLookKey)
                {
                    _pgLookKey = key;
                    _pgLookText = why ?? SandboxKeys.Line(ModuleSockets.ModuleName(hit.Body, hit.Body.ModSockets[modSock].Module), "fitted", null, $"hold {SandboxKeys.Fire} and pull back: unseat it");
                }
                g.SandboxLookText = _pgLookText;
                if (Pressed(GameAction.Fire) && !_swallowClick)
                {
                    if (why != null)
                    {
                        BuildSounds.Play(BuildSound.Refuse, default);
                        g.SandboxSay(why);
                    }
                    else
                    {
                        g.SandboxSend(CActKind.ModControl, body: hit.Body.Id, part: (ushort)hit.Part, variant: 3, at: hit.Body.ToLocal(hit.Point));
                        _pgModPull = true;
                        if (!g.IsServer)
                        {
                            // (the beam on the point clicked at once; the server's pull follows in the tail: ModuleGuide.ShowPull)
                            h.PullShip = hit.Body.Id;
                            h.PullPlate = (ushort)plate;
                            h.PullBody = 0;
                            h.PullLocal = hit.Body.ToLocal(hit.Point);
                            h.PullShake = 0;
                            h.GrabAskedAt = g.SandboxNow;
                        }
                    }
                }
                return;
            }
            else if (aimed)
            {
                why = ConstructPress.MachineOf(hit.Body, hit.Part) >= 0 || ConstructOrdnance.RackOf(hit.Body, hit.Part) >= 0 ? null : g.SandboxGrabRefusal(hit.Body, me.Id); // (a piece in a machine comes out of it, whatever holds the machine)
                if (why != null)
                    why = ConstructGrab.PoweredRefusal(hit.Body, hit.Part) ?? why; // (what hangs on an Actuator or a shaft rail: its motor or screw is why it stays)
                var call = SandboxAim.Grab(why); // (the shared predicate: grab or unfreeze, or the red outline and its reason)
                if (!ConstructRender.AimHands || !call.Can) // (F still works what hands can: that glow stays)
                {
                    ConstructRender.AimBody = hit.Body;
                    ConstructRender.AimPart = hit.Part;
                    ConstructRender.AimRefused = !call.Can;
                    ConstructRender.AimHands = false;
                }
                piece = ConstructGrab.PieceOf(hit.Body, hit.Part, false);
                var baseCold = piece >= 0 && hit.Body.PieceFrozen(hit.Part);
                if (!baseCold && g.SandboxIsFrame(hit.Body, me.Id))
                    piece = -1; // (the body underfoot: no freeze key on offer, only unfreeze)
                var key = ((long)hit.Body.Id << 32) ^ (why?.GetHashCode() ?? 1) ^ ((long)(hit.Body.Frozen ? 1 : 0) << 48) ^ ((long)hit.Part << 50) ^ ((long)(baseCold ? 1 : 0) << 47) ^ ((long)(piece + 1) << 40);
                if (key != _pgLookKey)
                {
                    _pgLookKey = key;
                    var name = hit.Body.Loose ? hit.Body.DefOf(hit.Part).Name : hit.Body.Wreck ? "Wreck" : "Construct";
                    _pgLookText = why != null && piece >= 0 ? $"{why} - {SandboxKeys.Aim}: {(baseCold ? "unfreeze" : "freeze")} this piece" : why ?? SandboxKeys.Line(name, SandboxKeys.Join(hit.Body.Frozen ? "frozen" : "", hit.Body.Loose ? "" : $"{hit.Body.Mass:0} kg"), null, $"hold {SandboxKeys.Fire}: grab{(piece < 0 ? "" : $", {SandboxKeys.Aim}: {(baseCold ? "unfreeze" : "freeze")} this piece")}");
                }
                g.SandboxLookText = _pgLookText;
            }
            if (Pressed(GameAction.Aim) && piece >= 0)
                g.SandboxFreezePiece((free ? freeBody! : hit.Body).Id, piece);
            if (Pressed(GameAction.Fire) && !_swallowClick)
            {
                if (!aimed && !free || why != null)
                    BuildSounds.Play(BuildSound.Refuse, default);
                if (!aimed && !free)
                    g.SandboxSay("the beam finds nothing to hold");
                else if (why != null)
                {
                    g.SandboxSay(why);
                    _pgRefusedUntil = now + 0.35;
                    _pgRefusedAt = free && leaf ? eye + dir * leafDist : hit.Point;
                }
                else if (free)
                {
                    var c = freeBody!;
                    var at = leaf ? eye + dir * leafDist : hit.Point;
                    var j = ConstructGrab.LeafJoint(c, freePart, leaf);
                    c.WorldFrame(j >= 0 ? j + 1 : c.Parts[freePart].Seg, out var fq, out var ft);
                    _pgDist = Math.Clamp(leaf ? leafDist : hit.Distance, ConstructGrab.MinDist, range);
                    _pgRel = Quaternion.Identity;
                    _pgTangentHave = false;
                    PhysGunSnapEnd(g);
                    g.SandboxGrab(c.Id, Vector3.Transform(at - ft, Quaternion.Conjugate(fq)), freePart, leaf, (byte)(j + 1));
                }
                else
                {
                    var c = hit.Body;
                    _pgDist = Math.Clamp(hit.Distance, ConstructGrab.MinDist, range);
                    _pgRel = Quaternion.Normalize(Quaternion.Conjugate(PhysGunLookQ(g, g.LookYaw)) * c.Rot);
                    _pgTangentHave = false; // (a new hold: no frame to re-base from)
                    _pgAccYaw = _pgAccPitch = 0;
                    PhysGunSnapEnd(g);
                    if (ConstructPress.MachineOf(c, hit.Part) >= 0 || ConstructOrdnance.RackOf(c, hit.Part) >= 0)
                        g.SandboxGrab(c.Id, c.ToLocal(hit.Point), hit.Part); // (the server draws it out and answers with the piece)
                    else
                        g.SandboxGrab(c.Id, c.ToLocal(hit.Point));
                }
            }
        }
        else if (!Down(GameAction.Fire))
            g.SandboxLetGo(freeze: false);
        else if (Pressed(GameAction.Aim))
            g.SandboxLetGo(freeze: true);
        else if (Pressed(GameAction.Reload) && h.GrabSeg == 0 && g.SandboxHands.Has(me.Id, ToolStat.Throw, creative))
        {
            g.SandboxThrow(); // (the throw upgrade: Reload while holding; not a tap towards unfreeze-all)
            _pgReloadAt = -10;
            return;
        }
        else
        {
            PhysGunSnapHold(g);
            PhysGunFrameKeep(g);
            if (_pgScroll != 0)
            {
                _pgDist = Math.Clamp(_pgDist + (float)_pgScroll * MathF.Max(0.25f, _pgDist * 0.12f), ConstructGrab.MinDist, range);
                _pgScroll = 0;
            }
            g.SandboxSteer(_pgDist, _pgRel, now);
        }
        // Two presses of reload: everything you froze moves again (the host with Sprint held: everything).
        if (Pressed(GameAction.Reload))
        {
            if (now - _pgReloadAt <= ConstructGrab.DoubleTap)
            {
                g.SandboxUnfreezeAll(everyone: g.IsServer && Down(GameAction.Sprint));
                _pgReloadAt = -10;
            }
            else
                _pgReloadAt = now;
        }
    }

    private static readonly Vector3 BeamColour = new(0.45f, 0.85f, 1f), BeamRefused = new(1f, 0.3f, 0.25f);

    /// <summary>
    /// Every physics gun holding something: a curved beam from its tip (the point where the tool was last drawn) that
    /// leaves along the holder's look and bends onto the grab point, and a glow there. Drawn in the world pass from what
    /// every machine knows (the hands in the mode-state tail, the constructs' poses), so everyone sees everyone's beam.
    /// </summary>
    private static void DrawPhysGunBeams(Game g, double now)
    {
        if (!g.SandboxOn)
            return;
        var pulse = 0.75f + 0.25f * MathF.Sin((float)(now % 1000.0) * 18f);
        foreach (var p in g.Players.Values)
        {
            if (!p.Alive)
                continue;
            ref var h = ref g.SandboxHands.Hand(p.Id);
            if (h.Tool != ConstructTool.PhysicsGun)
                continue;
            var pull = h.GrabBody == 0 && h.PullShip != 0; // (pulling a fitted module off: the beam on the point clicked, ModuleGuide's pull)
            if (g.Constructs.Get(pull ? (h.PullBody != 0 ? h.PullBody : h.PullShip) : h.GrabBody) is not { } c)
                continue;
            var local = p.Id == g.LocalId;
            var look = local ? g.LookDir(g.LookYaw, g.LookPitch) : World.Forward(p.RenderYaw, p.RenderPitch);
            var eye = p.RenderEye;
            var start = ToolRender.TipOf(local ? ToolRender.ViewSlot : p.Id, now) ?? eye + look * 0.5f + World.FlatRight(local ? g.LookYaw : p.RenderYaw) * 0.18f - new Vector3(0, 0.15f, 0);
            var pos = g.IsServer ? Vector3.Lerp(c.PrevPos, c.Pos, g.TickAlpha) : c.Pos;
            var rot = g.IsServer ? Quaternion.Slerp(c.PrevRot, c.Rot, g.TickAlpha) : c.Rot;
            var end = pos + Vector3.Transform(pull ? ModulePullLook.Point(c, h.PullLocal, h.PullBody != 0) : h.GrabLocal, rot); // (on a pulled module: where it is drawn, shaking)
            if (!pull && h.GrabSeg != 0 && h.GrabSeg <= c.JointCount)
            {
                c.WorldFrame(h.GrabSeg, out var sq, out var st); // (a free joint held on its own: the point is in its frame)
                end = st + Vector3.Transform(h.GrabLocal, sq);
            }
            var span = Vector3.Distance(start, end);
            var mid = start + look * (span * 0.5f);
            var prev = start;
            const int pieces = 14;
            for (var k = 1; k <= pieces; k++)
            {
                var t = k / (float)pieces;
                var u = 1 - t;
                var at = u * u * start + 2 * u * t * mid + t * t * end;
                Beam(prev, at, BeamColour * pulse, 0.018f);
                prev = at;
            }
            Gfx.Draw(Matrix4x4.CreateScale(0.09f * pulse) * Matrix4x4.CreateTranslation(end), BeamColour, 0.9f, mode: 2);
        }
        // A refused grab: a short red flash to where the beam was refused.
        if (now < _pgRefusedUntil && g.Local is { Alive: true } me)
        {
            var start = ToolRender.TipOf(ToolRender.ViewSlot, now) ?? me.RenderEye + g.LookDir(g.LookYaw, g.LookPitch) * 0.5f;
            Beam(start, g.AimToDrawn(_pgRefusedAt), BeamRefused, 0.014f); // (worked out in the input, at the tick: GameSandboxRide.cs)
        }
    }

    private static void Beam(Vector3 a, Vector3 b, Vector3 colour, float width)
    {
        var d = b - a;
        var len = d.Length();
        if (len < 1e-3f)
            return;
        var z = d / len;
        var x = MathF.Abs(z.Y) < 0.95f ? Vector3.Normalize(Vector3.Cross(Vector3.UnitY, z)) : Vector3.UnitX;
        var y = Vector3.Cross(z, x);
        var basis = new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1);
        Gfx.Draw(Matrix4x4.CreateScale(width, width, len) * basis * Matrix4x4.CreateTranslation((a + b) * 0.5f), colour, 0.85f, mode: 2);
    }

    private static readonly ImColor8 FrostIcon = new(170, 225, 255, 235), FrostShadow = new(10, 20, 30, 160);

    /// <summary>A small snowflake beside the crosshair while it is on a frozen construct (any tool, or none).</summary>
    private static void DrawPhysGunHud()
    {
        if (_game is not { SandboxOn: true } g || g.Local is not { Alive: true } || ConstructRender.AimBody is not { } aimed || !aimed.PieceFrozen(ConstructRender.AimPart) || !_mouseCaptured || MenusOpen)
            return;
        var size = ImGui.GetIO().DisplaySize;
        var s = Ui.Scale;
        var c = new float2(size.X * 0.5f + 26 * s, size.Y * 0.5f - 26 * s);
        var dl = ImGui.GetForegroundDrawList();
        var r = 9f * s;
        for (var pass = 0; pass < 2; pass++)
        {
            var col = pass == 0 ? FrostShadow : FrostIcon;
            var w = (pass == 0 ? 3.2f : 1.6f) * s;
            var o = pass == 0 ? new float2(1, 1) : new float2(0, 0);
            for (var k = 0; k < 3; k++)
            {
                var a = k * MathF.PI / 3;
                var dx = MathF.Cos(a) * r;
                var dy = MathF.Sin(a) * r;
                dl.AddLine(new float2(c.X - dx + o.X, c.Y - dy + o.Y), new float2(c.X + dx + o.X, c.Y + dy + o.Y), col, w);
                for (var e = -1; e <= 1; e += 2)
                {
                    // A little V near each end of the spoke.
                    var tip = new float2(c.X + e * dx * 0.62f + o.X, c.Y + e * dy * 0.62f + o.Y);
                    for (var side = -1; side <= 1; side += 2)
                    {
                        var b = a + (e > 0 ? 0 : MathF.PI) + side * 0.75f;
                        dl.AddLine(tip, new float2(tip.X + MathF.Cos(b) * r * 0.38f, tip.Y + MathF.Sin(b) * r * 0.38f), col, w);
                    }
                }
            }
        }
    }

    private static bool _pgModPull; // the beam pulls on a fitted module (Fire held since it was sent): ModuleGuide's pull

    /// <summary>The socket (an index into ModSockets) of the fitted module part <paramref name="part"/> is in, or -1.</summary>
    private static int FittedModule(Construct c, int part)
    {
        var mi = ModuleSockets.ModuleOfPart(c, part);
        if (mi < 0 || mi >= c.Modules.Length || c.Modules[mi].Socket < 0 || c.Modules[mi].Socket >= c.ModSockets.Length)
            return -1;
        var si = c.Modules[mi].Socket;
        return c.ModSockets[si].Stand ? -1 : si;
    }

    /// <summary>Every frame before the constructs are drawn: each physics gun pulling a fitted module off, for its shake (ModulePullLook.cs).</summary>
    private static void GatherModulePulls(Game g, double now)
    {
        ModulePullLook.Begin();
        if (!g.SandboxOn)
            return;
        foreach (var p in g.Players.Values)
        {
            if (!p.Alive)
                continue;
            ref var h = ref g.SandboxHands.Hand(p.Id);
            if (h.Tool != ConstructTool.PhysicsGun || h.GrabBody != 0 || h.PullShip == 0 || g.Constructs.Get(h.PullShip) is not { } ship)
                continue;
            var body = h.PullBody != 0 ? g.Constructs.Get(h.PullBody) : null;
            if (h.PullBody != 0 && body == null)
                continue; // (the module's own body hasn't come yet)
            ModulePullLook.Add(ship, h.PullPlate, body, h.PullShake, now);
        }
    }
}
