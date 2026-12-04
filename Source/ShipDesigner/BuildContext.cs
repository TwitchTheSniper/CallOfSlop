namespace CallOfSlop.ShipDesigner;

/// <summary>
/// What one designer's scene builds are made under, and what they keep between edits (Phase 3 of the 2026-11-28 refactor plan): the mode
/// flags a command sets for one build (<see cref="Holes"/>, <see cref="Light"/>), the Room view the page is in, what the last build's
/// cladding had to do (<see cref="CladFitSize"/>, <see cref="CladCapped"/>), and the caches of meshes, checks and laid windows.
/// <para>Each <see cref="DesignSession"/> owns one and builds inside <see cref="Use"/>, so two sessions (the game's editor screen opened
/// twice, a thumbnail, a design spawned while the editor is open) never see each other's Room view or drag mode, and a session's caches go
/// with it. Code that builds outside a session (the game's <c>DesignParts</c>, the dev checks) gets its thread's own context, so a build on
/// another thread never shares a dictionary with the editor's.</para>
/// <para>These were static fields of <see cref="DesignScene"/> until 2026-11-28 (a Room view left set by the last editor carried into the
/// next one, as the game makes a new session each time the screen opens). Add a new mode or cache here, never as a static.</para>
/// </summary>
public sealed class BuildContext
{
    /// <summary>False while a piece is being dragged: its opening is cut when it is let go (Karl, 2026-11-23).</summary>
    public bool Holes = true;

    /// <summary>The piece a "preview" move drags (0: none): only its own opening is left uncut, the others' stay (Sean's PC look,
    /// 2026-12-04: with every hole left out, every window vanished while one was dragged).</summary>
    public int HoleSkip;

    /// <summary>True while a room or a piece is being dragged: the hulls' meshes are left out (the page keeps the last ones), so a drag stays quick.</summary>
    public bool Light;

    /// <summary>Room view (the page's Interior tab): only this room (and, with Connected, the rooms a door or a riser joins to it) gets
    /// its meshes (hologram, wall shell, interior); no hull, connection or piece mesh is built or sent. Null: the normal scene, whose
    /// rooms are plain holograms with no shell or interior. Set by the session's "view" op and kept until it is set again.</summary>
    public (int Room, bool Connected)? RoomView;

    /// <summary>Plan view (the Plan tab, Karl 2026-11-28): the deck looked down on. Every room on it (or running through it) gets its shell
    /// and interior as Room view's does, the hull and pieces stay, and the scene's "plan" says where the page cuts away what is above.
    /// Null: off. Set by the session's "view" op (which clears <see cref="RoomView"/>) and kept until it is set again.</summary>
    public int? Plan;

    /// <summary>Plan view's Service layer (the service network: DesignNetwork.Service.cs) is shown: the scene carries its "service" block.
    /// Set by the session's "view" op when it names it, and kept until it is set again.</summary>
    public bool Service;

    /// <summary>The last body whose cladding hit the cap (its name), for the page's log; empty when none did.</summary>
    public string CladCapped = "";

    /// <summary>The panel size the last cladding build used when it had to raise it to fit the cap; 0 when the body's own size fitted.</summary>
    public double CladFitSize;

    /// <summary>
    /// The web page's answers (Phase 3 b): keyed meshes go as base64 buffers (<see cref="DesignMesh.Write"/>), and a mesh whose key the last
    /// answer sent goes as its key alone (<see cref="Sent"/>). Off for the game's own editor and the dev checks, which read the plain form.
    /// </summary>
    public bool Deltas;

    /// <summary>The keyed meshes the last answer carried (the page holds them until the next: index.html's take).</summary>
    internal HashSet<string> Sent = [];

    // ---- the caches (DesignSceneCache.cs says what each holds and what its key is made of); each has a cap where it is filled
    internal readonly Dictionary<(int, int), (string Key, string Json)> Meshes = [];
    internal readonly Dictionary<string, (string Key, string Json)> Parts = [];
    internal (string Key, DesignScene.Check C)? Check;
    internal readonly Dictionary<int, (string Key, DesignScene.GlassLay L)> GlassLaid = [];
    internal readonly Dictionary<int, (string Key, DesignScene.CanopyLay L)> CanopyLaid = [];
    internal (string Key, List<List<DesignScene.WinMember>> G)? WinGroups; // (DesignWindowGroups: the merged windows, under all they read)
    internal readonly Dictionary<string, DesignScene.WindowLay> WinLaid = []; // (each merged panel laid, by its members; cleared with WinGroups, capped at 64)
    internal readonly Dictionary<string, (string Key, double Kg)> Kg = []; // (each piece's and connection's mass for the stats, under its mesh's key: DesignScene.Flight)
    internal (string Key, ShipNetwork N)? Network; // (the service network, under all it reads: DesignScene.Service.cs)
    internal long Made;

    [ThreadStatic] private static BuildContext? _current;

    /// <summary>The context builds on this thread run under: the session's inside its <see cref="Use"/>, else the thread's own.</summary>
    public static BuildContext Current => _current ??= new BuildContext();

    /// <summary>Builds on this thread run under this context until the scope is disposed (then the one before it again).</summary>
    public Scope Use()
    {
        var was = _current;
        _current = this;
        return new Scope(was);
    }

    public readonly struct Scope(BuildContext? was) : IDisposable
    {
        public void Dispose() => _current = was;
    }
}
