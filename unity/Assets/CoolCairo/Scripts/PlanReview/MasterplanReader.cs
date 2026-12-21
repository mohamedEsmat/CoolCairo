using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace CoolCairo
{
    // What a layer of a drawing stands for. The order is also the paint order: later covers earlier.
    public enum PlanSurface { Ignore, SiteEdge, Sand, Green, Paving, Building }

    public struct P2
    {
        public double X, Y;
        public P2(double x, double y) { X = x; Y = y; }
    }

    // One shape of the drawing: a filled area (one or more closed rings, holes by even-odd) or a line.
    public class PlanShape
    {
        public string Layer;
        public List<List<P2>> Rings = new List<List<P2>>();
        public bool Closed;
        public double Width;          // lines: drawn width, 0 when the drawing gives none
        public double HeightM;        // buildings: 0 when the drawing gives none
        public bool Spot;             // a point symbol, such as a tree
    }

    public class PlanLayer
    {
        public string Name;
        public PlanSurface Surface;
        public int Shapes;
        public double AreaM2;
    }

    // A masterplan read from a file, in metres, x east and y north.
    public class Masterplan
    {
        public string File, Units;
        public bool UnitsGuessed, Placed;      // Placed: the drawing carries real map coordinates
        public List<PlanShape> Shapes = new List<PlanShape>();
        public List<PlanLayer> Layers = new List<PlanLayer>();
        public double MinX, MinY, MaxX, MaxY;
        public int Skipped;                    // things of a kind this reader does not know
    }

    // Reads a masterplan drawing: DXF (text form, any CAD program saves it; MasterplanDxf.cs) or
    // GeoJSON (GIS programs; MasterplanGeoJson.cs). No outside library. DWG is a closed format: the
    // message asks for DXF instead.
    public static partial class MasterplanReader
    {
        const double StoreyM = 3.2;            // as in the heat model's own data (aoi.yaml)
        const int MaxShapes = 200000;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // crs, area (min x, min y, max x, max y): the district's grid, to recognise a drawing that
        // is already in map coordinates.
        public static Masterplan Read(string path, string crs, double[] area)
        {
            string ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext == ".dwg") throw new FormatException(L.T("DWG is a closed format. In your CAD program choose Save As, DXF, and open that file."));
            if (ext != ".dxf" && ext != ".geojson" && ext != ".json") throw new FormatException(L.T("Only DXF and GeoJSON drawings can be opened."));
            if (new FileInfo(path).Length > 200_000_000) throw new FormatException(L.T("The file is over 200 MB. Save only the site plan's layers to a new file."));
            var plan = ext == ".dxf" ? new Dxf(File.ReadAllBytes(path)).Plan : GeoJson(File.ReadAllText(path), crs);
            plan.File = Path.GetFileName(path);
            if (plan.Shapes.Count == 0) throw new FormatException(L.T("No shapes were found in this drawing."));
            Join(plan);
            Measure(plan);
            double cx = (plan.MinX + plan.MaxX) / 2, cy = (plan.MinY + plan.MaxY) / 2;
            plan.Placed = cx > area[0] && cy > area[1] && cx < area[2] && cy < area[3];
            return plan;
        }

        // ---------- what a layer is, from its name ----------

        // First match wins. Parts match anywhere in the name, words only as a whole word.
        static readonly (PlanSurface surface, string[] parts, string[] words)[] Names =
        {
            (PlanSurface.Ignore, new[] { "TEXT", "DIMEN", "ANNO", "DEFPOINT", "TITLE", "LEGEND", "AXIS", "CENTERL", "CENTREL", "CONTOUR", "SETBACK", "POOL", "WATER", "LAKE" },
                new[] { "DIM", "GRID", "NOTES", "CL" }),
            (PlanSurface.Paving, new[] { "ROAD", "STREET", "ASPH", "PARKING", "CARPARK", "CAR PARK", "PAVE", "PAVING", "DRIVE", "KERB", "CURB", "WALK", "PLAZA", "طريق", "طرق", "شارع", "شوارع" },
                new[] { "RD", "HARD", "HARDSCAPE" }),
            (PlanSurface.Building, new[] { "BUILD", "BLDG", "VILLA", "APART", "HOUS", "TOWER", "ROOF", "FOOTPRINT", "TOWNH", "SCHOOL", "MOSQUE", "مبنى", "مباني" },
                new[] { "BLD", "UNIT", "UNITS" }),
            (PlanSurface.Green, new[] { "GREEN", "PARK", "GARDEN", "LANDSC", "GRASS", "LAWN", "TREE", "PLANT", "SOFTSC", "VEGET", "PALM", "HEDGE", "حديق", "شجر", "أشجار", "خضراء" },
                new[] { "VEG", "SOFT" }),
            (PlanSurface.Sand, new[] { "SAND", "DESERT", "BARE", "SOIL" }, new string[0]),
            (PlanSurface.SiteEdge, new[] { "BOUNDAR", "SITE", "PROPERTY", "PERIMETER" }, new[] { "BORDER", "LIMIT" }),
        };

        public static PlanSurface Guess(string layer)
        {
            string up = (layer ?? "").ToUpperInvariant().Replace('_', ' ').Replace('-', ' ');
            var words = new HashSet<string>(new string(up.Select(c => char.IsLetter(c) ? c : ' ').ToArray())
                .Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries));
            foreach (var (surface, parts, whole) in Names)
                if (parts.Any(up.Contains) || whole.Any(words.Contains)) return surface;
            return PlanSurface.Ignore;
        }

        // "G+4" in a layer name: ground floor and four more.
        static double HeightFromName(string layer)
        {
            int at = (layer ?? "").ToUpperInvariant().IndexOf("G+", StringComparison.Ordinal);
            if (at < 0) return 0;
            string digits = new string(layer.Substring(at + 2).TakeWhile(char.IsDigit).ToArray());
            return int.TryParse(digits, out int n) && n < 100 ? (n + 1) * StoreyM : 0;
        }

        // ---------- after reading ----------

        // Outlines drawn as separate lines and arcs become one closed shape where their ends meet.
        static void Join(Masterplan plan)
        {
            const double tol = 0.05;
            (long, long) Key(P2 p) => ((long)Math.Round(p.X / tol), (long)Math.Round(p.Y / tol));
            var done = plan.Shapes.Where(s => s.Closed || s.Spot).ToList();
            foreach (var group in plan.Shapes.Where(s => !s.Closed && !s.Spot).GroupBy(s => (s.Layer, s.Width, s.HeightM)))
            {
                var open = group.SelectMany(s => s.Rings).ToList();
                var ends = new Dictionary<(long, long), List<int>>();
                void Put((long, long) k, int i)
                {
                    if (!ends.TryGetValue(k, out var l)) ends[k] = l = new List<int>();
                    l.Add(i);
                }
                for (int i = 0; i < open.Count; i++)
                {
                    Put(Key(open[i][0]), i);
                    Put(Key(open[i][open[i].Count - 1]), i);
                }
                var used = new bool[open.Count];
                for (int i = 0; i < open.Count; i++)
                {
                    if (used[i]) continue;
                    used[i] = true;
                    var path = new List<P2>(open[i]);
                    bool Grow()
                    {
                        var tail = Key(path[path.Count - 1]);
                        // Back at the start, a loose end, or a junction: the outline stops here.
                        if (tail.Equals(Key(path[0])) || !ends.TryGetValue(tail, out var here) || here.Count != 2) return false;
                        int next = !used[here[0]] ? here[0] : here[1];
                        if (used[next]) return false;
                        used[next] = true;
                        var add = open[next];
                        if (!Key(add[0]).Equals(tail)) add = Enumerable.Reverse(add).ToList();
                        path.AddRange(add.Skip(1));
                        return true;
                    }
                    while (Grow()) { }
                    if (!Key(path[0]).Equals(Key(path[path.Count - 1])))
                    {
                        path.Reverse();
                        while (Grow()) { }
                    }
                    bool closed = path.Count > 3 && Key(path[0]).Equals(Key(path[path.Count - 1]));
                    if (closed) path.RemoveAt(path.Count - 1);
                    done.Add(new PlanShape { Layer = group.Key.Layer, Width = group.Key.Width, HeightM = group.Key.HeightM, Closed = closed, Rings = { path } });
                }
            }
            plan.Shapes = done;
        }

        // Positive when the ring runs counter-clockwise.
        public static double Area(List<P2> ring)
        {
            double a = 0;
            for (int i = 0; i < ring.Count; i++)
            {
                var p = ring[i];
                var q = ring[(i + 1) % ring.Count];
                a += p.X * q.Y - q.X * p.Y;
            }
            return a / 2;
        }

        static void Measure(Masterplan plan)
        {
            foreach (var group in plan.Shapes.GroupBy(s => s.Layer))
            {
                var layer = new PlanLayer { Name = group.Key, Surface = Guess(group.Key), Shapes = group.Count() };
                foreach (var s in group)
                {
                    if (s.HeightM <= 0) s.HeightM = HeightFromName(s.Layer);
                    if (s.Closed) layer.AreaM2 += s.Rings.Max(r => Math.Abs(Area(r)));
                }
                plan.Layers.Add(layer);
            }
            // Frames, title blocks and notes far from the plan must not move it: only known layers count.
            var known = new HashSet<string>(plan.Layers.Where(l => l.Surface != PlanSurface.Ignore).Select(l => l.Name));
            var points = plan.Shapes.Where(s => known.Count == 0 || known.Contains(s.Layer)).SelectMany(s => s.Rings).SelectMany(r => r).ToList();
            plan.MinX = points.Min(p => p.X);
            plan.MaxX = points.Max(p => p.X);
            plan.MinY = points.Min(p => p.Y);
            plan.MaxY = points.Max(p => p.Y);
            plan.Layers = plan.Layers.OrderByDescending(l => l.Surface != PlanSurface.Ignore).ThenByDescending(l => l.AreaM2).ToList();
        }
    }
}
