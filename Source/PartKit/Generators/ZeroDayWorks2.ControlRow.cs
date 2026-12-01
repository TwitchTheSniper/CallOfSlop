using System.Numerics;
using CallOfSlop.VehicleKit;

namespace CallOfSlop.PartKit.Generators;

/// <summary>
/// The works' control row (Sean, 2026-11-26: "all of the line consoles for this entire factory are sitting next to each other in a line,
/// so I can just walk through them all and see the status of the entire factory", on the open floor by the west gensets he showed; the gensets went to one Works Generator at the back on 2026-12-01). Every
/// Line Console stands in one row there instead of where the layout puts it, screens east to a walk beside the row; its
/// cables (the Extruder's Run, a station's Orders, the presses' and ovens' Runs) are worked out from where the layout puts it, as before,
/// and run from the row. After the Line Consoles, one Station Console a Building Station, its watch link to that station
/// (ConstructStationConsole.cs), in the order the consoles number the stations (Station 1 first). Last, past one more gap, the works'
/// Planner Console (Sean, 2026-11-30: "add the planner console into the 0-day works"), its watch output linked to every desk in the row,
/// so the whole works is its network and the planner plans it (PlannerNet.cs, WorksPlanner.cs).
/// </summary>
public sealed partial class ZeroDayWorks2
{
    private sealed partial class Script
    {
        /// <summary>The row: along z at x <see cref="RowX"/> from <see cref="RowZ0"/> southward, a desk every <see cref="RowPitch"/>.</summary>
        public const float RowX = -45f, RowZ0 = -38.5f, RowPitch = 1.5f;

        /// <summary>A gap between the Line Consoles and the Station Consoles, in slots.</summary>
        private const int RowGap = 1;

        /// <summary>The way the row's screens face: east, to the walk beside it.</summary>
        private static readonly Vector2 RowFaces = new(1, 0);

        private readonly Dictionary<(string, float, float), int> _rowSlot = new();

        private static Vector2 RowSpot(int slot) => new(RowX, RowZ0 - slot * RowPitch);

        /// <summary>The Station Consoles in the row, in its order.</summary>
        private readonly List<VPart> _stationConsoles = new();

        /// <summary>The next free slot in the row, past the Station Consoles.</summary>
        private int _rowNext;

        /// <summary>A Station Console for each Building Station, after the Line Consoles in the row, its watch link to the station over the works.</summary>
        private void StationConsoles()
        {
            var slot = _rowSlot.Count + RowGap;
            var height = 10f;
            foreach (var (at, station) in _stations.OrderBy(s => s.Core.Index)) // (in part order: the order the consoles number them, ConstructStationConsole.Number)
            {
                var spot = RowSpot(slot++);
                if (Piece("Station Console", spot, Facing(RowFaces), Station) is not { } console)
                    continue;
                _stationConsoles.Add(console);
                // (over the works at its own height, then down onto where a watch link meets the station: its bounds' middle, which on a
                // Core as big as a station's stands far off its origin)
                var from = _free.TryGetValue(console, out var cw) ? FromRest(cw.Pos) : FromRest(Live.Parts[console.Index].Pos); // (a desk welded freeform: its pose)
                var to = FromRest(ConstructRoutes.PortPoint(Live, station.Index, ConstructRoutes.WatchPort, RouteType.Data));
                try
                {
                    Link("data", console, station, ConstructRoutes.WatchName, ConstructRoutes.WatchName, Station, false, null,
                        Cut(from, V(from.X, height, from.Z), V(to.X, height, from.Z), V(to.X, height, to.Z), V(to.X, to.Y + 1, to.Z)));
                    _links++;
                }
                catch (VehicleKitException ex)
                {
                    Note($"control row: the Station Console's watch link to the Building Station at ({at.X:0}, {at.Y:0}) not laid: {ex.Message}");
                    _linkMissed++;
                }
                Note($"control row: a Station Console at ({spot.X:0.#}, {spot.Y:0.#}) watches the Building Station at ({at.X:0}, {at.Y:0})");
                height += 0.5f;
            }
            _rowNext = slot;
        }

        /// <summary>How high the Planner Console's watch links run along the back of the row, m over the floor.</summary>
        private const float PlannerWireY = 2.6f;

        /// <summary>
        /// The Planner Console at the row's south end, one more gap past the Station Consoles (its desk is 1.8 m wide, more than a slot),
        /// screen east to the walk as the rest. Its watch output goes to every Line Console in the row (each brings the machines on its Run
        /// wires, Bake Ovens and Presses with them) and every Station Console (each brings its Building Station), along the back of the row
        /// at <see cref="PlannerWireY"/>; then straight to any Building Station or Bake Oven the network still lacks, over the works.
        /// </summary>
        private void PlannerConsole()
        {
            var spot = RowSpot(_rowNext + RowGap) - new Vector2(0, RowPitch * 0.5f);
            if (Piece("Planner Console", spot, Facing(RowFaces), Station) is not { } planner)
                return;
            var from = _free.TryGetValue(planner, out var pw) ? FromRest(pw.Pos) : FromRest(Live.Parts[planner.Index].Pos);
            var back = from.X - 0.8f; // (behind the desks: their screens face east)
            var desks = (_items.TryGetValue("Line Console", out var lines) ? lines.Select(l => l.P) : []).Concat(_stationConsoles).ToList();
            var laid = 0;
            foreach (var desk in desks)
            {
                var to = _free.TryGetValue(desk, out var dw) ? FromRest(dw.Pos + Vector3.Transform(ConstructRoutes.DataPortAt(desk.Def), dw.Rot)) // (a desk welded freeform: its pose)
                    : FromRest(ConstructRoutes.PortPoint(Live, desk.Index, ConstructRoutes.WatchPort, RouteType.Data));
                if (Wire(planner, desk, Cut(from, V(back, from.Y + PlannerWireY, from.Z), V(back, from.Y + PlannerWireY, to.Z), V(to.X, to.Y + 1, to.Z))))
                    laid++;
            }
            // (anything the row's desks don't bring: over the works, above the Station Consoles' links)
            Span<int> members = stackalloc int[PlannerNet.MaxMembers];
            var n = PlannerNet.Members(Live, planner.Index, members);
            var height = 14f;
            foreach (var (at, p) in _stations.Select(s => (s.At, P: s.Core)).Concat(_labs.Where(l => l.Id is "bake-oven" or "laser-cutter").Select(l => (l.At, P: l.Core)))) // (Laser Cutters take orders only, on no console's Run wire: Sean, 2026-11-30, "Laser cutters should be included in the planner")
            {
                if (members[..n].Contains(p.Index) || !PlannerNet.Joins(Live.DefOf(p.Index)))
                    continue;
                var to = FromRest(ConstructRoutes.PortPoint(Live, p.Index, ConstructRoutes.WatchPort, RouteType.Data));
                if (Wire(planner, p, Cut(from, V(from.X, height, from.Z), V(to.X, height, from.Z), V(to.X, height, to.Z), V(to.X, to.Y + 1, to.Z))))
                {
                    laid++;
                    Note($"control row: the Planner Console links straight to the {Live.DefOf(p.Index).Name} at ({at.X:0}, {at.Y:0}), which no desk in the row brings");
                }
                height += 0.5f;
            }
            n = PlannerNet.Members(Live, planner.Index, members);
            Note($"control row: a Planner Console at ({spot.X:0.#}, {spot.Y:0.#}), {laid} watch links, {n} members in its network");
        }

        /// <summary>A watch link from the Planner Console; false (and a note) when it can't be laid.</summary>
        private bool Wire(VPart planner, VPart to, Vector3[] way)
        {
            try
            {
                Link("data", planner, to, ConstructRoutes.WatchName, ConstructRoutes.WatchName, Station, false, null, way);
                _links++;
                return true;
            }
            catch (VehicleKitException ex)
            {
                Note($"control row: the Planner Console's watch link to the {to.Name} not laid: {ex.Message}");
                _linkMissed++;
                return false;
            }
        }
    }
}
