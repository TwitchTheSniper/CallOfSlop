using System.Numerics;
using Brutal.OpenGlApi;
using static Brutal.OpenGlApi.OpenGl;

namespace CallOfSlop;

/// <summary>
/// Lamps cast shadows (Settings > Video > Lamp shadows; Karl, 2026-11-21: after the dark interiors, a lamp still lit the room
/// beyond its wall). The lamps <see cref="ConstructLamps"/> lights each frame (the nearest few) each get a slot: six depth maps
/// round the lamp, one per face of a cube, holding how far the light gets in each direction past the boxes of its own body and
/// of any body near it (the same instanced lists as <see cref="SunShadows"/>). <c>Lighting.Glsl</c>'s <c>LampShadow</c> reads
/// them for that dynamic light (its colour's alpha names the slot): a wall, a floor or a shut door between a lamp and a surface
/// keeps the lamp's light off it.
/// <para>
/// The cost is in the drawing of the maps, so they are kept: a slot's faces are drawn in its body's own frame, so a ship that
/// flies, turns or rolls keeps them, and drawn again only when the body's boxes change (<see cref="ConstructShapeVersion"/>, not every
/// rebuild), a door on it starts or stops moving
/// (<see cref="Construct.DoorPoseStamp"/>), another body near the lamp moves against it, or the lamp is new to the slot. At most
/// <see cref="Budget"/> slots are drawn a frame, nearest first; a lamp whose slot has never been drawn lights unshadowed until it
/// is. Read in the shader: four filtered compares a lamp a pixel. Off: nothing runs and the shader skips it.
/// </para>
/// Lamps on a moving segment (a hinge, a turret) are left unshadowed. A box that holds the lamp's point (its own housing), or a
/// small box within <see cref="SelfClear"/> of it, casts nothing: the lamp's own fixture doesn't shade its light.
/// </summary>
public static unsafe class LampShadows
{
    public const int Unit = 22;

    /// <summary>Most slots (one lamp each): the first <see cref="LightGrid.MaxShadowed"/> lamps lit (ConstructLamps keeps an unshadowed lamp past them to the ones the eye sees).</summary>
    public const int MaxSlots = LightGrid.MaxShadowed;

    /// <summary>The setting (Video: Lamp shadows Low off, Medium, High); <see cref="ForcedOff"/>: --no-lamp-shadows.</summary>
    public static bool On = true, ForcedOff;

    /// <summary>Each face's size in texels and the slots in use (Medium 256, High 384; every lit lamp has a slot: 32 of them, 24 or 54 MB).</summary>
    public static int Size = 256, Slots = 8;

    /// <summary>Slots drawn again at most a frame (six depth passes each).</summary>
    public static int Budget = 4;

    /// <summary>How far a plain lamp's maps hold distances (m): past <see cref="ConstructLamps.DarkRange"/>, so a lamp's range can change without drawing again.</summary>
    public const float Store = 16f;

    /// <summary>
    /// How far a lamp's maps hold distances (m): <see cref="Store"/>, or a longer lamp's own most range (a part's "light" range: a high-bay
    /// pendant's). The shader reads each slot's own (its first turn row's w).
    /// </summary>
    public static float StoreOf(float range) => MathF.Max(Store, range);

    /// <summary>How near the lamp's point a small box casts nothing (m): the lamp's own fixture.</summary>
    public const float SelfClear = 0.16f;

    /// <summary>The cube faces are drawn a little wider than a quarter turn (the shader reads them the same), so the soft compare at a face's edge has texels on both sides.</summary>
    public const float Guard = 0.925926f; // (1 / 1.08; Lighting.Glsl's LampShadow says the same number)

    /// <summary>Other bodies drawn into one slot at most (a docked craft, a crate, a ship alongside).</summary>
    private const int MaxOthers = 6;

    /// <summary>True while some slot holds a drawn map (the LitFrame block turns them on).</summary>
    public static bool Live { get; private set; }

    /// <summary>Lamps shadowed, slots drawn and their boxes, last frame (F9, checks).</summary>
    public static int LastShadowed, LastDrawn, LastBoxes, LastGround;

    /// <summary>Each slot's world-to-lamp turn as three rows (the body's axes in world space), for the LitFrame block.</summary>
    public static readonly Vector4[] Rows = new Vector4[MaxSlots * 3];

    /// <summary>The normal offset a metre from the lamp (m: about three texels there), the soft compare's step (uv) and the depth bias (stored units, signed).</summary>
    public static float NormalPerMetre => 3f * 2f / (Size * Guard);

    public static float TexelUv => 1f / Size;

    /// <summary>The depth bias for a <see cref="Store"/>-long slot; the shader scales it by each slot's own reach (Store over StoreOf), so it is 2 cm on every slot, not 2 cm times the slot's reach over 16 m (a 96 m slot had 12 cm: thin things lost their shadows).</summary>
    public static float SignedBias => (RenderCaps.ReversedDepth ? -1f : 1f) * 0.02f / Store;

    private sealed class Slot
    {
        public Construct? Body;
        public int BodyId, Part, Sub = -1, Used = -1, Drawn = -1;
        public long Shape; // (its body's boxes as drawn: ConstructShapeVersion.Both)
        public Vector3 Local;
        public float Store = LampShadows.Store;
        public byte Faces = 63; // (the cube faces drawn: a spot's cone reaches only some)
        public int Others;
        public int Ground; // (the dug ground drawn in it: 0 none, else PlanetRenderer.DugNearStamp)
        public readonly int[] OtherId = new int[MaxOthers];
        public readonly long[] OtherShape = new long[MaxOthers];
        public readonly Matrix4x4[] OtherRel = new Matrix4x4[MaxOthers];
    }

    private struct Want
    {
        public Construct Body;
        public int Part, Sub, Light;
        public Vector3 Local, Pos;
        public Quaternion Rot;
        public float Store;
        public byte Faces;
    }

    private static readonly Slot[] All = new Slot[MaxSlots];
    private static readonly Want[] Wants = new Want[MaxSlots];
    private static readonly Construct?[] Near = new Construct?[MaxOthers];
    private static readonly Matrix4x4[] NearRel = new Matrix4x4[MaxOthers];
    private static int _wants, _frame, _size, _layers;
    private static bool _ready, _broken;
    private static GlProgram _prog, _groundProg;
    private static bool _groundSaid;
    private static int _lModel, _lFace, _lSelf, _lInv, _lRev, _lClear, _gTurn, _gOff, _gFace, _gInv, _gRev;
    private static GlFramebuffer _fbo;
    private static uint _tex;

    /// <summary>
    /// <see cref="ConstructLamps"/>: lamp <paramref name="sub"/> of part <paramref name="part"/> (its point <paramref name="local"/> in the body's
    /// frame) is dynamic light <paramref name="light"/> this frame, the body posed at <paramref name="pos"/>, <paramref name="rot"/>.
    /// </summary>
    public static void Offer(int light, Construct c, int part, int sub, Vector3 local, Vector3 pos, Quaternion rot, float range = 0f, Vector3 dir = default, float cosWide = -2f)
    {
        if (!On || ForcedOff || _broken || _wants >= Math.Min(Slots, MaxSlots))
            return;
        Wants[_wants++] = new Want { Body = c, Part = part, Sub = sub, Light = light, Local = local, Pos = pos, Rot = rot, Store = StoreOf(range), Faces = FacesFor(dir, cosWide) };
    }

    /// <summary>The angle from a cube face's axis to its map's corner (its Guard included): a direction farther than this from a face's axis is never on it.</summary>
    private static readonly float FaceReach = MathF.Atan(MathF.Sqrt(2f) / Guard);

    /// <summary>
    /// The cube faces a light reaches, as bits (face f: axis f / 2, + for even f): all six for a lamp that shines all round, only those
    /// within <paramref name="cosWide"/> (the cosine of its widest lit angle) of <paramref name="dir"/> (body frame) for a spot. A downward
    /// pendant skips its upward face: a sixth fewer depth passes, and the shader never reads a face the light doesn't reach.
    /// </summary>
    public static byte FacesFor(Vector3 dir, float cosWide)
    {
        if (cosWide < -1f || dir.LengthSquared() < 1e-6f)
            return 63;
        var wide = MathF.Acos(Math.Clamp(cosWide, -1f, 1f)) + FaceReach + 0.02f;
        byte bits = 0;
        for (var f = 0; f < 6; f++)
        {
            var axis = (f / 2) switch { 0 => Vector3.UnitX, 1 => Vector3.UnitY, _ => Vector3.UnitZ } * ((f & 1) == 0 ? 1f : -1f);
            if (MathF.Acos(Math.Clamp(Vector3.Dot(axis, dir), -1f, 1f)) <= wide)
                bits |= (byte)(1 << f);
        }
        return bits;
    }

    /// <summary>
    /// The frame's maps for the lamps offered since the last call (after the frame's lights and before the world is drawn); names
    /// each shadowed light's slot in the dynamic lights. Leaves the main target bound with its viewport.
    /// </summary>
    public static void Render(Renderer gfx, ConstructWorld? world, float alpha, bool blendTicks, PlanetRenderer? ground = null)
    {
        if (UnderSky.ForcedOff)
            ground = null; // (--no-under-dark: lamps light through the rock as before)
        _frame++;
        Live = false;
        LastShadowed = LastDrawn = LastBoxes = LastGround = 0;
        var n = _wants;
        _wants = 0;
        if (CameraFeeds.InPass)
        {
            Forget(n);
            return;
        }
        if (n == 0 || !On || ForcedOff || _broken || world == null || !Init())
        {
            Forget(n);
            return;
        }
        // Each wanted lamp keeps its slot from last frame, else takes the one used longest ago.
        Span<int> slotOf = stackalloc int[MaxSlots];
        for (var w = 0; w < n; w++)
        {
            ref var want = ref Wants[w];
            slotOf[w] = -1;
            for (var s = 0; s < Slots; s++)
                if (All[s] is { } sl && sl.BodyId == want.Body.Id && sl.Part == want.Part && sl.Sub == want.Sub && sl.Used != _frame && sl.Local == want.Local && sl.Store == want.Store && sl.Faces == want.Faces)
                {
                    slotOf[w] = s;
                    break;
                }
            if (slotOf[w] >= 0)
                All[slotOf[w]].Used = _frame;
        }
        for (var w = 0; w < n; w++)
        {
            if (slotOf[w] >= 0)
                continue;
            var best = -1;
            for (var s = 0; s < Slots; s++)
            {
                All[s] ??= new Slot();
                if (All[s].Used == _frame)
                    continue;
                if (best < 0 || All[s].Used < All[best].Used)
                    best = s;
            }
            if (best < 0)
                continue;
            var sl = All[best];
            ref var want = ref Wants[w];
            (sl.BodyId, sl.Part, sl.Sub, sl.Local, sl.Used, sl.Drawn, sl.Store, sl.Faces) = (want.Body.Id, want.Part, want.Sub, want.Local, _frame, -1, want.Store, want.Faces);
            slotOf[w] = best;
        }

        var vp = stackalloc int[4];
        var bound = false;
        var blend = false;
        var cull = false;
        var scissor = false;
        var drawn = 0;
        for (var w = 0; w < n; w++)
        {
            var s = slotOf[w];
            if (s < 0)
                continue;
            ref var want = ref Wants[w];
            var sl = All[s];
            var others = Gather(world, want.Body, want.Local, want.Pos, want.Rot, want.Store, alpha, blendTicks);
            // Dug ground near the lamp casts too (lighting brief L2): a lamp in a tunnel doesn't light the next one through the rock.
            var at = want.Pos + Vector3.Transform(want.Local, want.Rot);
            var groundKey = ground?.DugNearStamp(at, want.Store) ?? 0; // (changes only when a block near this lamp is made again)
            if (drawn < Budget && (Stale(sl, want.Body, others) || sl.Ground != groundKey))
            {
                if (!bound)
                {
                    Native.glGetIntegerv(GL_VIEWPORT, vp);
                    blend = Native.glIsEnabled((GlEnum)(uint)GlCapability.Blend);
                    cull = Native.glIsEnabled((GlEnum)(uint)GlCapability.CullFace);
                    scissor = Native.glIsEnabled((GlEnum)(uint)GlCapability.ScissorTest);
                    if (!SunShadows.BindCubeArrays())
                        break;
                    _prog.Use();
                    Native.glBindFramebuffer(GL_FRAMEBUFFER, _fbo);
                    Native.glViewport(0, 0, Size, Size);
                    Native.glColorMask(false, false, false, false);
                    Native.glDepthMask(true);
                    Native.glEnable(GlCapability.DepthTest);
                    Native.glDisable(GlCapability.Blend);
                    Native.glDisable(GlCapability.CullFace);
                    Native.glDisable(GlCapability.ScissorTest);
                    Native.glUniform1f(_lRev, RenderCaps.ReversedDepth ? 1f : 0f);
                    Native.glUniform1f(_lClear, SelfClear);
                    bound = true;
                }
                Draw(s, sl, want.Body, want.Local, others, groundKey != 0 ? ground : null, at, want.Rot);
                sl.Ground = groundKey;
                drawn++;
            }
            if (sl.Drawn < 0)
                continue; // (never drawn: unshadowed until its turn comes)
            var r0 = Vector3.Transform(Vector3.UnitX, want.Rot);
            var r1 = Vector3.Transform(Vector3.UnitY, want.Rot);
            var r2 = Vector3.Transform(Vector3.UnitZ, want.Rot);
            Rows[s * 3] = new Vector4(r0, 1f / sl.Store);
            Rows[s * 3 + 1] = new Vector4(r1, 0f);
            Rows[s * 3 + 2] = new Vector4(r2, 0f);
            LightGrid.SetDynamicSlot(want.Light, s);
            LastShadowed++;
        }
        if (bound)
        {
            Native.glBindVertexArray(default);
            Native.glBindBuffer(GL_ARRAY_BUFFER, default);
            Native.glColorMask(true, true, true, true);
            if (blend)
                Native.glEnable(GlCapability.Blend);
            if (cull)
                Native.glEnable(GlCapability.CullFace);
            if (scissor)
                Native.glEnable(GlCapability.ScissorTest);
            Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
            Native.glViewport(vp[0], vp[1], vp[2], vp[3]);
            gfx.Rebind();
        }
        LastDrawn = drawn;
        if (LastShadowed > 0)
        {
            Native.glActiveTexture(GL_TEXTURE0 + Unit);
            Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _tex);
            Native.glActiveTexture(GL_TEXTURE0);
        }
        Live = LastShadowed > 0;
        Forget(n);
        for (var k = 0; k < MaxOthers; k++)
            Near[k] = null;
    }

    /// <summary>Menus, pictures and the gun's pass: off until the next <see cref="Render"/>.</summary>
    public static void EndWorld() => Live = false;

    private static void Forget(int n)
    {
        for (var w = 0; w < n; w++)
            Wants[w].Body = null!;
    }

    /// <summary>The other bodies whose sphere reaches the lamp's (into <see cref="Near"/>, with each one's pose in the lamp's body frame); how many.</summary>
    private static int Gather(ConstructWorld world, Construct own, Vector3 local, Vector3 pos, Quaternion rot, float store, float alpha, bool blendTicks)
    {
        var at = pos + Vector3.Transform(local, rot);
        var inv = Matrix4x4.CreateFromQuaternion(Quaternion.Conjugate(rot));
        var n = 0;
        foreach (var c in world.Bodies)
        {
            if (c == own || c.PartCount == 0 || (ConstructRender.AwayOnly != 0 ? c.Id != ConstructRender.AwayOnly : c.SpaceAway != 0))
                continue;
            var r = store + c.Radius + 2f;
            var cpos = blendTicks ? Vector3.Lerp(c.PrevPos, c.Pos, alpha) : c.Pos; // (posed as drawn, as the lamp's own body is: ConstructLamps)
            if (Vector3.DistanceSquared(cpos, at) > r * r)
                continue;
            if (n == MaxOthers)
                break;
            Near[n] = c;
            var crot = blendTicks ? Quaternion.Slerp(c.PrevRot, c.Rot, alpha) : c.Rot;
            NearRel[n] = Matrix4x4.CreateFromQuaternion(crot) * Matrix4x4.CreateTranslation(cpos - pos) * inv; // (its frame to the lamp body's)
            n++;
        }
        return n;
    }

    /// <summary>Whether slot <paramref name="sl"/> must be drawn again: new, its body rebuilt or a door moved, or the bodies near it changed or moved.</summary>
    private static bool Stale(Slot sl, Construct own, int others)
    {
        if (sl.Drawn < 0 || sl.Shape != ConstructShapeVersion.Both(own) || sl.Others != others)
            return true;
        for (var k = 0; k < others; k++)
        {
            var c = Near[k]!;
            if (sl.OtherId[k] != c.Id || sl.OtherShape[k] != ConstructShapeVersion.Both(c) || !Close(sl.OtherRel[k], NearRel[k]))
                return true;
        }
        return false;
    }

    /// <summary>Two poses within about a millimetre (the turn's terms and the offset).</summary>
    private static bool Close(in Matrix4x4 a, in Matrix4x4 b)
    {
        var d = MathF.Abs(a.M11 - b.M11) + MathF.Abs(a.M12 - b.M12) + MathF.Abs(a.M13 - b.M13)
              + MathF.Abs(a.M21 - b.M21) + MathF.Abs(a.M22 - b.M22) + MathF.Abs(a.M23 - b.M23)
              + MathF.Abs(a.M31 - b.M31) + MathF.Abs(a.M32 - b.M32) + MathF.Abs(a.M33 - b.M33);
        var t = MathF.Abs(a.M41 - b.M41) + MathF.Abs(a.M42 - b.M42) + MathF.Abs(a.M43 - b.M43);
        return d < 1e-4f && t < 2e-3f;
    }

    /// <summary>Draws slot <paramref name="s"/>'s six faces: its own body's boxes and the near ones', round the lamp, in the body's frame.</summary>
    private static void Draw(int s, Slot sl, Construct own, Vector3 local, int others, PlanetRenderer? ground, Vector3 at, Quaternion rot)
    {
        var turn = Matrix4x4.CreateFromQuaternion(Quaternion.Conjugate(rot)); // (world to the lamp body's frame: the dug ground's casters)
        (sl.Shape, sl.Others, sl.Drawn) = (ConstructShapeVersion.Both(own), others, _frame);
        for (var k = 0; k < others; k++)
            (sl.OtherId[k], sl.OtherShape[k], sl.OtherRel[k]) = (Near[k]!.Id, ConstructShapeVersion.Both(Near[k]!), NearRel[k]);
        var toLamp = Matrix4x4.CreateTranslation(-local);
        Native.glUniform1f(_lInv, 1f / sl.Store);
        for (var f = 0; f < 6; f++)
        {
            if ((sl.Faces & (1 << f)) == 0)
                continue; // (a spot's cone never reaches it: left as it was, never read)
            Native.glFramebufferTextureLayer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, _tex, 0, s * 6 + f);
            Native.glClear(GL_DEPTH_BUFFER_BIT);
            Native.glUniform1i(_lFace, f);
            DrawBody(own, toLamp, true, sl.Store);
            for (var k = 0; k < others; k++)
            {
                var m = NearRel[k] * toLamp;
                DrawBody(Near[k]!, m, false, sl.Store);
            }
            if (ground != null && _groundProg.Id != 0)
            {
                _groundProg.Use();
                Native.glUniformMatrix4fv(_gTurn, 1, false, &turn.M11);
                Native.glUniform1i(_gFace, f);
                Native.glUniform1f(_gInv, 1f / sl.Store);
                Native.glUniform1f(_gRev, RenderCaps.ReversedDepth ? 1f : 0f);
                LastGround += ground.DrawDugNear(at, sl.Store, _gOff);
                _prog.Use();
                if (!_groundSaid && LastGround > 0)
                {
                    _groundSaid = true;
                    Console.WriteLine($"[shadows] a lamp's maps take the dug ground near it ({LastGround} blocks)");
                }
            }
        }
    }

    /// <summary>A body's caster boxes within the map's reach (<see cref="Store"/>) of the lamp, <paramref name="model"/> taking the body's frame to the lamp's.</summary>
    private static void DrawBody(Construct c, Matrix4x4 model, bool self, float store)
    {
        if (!Matrix4x4.Invert(model, out var back))
            return;
        Native.glUniformMatrix4fv(_lModel, 1, false, &model.M11);
        LastBoxes += SunShadows.DrawNear(c, Vector3.Transform(Vector3.Zero, back), store, _lSelf, self); // (the lamp's point in the body's frame: a works' far bays aren't drawn for a lamp in one)
    }

    // Face f: axis f / 2, + for even f. The map's u, v are the other two axes (x: y, z; y: z, x; z: x, y) over the distance along
    // the axis, times Guard; Lighting.Glsl's LampShadow reads them the same way. Depth: the distance from the lamp over Store
    // (one minus that with reversed depth, so the game's own depth test and clear value keep the nearest).
    private const string Vs = """
        #version 460 core
        layout(location = 0) in vec3 aPos;
        layout(location = 1) in vec3 iCentre;
        layout(location = 2) in vec3 iHalf;
        uniform mat4 uModel;
        uniform int uFace;
        uniform float uSelf;
        uniform float uClear;
        out vec3 vRel;
        void main()
        {
            vec3 c = (uModel * vec4(iCentre, 1.0)).xyz;
            if (uSelf > 0.5) // (the lamp's own fixture: a box holding its point, or a small one beside it; its body's frame turns nothing)
            {
                vec3 out3 = max(abs(c) - iHalf, vec3(0.0));
                if (all(lessThanEqual(abs(c), iHalf + 0.02)) || (max(max(iHalf.x, iHalf.y), iHalf.z) <= 0.25 && length(out3) < uClear))
                {
                    vRel = vec3(0.0);
                    gl_Position = vec4(2.0, 2.0, 2.0, 1.0); // (outside the clip box: nothing drawn)
                    return;
                }
            }
            vec3 r = (uModel * vec4(iCentre + aPos * iHalf, 1.0)).xyz;
            vRel = r;
            int a = uFace / 2;
            float s = (uFace & 1) == 0 ? 1.0 : -1.0;
            vec2 uv = a == 0 ? r.yz : a == 1 ? r.zx : r.xy;
            float w = s * (a == 0 ? r.x : a == 1 ? r.y : r.z);
            gl_Position = vec4(uv * 0.925926, 0.5 * w, w); // (Guard)
        }
        """;

    // The dug ground (PlanetRendererDug's blocks, positions from the block's origin) into a lamp's faces: turned into the lamp body's
    // frame round the lamp, then laid out on the face as Vs does.
    private const string GroundVs = """
        #version 460 core
        layout(location = 0) in vec3 aPos;
        uniform mat4 uTurn;
        uniform vec3 uOff;
        uniform int uFace;
        out vec3 vRel;
        void main()
        {
            vec3 r = (uTurn * vec4(uOff + aPos, 0.0)).xyz;
            vRel = r;
            int a = uFace / 2;
            float s = (uFace & 1) == 0 ? 1.0 : -1.0;
            vec2 uv = a == 0 ? r.yz : a == 1 ? r.zx : r.xy;
            float w = s * (a == 0 ? r.x : a == 1 ? r.y : r.z);
            gl_Position = vec4(uv * 0.925926, 0.5 * w, w); // (Guard)
        }
        """;

    private const string Fs = """
        #version 460 core
        in vec3 vRel;
        uniform float uInv;
        uniform float uRev;
        out vec4 FragColor;
        void main()
        {
            float d = clamp(length(vRel) * uInv, 0.0, 1.0);
            gl_FragDepth = uRev > 0.5 ? 1.0 - d : d;
            FragColor = vec4(1.0);
        }
        """;

    private static bool Init()
    {
        if (_broken)
            return false;
        if (!_ready)
        {
            try
            {
                var v = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(Vs)).Compile();
                var f = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(Fs)).Compile();
                _prog = CreateProgram();
                Native.glAttachShader(_prog, v);
                Native.glAttachShader(_prog, f);
                Native.glLinkProgram(_prog);
                int linked;
                Native.glGetProgramiv(_prog, GL_LINK_STATUS, &linked);
                if (linked == 0)
                    throw new InvalidOperationException("the lamp depth program did not link");
                GlDebug.Label(GL_PROGRAM, _prog.Id, "LampShadows");
                v.Dispose();
                f.Dispose();
                _lModel = Loc("uModel\0"u8);
                _lFace = Loc("uFace\0"u8);
                _lSelf = Loc("uSelf\0"u8);
                _lInv = Loc("uInv\0"u8);
                _lRev = Loc("uRev\0"u8);
                _lClear = Loc("uClear\0"u8);
                MakeGround();
                GlFramebuffer fb;
                Native.glGenFramebuffers(1, &fb);
                _fbo = fb;
                _ready = true;
            }
            catch (Exception ex)
            {
                _broken = true;
                Console.WriteLine($"[shadows] lamp shadows off: {ex.Message}");
                return false;
            }
        }
        return Resize();
    }

    private static int Loc(ReadOnlySpan<byte> nameZ) => Loc(_prog, nameZ);

    private static int Loc(GlProgram prog, ReadOnlySpan<byte> nameZ)
    {
        fixed (byte* p = nameZ)
            return Native.glGetUniformLocation(prog, p);
    }

    /// <summary>The dug ground's caster program (lighting brief L2); a failure leaves lamps unshadowed by the ground, logged, and the rest as it was.</summary>
    private static void MakeGround()
    {
        try
        {
            var v = CreateShader(GlShaderType.Vertex).SetSource(RenderCaps.Glsl(GroundVs)).Compile();
            var f = CreateShader(GlShaderType.Fragment).SetSource(RenderCaps.Glsl(Fs)).Compile();
            var prog = CreateProgram();
            Native.glAttachShader(prog, v);
            Native.glAttachShader(prog, f);
            Native.glLinkProgram(prog);
            int linked;
            Native.glGetProgramiv(prog, GL_LINK_STATUS, &linked);
            v.Dispose();
            f.Dispose();
            if (linked == 0)
                throw new InvalidOperationException("the lamp ground program did not link");
            GlDebug.Label(GL_PROGRAM, prog.Id, "LampShadows.Ground");
            _groundProg = prog;
            _gTurn = Loc(prog, "uTurn\0"u8);
            _gOff = Loc(prog, "uOff\0"u8);
            _gFace = Loc(prog, "uFace\0"u8);
            _gInv = Loc(prog, "uInv\0"u8);
            _gRev = Loc(prog, "uRev\0"u8);
        }
        catch (Exception ex)
        {
            Console.WriteLine($"[shadows] lamp shadows take no dug ground: {ex.Message}");
        }
    }

    /// <summary>The maps at <see cref="Size"/> for <see cref="Slots"/> lamps (made again when the setting changes; every slot is drawn again).</summary>
    private static bool Resize()
    {
        var layers = Math.Clamp(Slots, 1, MaxSlots) * 6;
        if (_size == Size && _layers == layers && _tex != 0)
            return true;
        if (_tex != 0)
        {
            var old = new GlTexture(_tex);
            Native.glDeleteTextures(1, &old);
        }
        for (var s = 0; s < MaxSlots; s++)
            All[s] = new Slot();
        GlTexture tex = default;
        Native.glGenTextures(1, &tex);
        _tex = tex.Id;
        Native.glActiveTexture(GL_TEXTURE0 + Unit);
        Native.glBindTexture(GL_TEXTURE_2D_ARRAY, _tex);
        Native.glTexImage3D(GL_TEXTURE_2D_ARRAY, 0, (int)GL_DEPTH_COMPONENT16, Size, Size, layers, 0, GL_DEPTH_COMPONENT, GL_UNSIGNED_SHORT, null);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MIN_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_MAG_FILTER, (int)GL_LINEAR);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_S, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_WRAP_T, (int)GL_CLAMP_TO_EDGE);
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_COMPARE_MODE, (int)GL_COMPARE_REF_TO_TEXTURE);
        // (a point is lit while it is no farther than the map holds, the way stored depth runs)
        Native.glTexParameteri(GL_TEXTURE_2D_ARRAY, GL_TEXTURE_COMPARE_FUNC, (int)(RenderCaps.ReversedDepth ? GL_GEQUAL : GL_LEQUAL));
        Native.glActiveTexture(GL_TEXTURE0);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, _fbo);
        Native.glFramebufferTextureLayer(GL_FRAMEBUFFER, GL_DEPTH_ATTACHMENT, _tex, 0, 0);
        var status = Native.glCheckFramebufferStatus(GL_FRAMEBUFFER);
        Native.glBindFramebuffer(GL_FRAMEBUFFER, Renderer.MainFbo);
        (_size, _layers) = (Size, layers);
        if (status != GL_FRAMEBUFFER_COMPLETE)
        {
            _broken = true;
            Console.WriteLine($"[shadows] lamp shadows off: the maps' framebuffer is incomplete (0x{status:x})");
            return false;
        }
        Console.WriteLine($"[shadows] lamp shadows ready: {layers / 6} lamps, faces of {Size} x {Size}, texture unit {Unit}");
        return true;
    }
}
