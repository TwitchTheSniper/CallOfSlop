using Brutal.ImGuiApi;
using Brutal.Numerics;

namespace CallOfSlop;

/// <summary>
/// The Reactor Designer (Sean 2026-12-02: "its own reactor design screen and hand building"; the "Modular Ship Reactors" page): a
/// reactor stack drawn from the modular kit's pieces (ReactorKitParts.cs), laid out as the Weapon Designer is. On the left the bore and
/// the seven pieces, dragged onto the stack (or double-clicked onto its front); in the middle the stack in 3D (WeaponPreview, built only
/// when the design changes) and under it the stack as a strip of pieces from back to front, each as long as the piece, where a piece
/// is dragged to a new place or taken off with a right click; on the right what it gives, the three sums with the one that holds it
/// back marked, fuel and heat at full, the Hull Radiators that shed it, length and mass, hints, and the order to weld it by hand.
/// Keep puts it in the player's blueprints (a held spawn in Creative); Send to works (at a console) sends it to the nearest Building
/// Station. Undo and Redo step back through every change. Self-contained: Sean may later make it a Ship Designer tab or a pop-out
/// opened from a placed piece, which is how it opens from a stack in the world already (Program.SandboxReactorDesigner.cs).
/// </summary>
public sealed partial class Ui
{
    public bool ReactorDesignerOpen { get; private set; }

    /// <summary>The blueprint Send to works asked for (its name, text and how many): Program sends it and sets it back to null.</summary>
    public (string Name, string Text, int Count)? ReactorDesignerSendAsk;

    private ReactorDesign _rd = RdFresh();
    private ReactorDesignCheck.Result? _rdCheck;
    private ImInputString? _rdName;
    private int _rdCount = 1;
    private bool _rdCanSend;
    private List<ReactorDesign>? _rdKept;
    private string _rdSaid = "";

    private static ReactorDesign RdFresh()
    {
        var d = ReactorDesign.Starts[0].Copy();
        d.Name = "My Reactor";
        return d;
    }

    /// <summary>Opens the designer: on <paramref name="stack"/> (a stack read from the world) or the design last drawn; Send only at a console.</summary>
    public void OpenReactorDesigner(ReactorDesign? stack, bool canSend, string? why)
    {
        RdDragCancel();
        if (stack != null)
        {
            RdCommit(force: true);
            if (_rdBase != null)
                _rdUndo.Add(_rdBase);
            _rd = stack;
            _rdBase = _rd.Copy();
        }
        _rdBase ??= _rd.Copy();
        ReactorDesignerOpen = true;
        ReactorDesignerSendAsk = null;
        _rdCanSend = canSend;
        _rdKept = null;
        _rdCheck = null;
        _rdSaid = stack != null ? "This is the stack you looked at, read from its welds. Keep it to build it again." : why != null ? $"That stack can't be drawn here: {why}." : "";
        _rdName ??= new ImInputString(ReactorDesign.MaxName + 1);
        ImGuiSafe.SetInput(_rdName, _rd.Name);
    }

    public void CloseReactorDesigner()
    {
        ReactorDesignerOpen = false;
        _rdKept = null;
        RdDragCancel();
        WeaponPreview.Forget();
    }

    /// <summary>The designer (between NewFrame and Render). True while it stays open.</summary>
    public bool DrawReactorDesigner()
    {
        if (!ReactorDesignerOpen)
            return false;
        var open = true;
        var vp = ImGui.GetMainViewport();
        ImGui.SetNextWindowPos(new float2(vp.WorkPos.X + vp.WorkSize.X * 0.5f, vp.WorkPos.Y + vp.WorkSize.Y * 0.5f), ImGuiCond.Appearing, new float2(0.5f, 0.5f));
        ImGui.SetNextWindowSize(new float2(MathF.Min(1320 * _scale, vp.WorkSize.X * 0.95f), MathF.Min(780 * _scale, vp.WorkSize.Y * 0.9f)), ImGuiCond.Appearing);
        ImGui.SetNextWindowBgAlpha(0.97f);
        if (ImGui.Begin("Reactor Designer###reactordesigner"u8, ref open, ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoCollapse))
        {
            ImGui.PushFont(FontHead, 22);
            ImGui.TextColored(ThText, "REACTOR DESIGNER"u8);
            ImGui.PopFont();
            ImGui.SameLine();
            ImGui.TextColored(ThDim, "a reactor stack from the modular kit"u8);
            ImGui.Separator();
            RdToolbar();
            var r = _rdCheck ??= ReactorDesignCheck.Run(_rd);
            var avail = ImGui.GetContentRegionAvail();
            if (ImGui.BeginChild("##rdpieces"u8, new float2(avail.X * 0.24f, 0), ImGuiChildFlags.Borders))
                RdPieces();
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##rdmid"u8, new float2(avail.X * 0.44f, 0), ImGuiChildFlags.None))
                RdCentre(r);
            ImGui.EndChild();
            ImGui.SameLine();
            if (ImGui.BeginChild("##rdright"u8, default, ImGuiChildFlags.None))
                RdNumbers(_rdCheck ??= ReactorDesignCheck.Run(_rd));
            ImGui.EndChild();
            RdDragUpdate();
            RdShortcuts();
            RdCommit();
        }
        ImGui.End();
        if (!open)
            CloseReactorDesigner();
        return ReactorDesignerOpen;
    }

    // ---- The toolbar -----------------------------------------------------------------------------------------------------------------

    private void RdToolbar()
    {
        ImGui.BeginDisabled(_rdUndo.Count == 0 && !_rdPending);
        if (ImGui.Button("Undo##rd"u8))
            RdUndo(false);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Steps back one change. Key: Ctrl+Z"u8);
        ImGui.SameLine();
        ImGui.BeginDisabled(_rdRedo.Count == 0);
        if (ImGui.Button("Redo##rd"u8))
            RdUndo(true);
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGui.SetTooltip("Does again what Undo took back. Key: Ctrl+Y"u8);
        ImGui.SameLine();
        if (ImGui.Button("Start from...##rd"u8))
        {
            _rdKept = null;
            ImGui.OpenPopup("##rdstart"u8);
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Take up a ready stack or one of your kept ones (Undo goes back to this one)."u8);
        if (ImGui.BeginPopup("##rdstart"u8))
        {
            RdStartList();
            ImGui.EndPopup();
        }
        ImGui.SameLine();
        if (ImGui.Button("Clear##rd"u8))
        {
            _rd.Pieces.Clear();
            RdChanged();
            _rdSaid = "Cleared (Undo puts it back).";
        }
        ImGui.SameLine();
        _rdName ??= new ImInputString(ReactorDesign.MaxName + 1);
        ImGui.SetNextItemWidth(MathF.Max(120 * _scale, ImGui.GetContentRegionAvail().X));
        if (ImGui.InputTextWithHint("##rdname"u8, "Design name"u8, _rdName))
        {
            _rd.Name = ImGuiSafe.Text(_rdName).Trim();
            RdChanged(numbers: false);
        }
    }

    private void RdStartList()
    {
        _rdKept ??= RdKeptList();
        var n = 0;
        foreach (var s in ReactorDesign.Starts)
        {
            ImGui.PushID(n++);
            if (ImGui.Selectable(s.Name))
            {
                var d = s.Copy();
                d.Name = "My " + s.Name;
                RdUse(d);
            }
            ImGui.PopID();
            ImGui.SameLine();
            ImGui.TextColored(ThDim, "ready"u8);
        }
        foreach (var d in _rdKept)
        {
            ImGui.PushID(n++);
            if (ImGui.Selectable(d.Name))
                RdUse(d.Copy());
            ImGui.PopID();
            ImGui.SameLine();
            ImGui.TextColored(ThDim, "my blueprints"u8);
        }
    }

    /// <summary>The player's blueprints the designer wrote (their description carries ReactorDesign.Marker), read back from their steps.</summary>
    private static List<ReactorDesign> RdKeptList()
    {
        var list = new List<ReactorDesign>();
        foreach (var e in PlayerBlueprints.List())
        {
            try
            {
                var text = File.ReadAllText(e.File);
                if (!text.Contains(ReactorDesign.Marker, StringComparison.Ordinal))
                    continue;
                if (ReactorDesign.FromText(text, out var why) is { } d)
                {
                    d.Name = e.Name;
                    list.Add(d);
                }
                else
                    Console.WriteLine($"[reactor designer] {e.File}: {why}, not listed");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"[reactor designer] {e.File} not read: {ex.Message}");
            }
        }
        list.Sort((a, b) => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase));
        return list;
    }

    private void RdUse(ReactorDesign d)
    {
        _rd = d;
        RdChanged();
        if (_rdName != null)
            ImGuiSafe.SetInput(_rdName, _rd.Name);
        _rdSaid = $"Took up {d.Name}.";
    }

    // ---- The pieces --------------------------------------------------------------------------------------------------------------------

    private static readonly string[] RdShort = ["", "Core", "Dome", "Inj", "Turb", "Alt", "Conv", "Exch", "Scram", "Coll"];

    /// <summary>Each kind's colour on the strip: what it does (heat made, closed, fed, turned, shed).</summary>
    private static ImColor8 RdColour(ReactorPiece k, byte a = 255) => k switch
    {
        ReactorPiece.Core => new ImColor8(214, 98, 58, a),
        ReactorPiece.Dome => new ImColor8(120, 128, 136, a),
        ReactorPiece.Injector => new ImColor8(214, 170, 60, a),
        ReactorPiece.Turbine => new ImColor8(70, 130, 200, a),
        ReactorPiece.Alternator => new ImColor8(90, 160, 220, a),
        ReactorPiece.Converter => new ImColor8(150, 110, 200, a),
        ReactorPiece.ScramValve => new ImColor8(200, 60, 60, a),
        ReactorPiece.Collar => new ImColor8(170, 150, 110, a),
        _ => new ImColor8(70, 190, 170, a),
    };

    private static string RdJob(ReactorPiece k, float rating) => k switch
    {
        ReactorPiece.Core => $"makes {rating:0.##} MW of heat",
        ReactorPiece.Dome => "closes a core's end",
        ReactorPiece.Injector => "feeds the cores fuel (every stack needs one)",
        ReactorPiece.Turbine => $"turns {rating:0.##} MW on a shaft (with an Alternator)",
        ReactorPiece.Alternator => $"makes {rating:0.##} MW from a turbine's shaft",
        ReactorPiece.Converter => $"turns {rating:0.##} MW at once, no shaft",
        ReactorPiece.ScramValve => "a hit core relights in 30 s, not from cold; stops a critical one",
        ReactorPiece.Collar => "its Force relight runs a hurt core anyway",
        _ => $"carries {rating:0.##} MW into the heat loop",
    };

    private void RdPieces()
    {
        ImGui.TextColored(ThAmber, "BORE"u8);
        foreach (var b in ReactorDesign.Bores)
        {
            ImGui.SameLine();
            ImGui.PushID(b);
            if (ImGui.RadioButton($"{b} ({ReactorDesign.BoreOf(b):0.0} m)", _rd.Bore == b) && _rd.Bore != b)
            {
                _rd.Bore = b;
                RdChanged();
                _rdSaid = $"Bore {b}: every piece is {ReactorDesign.BoreOf(b):0.0} m across. Ratings go with the bore cubed.";
            }
            ImGui.PopID();
        }
        if (ImGui.IsItemHovered())
            ImGui.SetTooltip("Pieces of one stack share a bore: they only weld to pieces of their own size."u8);
        ImGui.Separator();
        ImGui.TextColored(ThAmber, "PIECES"u8);
        ImGuiSafe.TextColoredWrapped(ThDim, "Drag a piece onto the stack below the picture, or double-click it to add it at the front.");
        SandboxTiles.WantFew(); // (the pieces' pictures, made over a few frames if they aren't yet)
        var dl = ImGui.GetWindowDrawList();
        var rowH = 52 * _scale;
        var bore = ReactorDesign.BoreOf(_rd.Bore);
        foreach (var k in ReactorDesign.Kinds)
        {
            var def = ConstructParts.Find(_rd.PartName(k));
            ImGui.PushID((int)k);
            var at = ImGui.GetCursorScreenPos();
            var w = ImGui.GetContentRegionAvail().X;
            ImGui.InvisibleButton("##rdrow"u8, new float2(w, rowH));
            var hot = ImGui.IsItemHovered();
            if (ImGui.IsItemActivated())
                RdDragArm(k, -1);
            if (hot && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                RdInsert(k, RdFrontGap());
            dl.AddRectFilled(at, at + new float2(w, rowH - 4 * _scale), hot ? new ImColor8(37, 50, 63, 255) : new ImColor8(27, 36, 45, 255), 4 * _scale);
            dl.AddRectFilled(at, at + new float2(4 * _scale, rowH - 4 * _scale), RdColour(k), 2 * _scale);
            WdPieceIcon(dl, def?.Id ?? ConstructParts.None, at + new float2(8 * _scale, 3 * _scale), at + new float2(52 * _scale, rowH - 7 * _scale), def == null);
            DlText(dl, at + new float2(58 * _scale, 5 * _scale), White8, ReactorDesign.KindName(k));
            var sub = $"{RdJob(k, def?.ReactorRating ?? 0)}; {ReactorDesign.KindLength(k) * bore:0.0#} m, {(def?.Mass ?? 0):#,0} kg";
            dl.PushClipRect(at, at + new float2(w, rowH), true);
            DlText(dl, at + new float2(58 * _scale, 25 * _scale), new ImColor8(142, 158, 169, 255), sub);
            dl.PopClipRect();
            if (hot && !_rdDragging)
                ImGuiSafe.SetTooltip($"{_rd.PartName(k)}: {sub}.");
            ImGui.PopID();
        }
    }

    /// <summary>Where a piece added "at the front" goes: the end, or before an End Dome that closes the front.</summary>
    private int RdFrontGap() => _rd.Pieces.Count > 1 && _rd.Pieces[^1] == ReactorPiece.Dome ? _rd.Pieces.Count - 1 : _rd.Pieces.Count;

    private void RdInsert(ReactorPiece k, int at)
    {
        if (_rd.Pieces.Count >= ConstructReactor.MaxPieces)
        {
            _rdSaid = $"A stack takes at most {ConstructReactor.MaxPieces} pieces.";
            return;
        }
        _rd.Pieces.Insert(Math.Clamp(at, 0, _rd.Pieces.Count), k);
        RdChanged();
        _rdSaid = $"Added the {ReactorDesign.KindName(k)}.";
    }

    private void RdRemove(int i)
    {
        if (i < 0 || i >= _rd.Pieces.Count)
            return;
        var k = _rd.Pieces[i];
        _rd.Pieces.RemoveAt(i);
        RdChanged();
        _rdSaid = $"Took off the {ReactorDesign.KindName(k)} (Undo puts it back).";
    }

    // ---- The picture and the strip ----------------------------------------------------------------------------------------------------

    private float2 _rdViewMin, _rdViewMax, _rdStripMin, _rdStripMax;
    private readonly float[] _rdChipX0 = new float[ConstructReactor.MaxPieces + 2], _rdChipX1 = new float[ConstructReactor.MaxPieces + 2];
    private int _rdChips;

    private void RdCentre(ReactorDesignCheck.Result r)
    {
        var stripH = 104 * _scale;
        var h = MathF.Max(180 * _scale, ImGui.GetContentRegionAvail().Y - stripH);
        RdPreview(r, h);
        RdStrip(stripH - 8 * _scale);
    }

    private void RdPreview(ReactorDesignCheck.Result key, float h)
    {
        var w = ImGui.GetContentRegionAvail().X;
        if (w < 40)
            return;
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##rdpreview"u8, new float2(w, h), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        var hot = ImGui.IsItemHovered();
        var p1 = new float2(at.X + w, at.Y + h);
        (_rdViewMin, _rdViewMax) = (at, p1);
        var io = ImGui.GetIO();
        var dl = ImGui.GetWindowDrawList();
        var bg = WeaponPreview.Backdrop;
        dl.AddRectFilled(at, p1, new ImColor8((byte)(bg.X * 255), (byte)(bg.Y * 255), (byte)(bg.Z * 255), 255), 3 * _scale);
        string? why = null;
        var tex = _rd.Pieces.Count > 0 ? WeaponPreview.Show(_rd, key, out why) : 0;
        var texAspect = WeaponPreview.Width / (float)WeaponPreview.Height;
        float u = 1, v = 1;
        if (w / h > texAspect)
            v = texAspect / (w / h);
        else
            u = w / h / texAspect;
        if (tex != 0)
            dl.AddImage(new ImTextureRef { _TexID = new ImTextureID((nint)tex) }, at, p1,
                new float2(0.5f - u * 0.5f, 0.5f + v * 0.5f), new float2(0.5f + u * 0.5f, 0.5f - v * 0.5f), new ImColor8(255, 255, 255, 255));
        else
        {
            dl.PushClipRect(at, p1, true);
            dl.AddText(new float2(at.X + 8 * _scale, at.Y + 8 * _scale), new ImColor8(150, 160, 170, 255),
                _rd.Pieces.Count == 0 ? "Drag pieces onto the strip below to start a stack." : why ?? "");
            dl.PopClipRect();
        }
        if (!_rdDragging && !_rdDragArmed)
        {
            if (hot && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                WeaponPreview.Turn(0, 0, 0, reset: true);
            if (ImGui.IsItemActive() && ImGui.IsMouseDragging(ImGuiMouseButton.Left, 0))
                WeaponPreview.Turn(io.MouseDelta.X * 0.01f, io.MouseDelta.Y * 0.01f, 0);
        }
        if (hot && io.MouseWheel != 0)
        {
            ImGui.SetItemKeyOwner(ImGuiKey.MouseWheelY);
            WeaponPreview.Turn(0, 0, io.MouseWheel);
        }
        if (_rdDragging && RdIn(_rdViewMin, _rdViewMax, ImGui.GetMousePos()))
            dl.AddRect(at, p1, new ImColor8(96, 225, 120, 255), 3 * _scale, 0, 2 * _scale);
        else if (hot)
            dl.AddRect(at, p1, new ImColor8(90, 110, 125, 255), 3 * _scale);
        DlText(dl, new float2(at.X + 10 * _scale, p1.Y - 22 * _scale), new ImColor8(120, 122, 132, 255), "drag: turn - wheel: zoom - double-click: reset the view");
        ImGui.Spacing();
    }

    private static bool RdIn(float2 min, float2 max, float2 m) => m.X >= min.X && m.Y >= min.Y && m.X <= max.X && m.Y <= max.Y;

    /// <summary>The stack as a strip from back to front, each piece as long as it is (scaled down to fit), with the gap a drag would drop into.</summary>
    private void RdStrip(float h)
    {
        var w = ImGui.GetContentRegionAvail().X;
        var at = ImGui.GetCursorScreenPos();
        ImGui.InvisibleButton("##rdstrip"u8, new float2(w, h), ImGuiButtonFlags.MouseButtonLeft | ImGuiButtonFlags.MouseButtonRight);
        var hot = ImGui.IsItemHovered();
        var p1 = at + new float2(w, h);
        (_rdStripMin, _rdStripMax) = (at, p1);
        var dl = ImGui.GetWindowDrawList();
        var mouse = ImGui.GetMousePos();
        dl.AddRectFilled(at, p1, new ImColor8(13, 18, 23, 255), 3 * _scale);
        DlText(dl, at + new float2(8 * _scale, 4 * _scale), new ImColor8(142, 158, 169, 255), "BACK");
        var frontLabel = "FRONT";
        DlText(dl, new float2(p1.X - 48 * _scale, at.Y + 4 * _scale), new ImColor8(142, 158, 169, 255), frontLabel);
        var n = _rd.Pieces.Count;
        var y0 = at.Y + 24 * _scale;
        var y1 = p1.Y - 22 * _scale;
        var pad = 10 * _scale;
        var gap = 3 * _scale;
        // Lengths to scale, a short piece at least wide enough to name.
        var total = 0f;
        foreach (var k in _rd.Pieces)
            total += (float)ReactorDesign.KindLength(k);
        var room = w - 2 * pad - gap * Math.Max(0, n - 1);
        var perLen = total > 0 ? MathF.Min(room / total, 90 * _scale) : 0;
        var x = at.X + pad;
        _rdChips = n;
        var hoverChip = -1;
        for (var i = 0; i < n; i++)
        {
            var cw = MathF.Max(26 * _scale, (float)ReactorDesign.KindLength(_rd.Pieces[i]) * perLen);
            _rdChipX0[i] = x;
            _rdChipX1[i] = x + cw;
            x += cw + gap;
            if (hot && mouse.X >= _rdChipX0[i] && mouse.X <= _rdChipX1[i] && mouse.Y >= y0 && mouse.Y <= y1)
                hoverChip = i;
        }
        var dropAt = _rdDragging && RdIn(at, p1, mouse) ? RdGapAt(mouse.X) : -1;
        for (var i = 0; i < n; i++)
        {
            var k = _rd.Pieces[i];
            var moving = _rdDragging && _rdDragFrom == i;
            var a0 = new float2(_rdChipX0[i], y0);
            var a1 = new float2(_rdChipX1[i], y1);
            dl.AddRectFilled(a0, a1, RdColour(k, (byte)(moving ? 70 : 230)), 4 * _scale);
            if (i == hoverChip && !_rdDragging)
                dl.AddRect(a0, a1, White8, 4 * _scale, 0, 2 * _scale);
            dl.PushClipRect(a0, a1, true);
            DlText(dl, a0 + new float2(4 * _scale, (y1 - y0) * 0.5f - 8 * _scale), new ImColor8(12, 16, 20, 255), (int)k < RdShort.Length ? RdShort[(int)k] : "");
            dl.PopClipRect();
        }
        if (dropAt >= 0)
        {
            var gx = dropAt == 0 ? at.X + pad - gap : dropAt >= n ? (n > 0 ? _rdChipX1[n - 1] + gap * 0.5f : at.X + pad) : (_rdChipX1[dropAt - 1] + _rdChipX0[dropAt]) * 0.5f;
            dl.AddRectFilled(new float2(gx - 2 * _scale, y0 - 6 * _scale), new float2(gx + 2 * _scale, y1 + 6 * _scale), new ImColor8(96, 225, 120, 255), 2 * _scale);
        }
        var foot = n == 0 ? "empty: drag pieces here" : $"{n} of {ConstructReactor.MaxPieces} pieces - drag a piece to move it - right-click: take it off";
        DlText(dl, new float2(at.X + 8 * _scale, p1.Y - 19 * _scale), new ImColor8(120, 122, 132, 255), foot);
        if (hoverChip >= 0 && !_rdDragging && !_rdDragArmed)
        {
            var k = _rd.Pieces[hoverChip];
            ImGuiSafe.SetTooltip($"{_rd.PartName(k)} ({hoverChip + 1} from the back): {RdJob(k, ConstructParts.Find(_rd.PartName(k))?.ReactorRating ?? 0)}. Drag to move it; right-click or double-click to take it off.");
            if (ImGui.IsMouseClicked(ImGuiMouseButton.Right) || ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                RdRemove(hoverChip);
            else if (ImGui.IsItemActivated())
                RdDragArm(k, hoverChip);
        }
        if (hot)
            dl.AddRect(at, p1, new ImColor8(90, 110, 125, 255), 3 * _scale);
    }

    /// <summary>The gap a drop at screen x goes into: before the first piece whose middle is right of x.</summary>
    private int RdGapAt(float x)
    {
        for (var i = 0; i < _rdChips; i++)
            if (x < (_rdChipX0[i] + _rdChipX1[i]) * 0.5f)
                return i;
        return _rdChips;
    }

    // ---- Dragging ------------------------------------------------------------------------------------------------------------------------

    private ReactorPiece _rdDragKind;
    private int _rdDragFrom = -1; // (a piece moved along the strip; -1: a new one from the list)
    private bool _rdDragArmed, _rdDragging;
    private float2 _rdDragStart;

    private void RdDragArm(ReactorPiece k, int from)
    {
        _rdDragKind = k;
        _rdDragFrom = from;
        _rdDragArmed = true;
        _rdDragging = false;
        _rdDragStart = ImGui.GetMousePos();
    }

    private void RdDragCancel()
    {
        _rdDragArmed = _rdDragging = false;
        _rdDragFrom = -1;
    }

    /// <summary>After the columns: start the drag past a few pixels; let go on the strip to drop into its gap, on the picture to add at the front.</summary>
    private void RdDragUpdate()
    {
        var mouse = ImGui.GetMousePos();
        if (_rdDragArmed && !_rdDragging)
        {
            var d = mouse - _rdDragStart;
            if (ImGui.IsMouseDown(ImGuiMouseButton.Left) && d.X * d.X + d.Y * d.Y > 36 * _scale * _scale)
                _rdDragging = true;
            else if (!ImGui.IsMouseDown(ImGuiMouseButton.Left))
                RdDragCancel();
        }
        if (!_rdDragging)
            return;
        var fg = ImGui.GetForegroundDrawList();
        var at = mouse + new float2(12 * _scale, 8 * _scale);
        fg.AddRectFilled(at, at + new float2(150 * _scale, 26 * _scale), new ImColor8(23, 26, 31, 235), 4 * _scale);
        fg.AddRectFilled(at, at + new float2(6 * _scale, 26 * _scale), RdColour(_rdDragKind), 2 * _scale);
        DlText(fg, at + new float2(12 * _scale, 5 * _scale), White8, ReactorDesign.KindName(_rdDragKind));
        if (ImGui.IsMouseDown(ImGuiMouseButton.Left))
            return;
        var kind = _rdDragKind;
        var from = _rdDragFrom;
        RdDragCancel();
        int to;
        if (RdIn(_rdStripMin, _rdStripMax, mouse))
            to = RdGapAt(mouse.X);
        else if (RdIn(_rdViewMin, _rdViewMax, mouse))
            to = from >= 0 ? -1 : RdFrontGap();
        else
            to = -1;
        if (to < 0)
            return;
        if (from >= 0)
        {
            if (from >= _rd.Pieces.Count || to == from || to == from + 1)
                return;
            _rd.Pieces.RemoveAt(from);
            _rd.Pieces.Insert(to > from ? to - 1 : to, kind);
            RdChanged();
            _rdSaid = $"Moved the {ReactorDesign.KindName(kind)}.";
        }
        else
            RdInsert(kind, to);
    }

    // ---- The numbers ---------------------------------------------------------------------------------------------------------------

    private void RdNumbers(ReactorDesignCheck.Result r)
    {
        var s = r.Stack;
        ImGui.TextColored(ThAmber, "WHAT IT GIVES"u8);
        ImGui.PushFont(FontHead, 30);
        if (r.Refused != null)
            ImGuiSafe.TextColoredWrapped(ThBad, r.Refused);
        else if (s.Why != 0)
            ImGuiSafe.TextColoredWrapped(ThBad, $"Can't light: {ConstructReactor.Whys[s.Why]}");
        else
            ImGuiSafe.TextColored(ThGood, $"{s.Rated:0.##} MW");
        ImGui.PopFont();
        if (r.Refused == null)
        {
            ImGuiSafe.TextColoredWrapped(ThDim, "The least of what its cores make, its converters turn and its exchangers carry:");
            var top = MathF.Max(0.01f, MathF.Max(s.Make, MathF.Max(s.Turn, s.Carry)));
            var held = MathF.Min(s.Make, MathF.Min(s.Turn, s.Carry)) * 1.0005f + 1e-4f; // (every sum at the least holds it: a tie marks both)
            RdBar("Makes", s.Make, top, r.Ok && s.Make <= held, "Core Segments: the heat it burns");
            RdBar("Turns", s.Turn, top, r.Ok && s.Turn <= held, "Turbine with Alternator, or Direct Converters: heat to power");
            RdBar(s.OnLoop ? "Carries" : "Sheds", s.Carry, top, r.Ok && s.Carry <= held, s.OnLoop ? "Reactor Exchangers: heat into the ship's heat loop" : "No exchanger: it sheds a tenth of its cores' heat by itself");
            ImGui.Spacing();
            ImGui.TextColored(ThAmber, "AT FULL"u8);
            ImGuiSafe.TextColored(ThText, $"Fuel: {r.FuelLps:0.###} L/s ({r.FuelLps * 3600:#,0} L an hour), piped to the Injector's Fuel in");
            if (r.HeatMw > 0)
                ImGuiSafe.TextColoredWrapped(ThText, $"Heat: {r.HeatMw:0.##} MW into the loop; {r.Radiators} Hull Radiator{(r.Radiators == 1 ? "" : "s")} shed it in space (twice as much in air)");
            ImGuiSafe.TextColored(ThText, s.Spool >= ConstructReactor.TurbineSpool ? $"Spools to full in about {s.Spool:0} s (a turbine)" : "Follows the load at once (no turbine)");
            ImGuiSafe.TextColored(ThText, $"Length {r.LengthM:0.0#} m, {ReactorDesign.BoreOf(_rd.Bore):0.0} m across, {r.MassKg:#,0} kg");
            foreach (var note in r.Notes)
                ImGuiSafe.TextColoredWrapped(ThWarn, note);
        }
        else
            ImGuiSafe.TextColored(ThText, $"Length {r.LengthM:0.0#} m, {r.MassKg:#,0} kg");
        ImGui.Separator();
        ImGui.TextColored(ThAmber, "BUILD IT"u8);
        if (_rd.Pieces.Count > 0)
            ImGuiSafe.TextColoredWrapped(ThDim, $"By hand: weld the {_rd.Bore} pieces in this order, each one's back to the last one's front: {string.Join(", ", _rd.Pieces.Select(ReactorDesign.KindName))}. Then pipe fuel to the Injector and wire the stack into the ship.");
        var keepWhy = _rd.Refusal();
        ImGui.BeginDisabled(keepWhy != null);
        if (ImGui.Button("Keep in my blueprints##rd"u8))
            RdKeep();
        ImGui.EndDisabled();
        if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
            ImGuiSafe.SetTooltip(keepWhy != null ? $"Not yet: {keepWhy}." : "Writes it to your blueprints: placed as a held spawn in Creative, and listed under Start from here.");
        if (_rdCanSend)
        {
            ImGui.SameLine();
            ImGui.SetNextItemWidth(90 * _scale);
            ImGui.InputInt("##rdcount"u8, ref _rdCount);
            _rdCount = Math.Clamp(_rdCount, 1, Game.PlanMost);
            ImGui.SameLine();
            var sendWhy = !r.Ok ? r.Refused ?? ConstructReactor.Whys[s.Why] : _rd.SendRefusal();
            ImGui.BeginDisabled(sendWhy != null);
            if (PrimaryButton("Send to works"u8))
            {
                ReactorDesignerSendAsk = (_rd.Name, _rd.Text(), _rdCount);
                _rdSaid = $"Sent {_rdCount} x {_rd.Name} to the nearest Building Station that takes it.";
            }
            ImGui.EndDisabled();
            if (ImGui.IsItemHovered(ImGuiHoveredFlags.AllowWhenDisabled))
                ImGuiSafe.SetTooltip(sendWhy != null ? $"Not yet: {sendWhy}." : "Sends its blueprint to the nearest free, powered Building Station that takes it.");
        }
        else
            ImGuiSafe.TextColoredWrapped(ThDim, "Send to works from a Reactor Designer Console.");
        if (_rdSaid.Length > 0)
            ImGuiSafe.TextColoredWrapped(ThDim, _rdSaid);
    }

    private void RdBar(string label, float v, float top, bool least, string tip)
    {
        var dl = ImGui.GetWindowDrawList();
        var at = ImGui.GetCursorScreenPos();
        var w = ImGui.GetContentRegionAvail().X;
        var h = 22 * _scale;
        ImGui.Dummy(new float2(w, h + 3 * _scale));
        if (ImGui.IsItemHovered())
            ImGuiSafe.SetTooltip(least ? tip + ". This is what holds it back." : tip + ".");
        var lw = 70 * _scale;
        DlText(dl, at + new float2(0, 3 * _scale), least ? new ImColor8(242, 153, 46, 255) : new ImColor8(232, 239, 245, 255), label);
        var b0 = at + new float2(lw, 0);
        var b1 = at + new float2(w - 80 * _scale, h);
        dl.AddRectFilled(b0, b1, new ImColor8(13, 18, 23, 255), 3 * _scale);
        var fill = Math.Clamp(v / top, 0, 1);
        if (fill > 0)
            dl.AddRectFilled(b0, new float2(b0.X + (b1.X - b0.X) * fill, b1.Y), least ? new ImColor8(242, 153, 46, 255) : new ImColor8(43, 112, 138, 255), 3 * _scale);
        DlText(dl, new float2(b1.X + 8 * _scale, at.Y + 3 * _scale), White8, $"{v:0.##} MW");
    }

    private void RdKeep()
    {
        if (_rd.Refusal() is { } why)
        {
            _rdSaid = $"Not kept: {why}.";
            return;
        }
        if (PlayerBlueprints.Exists(_rd.Name))
        {
            try
            {
                if (!File.ReadAllText(PlayerBlueprints.PathOf(_rd.Name)).Contains(ReactorDesign.Marker, StringComparison.Ordinal))
                {
                    _rdSaid = $"Not kept: one of your blueprints is already named {_rd.Name}, and it isn't a reactor stack. Give this one another name.";
                    return;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _rdSaid = $"Not kept: {ex.Message}";
                return;
            }
        }
        var err = PlayerBlueprints.Write(_rd.Name, _rd.Text());
        Console.WriteLine(err == null ? $"[reactor designer] kept \"{_rd.Name}\"" : $"[reactor designer] \"{_rd.Name}\" not written: {err}");
        _rdSaid = err == null ? $"Kept {_rd.Name} in your blueprints." : $"It couldn't be written: {err}.";
        _rdKept = null;
    }

    // ---- Undo and Redo ---------------------------------------------------------------------------------------------------------------

    private const int RdUndoMost = 64;
    private readonly List<ReactorDesign> _rdUndo = [], _rdRedo = [];
    private ReactorDesign? _rdBase;
    private bool _rdPending;

    private void RdChanged(bool numbers = true)
    {
        if (numbers)
            _rdCheck = null;
        _rdPending = true;
    }

    private void RdCommit(bool force = false)
    {
        if (!_rdPending || !force && ImGui.IsAnyItemActive() && !_rdDragging)
            return;
        _rdPending = false;
        if (_rdBase != null)
        {
            _rdUndo.Add(_rdBase);
            if (_rdUndo.Count > RdUndoMost)
                _rdUndo.RemoveAt(0);
        }
        _rdRedo.Clear();
        _rdBase = _rd.Copy();
    }

    private void RdUndo(bool redo)
    {
        RdCommit(force: true);
        var from = redo ? _rdRedo : _rdUndo;
        if (from.Count == 0)
            return;
        (redo ? _rdUndo : _rdRedo).Add(_rd.Copy());
        _rd = from[^1];
        from.RemoveAt(from.Count - 1);
        _rdBase = _rd.Copy();
        _rdCheck = null;
        _rdSaid = redo ? "Redone." : "Undone.";
        if (_rdName != null)
            ImGuiSafe.SetInput(_rdName, _rd.Name);
        RdDragCancel();
    }

    private void RdShortcuts()
    {
        var io = ImGui.GetIO();
        if (io.WantTextInput || !io.KeyCtrl || !ImGui.IsWindowFocused(ImGuiFocusedFlags.RootAndChildWindows))
            return;
        if (ImGui.IsKeyPressed(ImGuiKey.Z, false))
            RdUndo(io.KeyShift);
        else if (ImGui.IsKeyPressed(ImGuiKey.Y, false))
            RdUndo(true);
    }
}
