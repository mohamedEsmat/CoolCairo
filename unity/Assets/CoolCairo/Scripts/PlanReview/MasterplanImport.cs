using System;
using System.Collections.Generic;
using System.Linq;

namespace CoolCairo
{
    // Lays a masterplan drawing over the district and turns it into the heat model's surface shares,
    // block by block. The model was trained on what satellites see, and a satellite sees a dusty Cairo
    // road or a yard differently from a drawing, so the drawn areas go through a conversion table
    // measured on 7,338 finished blocks (analysis/check_masterplan.py, results/masterplan_test_newcairo.json).
    public class MasterplanImport
    {
        public enum Undrawn { Yards, Sand, Paving }

        public const int CellM = 3;
        public const int NoCell = -1;
        const double RoadWidthM = 7, GreenWidthM = 4, TreeRadiusM = 2.5;   // when the drawing gives no width
        const int CloseCells = 10;                 // gaps up to 60 m between drawn things belong to the site
        const double MinCover = 0.5;               // a block counts when the site covers at least half of it

        // One square metre of each drawn surface, as the satellite sees it: greenery, dark paving, sand.
        static readonly Dictionary<PlanSurface, (double veg, double dark, double soil)> Seen = new Dictionary<PlanSurface, (double, double, double)>
        {
            [PlanSurface.Green] = (0.52, 0.00, 0.04),
            [PlanSurface.Paving] = (0.00, 0.18, 0.41),
            [PlanSurface.Sand] = (0, 0, 1),
            [PlanSurface.Building] = (0, 0, 0),
        };
        static readonly (double veg, double dark, double soil)[] SeenUndrawn = { (0.26, 0.00, 0.28), (0, 0, 1), (0, 0, 0) };

        public readonly Masterplan Plan;
        readonly int _rows, _cols, _k;             // district blocks, and cells per block side
        readonly double _blockM;
        public Undrawn Rest = Undrawn.Yards;
        public int Floors = 3;                     // for buildings whose height the drawing does not give
        public double OffsetX, OffsetY;            // drawing to district metres (0, 0 = south-west corner)

        // After Lay():
        public int CellRows => _rows * _k;
        public int CellCols => _cols * _k;
        public sbyte[] Cells { get; private set; } // PlanSurface per 3 m cell, Ignore = undrawn ground, NoCell = outside the site
        public Dictionary<int, double[]> Blocks { get; private set; }   // block -> the model's six inputs
        public int BuiltAlready { get; private set; }
        public int OutsideBlocks { get; private set; }                  // site blocks beyond the district's edge (estimate)
        public int Buildings { get; private set; }
        public int BuildingsNoHeight { get; private set; }
        public int OpenOutlines { get; private set; }                   // building outlines that do not close
        public double[] Share { get; private set; }                     // of the site: green, paving, building

        public MasterplanImport(Masterplan plan, int rows, int cols, double blockM, double originX, double originY)
        {
            Plan = plan;
            _rows = rows;
            _cols = cols;
            _blockM = blockM;
            _k = (int)Math.Round(blockM / CellM);
            OffsetX = -originX;
            OffsetY = -originY;
        }

        public PlanSurface SurfaceOf(string layer) => Plan.Layers.First(l => l.Name == layer).Surface;

        // A drawing without map coordinates goes to the empty land nearest to `wanted`, on the block grid.
        public void Place(Func<int, bool> canBuild, int wanted)
        {
            int w = Math.Max(1, (int)Math.Ceiling((Plan.MaxX - Plan.MinX) / _blockM - 0.05)), h = Math.Max(1, (int)Math.Ceiling((Plan.MaxY - Plan.MinY) / _blockM - 0.05));
            var sum = new int[(_rows + 1) * (_cols + 1)];
            for (int r = 0; r < _rows; r++)
            for (int c = 0; c < _cols; c++)
                sum[(r + 1) * (_cols + 1) + c + 1] = sum[r * (_cols + 1) + c + 1] + sum[(r + 1) * (_cols + 1) + c] - sum[r * (_cols + 1) + c]
                                                     + (canBuild(r * _cols + c) ? 1 : 0);
            int At(int r, int c) => sum[Math.Min(_rows, Math.Max(0, r)) * (_cols + 1) + Math.Min(_cols, Math.Max(0, c))];
            int bestEmpty = -1, bestR = 0, bestC = 0;
            double bestD = 0;
            for (int r = 0; r <= Math.Max(0, _rows - h); r++)
            for (int c = 0; c <= Math.Max(0, _cols - w); c++)
            {
                int empty = At(r + h, c + w) - At(r, c + w) - At(r + h, c) + At(r, c);
                double d = Math.Pow(r + h / 2.0 - wanted / _cols, 2) + Math.Pow(c + w / 2.0 - wanted % _cols, 2);
                if (empty < bestEmpty || empty == bestEmpty && d >= bestD) continue;
                (bestEmpty, bestR, bestC, bestD) = (empty, r, c, d);
            }
            OffsetX = bestC * _blockM - Plan.MinX;
            OffsetY = bestR * _blockM - Plan.MinY;
        }

        public void Move(int dCol, int dRow)
        {
            OffsetX += dCol * _blockM;
            OffsetY += dRow * _blockM;
        }

        // ---------- the drawing on 3 m cells ----------

        // existing(block): the six inputs of the ground as it is, for the part of a block the site leaves out.
        public void Lay(Func<int, bool> canBuild, Func<int, double[]> existing)
        {
            int rows = CellRows, cols = CellCols;
            var paint = new sbyte[rows * cols];
            var height = new float[rows * cols];
            for (int i = 0; i < paint.Length; i++) paint[i] = NoCell;
            var edge = new bool[rows * cols];
            bool hasEdge = false;
            Buildings = BuildingsNoHeight = OpenOutlines = 0;
            var surface = Plan.Layers.ToDictionary(l => l.Name, l => l.Surface);
            foreach (var s in Plan.Shapes.OrderBy(s => surface[s.Layer]))
            {
                var kind = surface[s.Layer];
                if (kind == PlanSurface.Ignore) continue;
                if (kind == PlanSurface.SiteEdge)
                {
                    if (!s.Closed) continue;
                    hasEdge = true;
                    Fill(s.Rings, i => edge[i] = true);
                    continue;
                }
                if (kind == PlanSurface.Building)
                {
                    if (!s.Closed) { if (!s.Spot) OpenOutlines++; continue; }
                    Buildings++;
                    if (s.HeightM <= 0) BuildingsNoHeight++;
                }
                float h = (float)HeightOf(s);
                void Put(int i) { paint[i] = (sbyte)kind; height[i] = kind == PlanSurface.Building ? h : 0; }
                if (s.Closed) Fill(s.Rings, Put);
                else if (s.Spot) { if (kind == PlanSurface.Green) Stroke(s.Rings[0], TreeRadiusM, Put); }
                else if (kind != PlanSurface.Sand) Stroke(s.Rings[0], (s.Width > 0 ? s.Width : kind == PlanSurface.Paving ? RoadWidthM : GreenWidthM) / 2, Put);
            }
            var site = hasEdge ? edge : SiteFrom(paint, rows, cols);
            Cells = new sbyte[paint.Length];
            for (int i = 0; i < paint.Length; i++)
                Cells[i] = !site[i] ? (sbyte)NoCell : paint[i] == NoCell ? (sbyte)PlanSurface.Ignore : paint[i];
            Measure(height, canBuild, existing);
        }

        public double HeightOf(PlanShape s) => s.HeightM > 0 ? s.HeightM : Floors * 3.2;

        void Measure(float[] height, Func<int, bool> canBuild, Func<int, double[]> existing)
        {
            Blocks = new Dictionary<int, double[]>();
            BuiltAlready = 0;
            var all = new double[3];
            int total = 0, perBlock = _k * _k, cols = CellCols;
            var count = new int[(int)PlanSurface.Building + 1];
            for (int b = 0; b < _rows * _cols; b++)
            {
                Array.Clear(count, 0, count.Length);
                double h = 0;
                int inside = 0;
                for (int r = 0; r < _k; r++)
                for (int c = 0; c < _k; c++)
                {
                    int i = (b / _cols * _k + r) * cols + b % _cols * _k + c;
                    if (Cells[i] == NoCell) continue;
                    inside++;
                    count[Cells[i]]++;
                    h += height[i];
                }
                if (inside < MinCover * perBlock) continue;
                if (!canBuild(b)) { BuiltAlready++; continue; }
                var x = new double[6];
                void Add(int cells, (double veg, double dark, double soil) seen)
                {
                    double share = (double)cells / perBlock;
                    x[0] += share * seen.veg;
                    x[2] += share * seen.dark;
                    x[3] += share * seen.soil;
                }
                Add(count[(int)PlanSurface.Ignore], SeenUndrawn[(int)Rest]);
                foreach (var kv in Seen) Add(count[(int)kv.Key], kv.Value);
                int built = count[(int)PlanSurface.Building];
                x[4] = (double)built / perBlock;
                x[5] = built > 0 ? h / built : 0;       // mean over the roofs, as in the training data
                if (inside < perBlock)
                {
                    var now = existing(b);
                    double out_ = 1 - (double)inside / perBlock;
                    for (int v = 0; v < 5; v++) x[v] += out_ * now[v];
                }
                Blocks[b] = x;
                total += inside;
                all[0] += count[(int)PlanSurface.Green];
                all[1] += count[(int)PlanSurface.Paving];
                all[2] += built;
            }
            Share = all.Select(v => total > 0 ? v / total : 0).ToArray();
            double onMap = Math.Max(0, Math.Min(Plan.MaxX + OffsetX, _cols * _blockM) - Math.Max(Plan.MinX + OffsetX, 0))
                           * Math.Max(0, Math.Min(Plan.MaxY + OffsetY, _rows * _blockM) - Math.Max(Plan.MinY + OffsetY, 0));
            OutsideBlocks = (int)Math.Round(((Plan.MaxX - Plan.MinX) * (Plan.MaxY - Plan.MinY) - onMap) / (_blockM * _blockM));
        }

        // Cells whose centre is inside, holes by even-odd.
        void Fill(List<List<P2>> rings, Action<int> put)
        {
            double y0 = rings.Min(r => r.Min(p => p.Y)) + OffsetY, y1 = rings.Max(r => r.Max(p => p.Y)) + OffsetY;
            int from = Math.Max(0, (int)Math.Ceiling(y0 / CellM - 0.5)), to = Math.Min(CellRows - 1, (int)Math.Floor(y1 / CellM - 0.5));
            var cross = new List<double>();
            for (int row = from; row <= to; row++)
            {
                double y = (row + 0.5) * CellM - OffsetY;
                cross.Clear();
                foreach (var ring in rings)
                    for (int i = 0; i < ring.Count; i++)
                    {
                        var a = ring[i];
                        var b = ring[(i + 1) % ring.Count];
                        if (a.Y <= y == b.Y <= y) continue;
                        cross.Add(a.X + (y - a.Y) / (b.Y - a.Y) * (b.X - a.X) + OffsetX);
                    }
                cross.Sort();
                for (int k = 0; k + 1 < cross.Count; k += 2)
                {
                    int c0 = Math.Max(0, (int)Math.Ceiling(cross[k] / CellM - 0.5)), c1 = Math.Min(CellCols - 1, (int)Math.Ceiling(cross[k + 1] / CellM - 0.5) - 1);
                    for (int c = c0; c <= c1; c++) put(row * CellCols + c);
                }
            }
        }

        // Cells within `half` metres of a line or a point.
        void Stroke(List<P2> line, double half, Action<int> put)
        {
            for (int i = 0; i < Math.Max(1, line.Count - 1); i++)
            {
                double ax = line[i].X + OffsetX, ay = line[i].Y + OffsetY;
                var q = line[Math.Min(i + 1, line.Count - 1)];
                double dx = q.X + OffsetX - ax, dy = q.Y + OffsetY - ay, len = dx * dx + dy * dy;
                int r0 = Math.Max(0, (int)((Math.Min(ay, ay + dy) - half) / CellM)), r1 = Math.Min(CellRows - 1, (int)((Math.Max(ay, ay + dy) + half) / CellM));
                int c0 = Math.Max(0, (int)((Math.Min(ax, ax + dx) - half) / CellM)), c1 = Math.Min(CellCols - 1, (int)((Math.Max(ax, ax + dx) + half) / CellM));
                for (int r = r0; r <= r1; r++)
                for (int c = c0; c <= c1; c++)
                {
                    double x = (c + 0.5) * CellM - ax, y = (r + 0.5) * CellM - ay;
                    double t = len > 0 ? Math.Max(0, Math.Min(1, (x * dx + y * dy) / len)) : 0;
                    if ((x - t * dx) * (x - t * dx) + (y - t * dy) * (y - t * dy) <= half * half) put(r * CellCols + c);
                }
            }
        }

        // No site boundary in the drawing: everything drawn, with the gaps between closed and the holes filled.
        static bool[] SiteFrom(sbyte[] paint, int rows, int cols)
        {
            int pad = CloseCells + 1, w = cols + 2 * pad, h = rows + 2 * pad;
            var on = new bool[w * h];
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) on[(r + pad) * w + c + pad] = paint[r * cols + c] != NoCell;
            on = Spread(Spread(on, w, h, true), w, h, false);
            // Whatever the outside cannot reach is inside.
            var outside = new bool[w * h];
            var todo = new Stack<int>();
            outside[0] = true;
            todo.Push(0);
            while (todo.Count > 0)
            {
                int i = todo.Pop(), x = i % w, y = i / w;
                void Visit(int j) { if (!outside[j] && !on[j]) { outside[j] = true; todo.Push(j); } }
                if (x > 0) Visit(i - 1);
                if (x < w - 1) Visit(i + 1);
                if (y > 0) Visit(i - w);
                if (y < h - 1) Visit(i + w);
            }
            var site = new bool[rows * cols];
            for (int r = 0; r < rows; r++)
            for (int c = 0; c < cols; c++) site[r * cols + c] = !outside[(r + pad) * w + c + pad];
            return site;
        }

        // Grow (or shrink) a mask by CloseCells in both directions.
        static bool[] Spread(bool[] on, int w, int h, bool grow)
        {
            bool[] Pass(bool[] src, int lines, int length, int lineStep, int step)
            {
                var res = new bool[src.Length];
                for (int l = 0; l < lines; l++)
                {
                    int sum = 0;
                    bool At(int i) => i >= 0 && i < length && src[l * lineStep + i * step] == grow;
                    for (int i = 0; i < CloseCells; i++) if (At(i)) sum++;
                    for (int i = 0; i < length; i++)
                    {
                        if (At(i + CloseCells)) sum++;
                        res[l * lineStep + i * step] = sum > 0 == grow;
                        if (At(i - CloseCells)) sum--;
                    }
                }
                return res;
            }
            return Pass(Pass(on, h, w, w, 1), w, h, 1, w);
        }
    }
}
