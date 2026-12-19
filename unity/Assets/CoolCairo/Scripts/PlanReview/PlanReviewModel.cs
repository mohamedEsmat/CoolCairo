using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // What analysis/make_plan_review.py writes (Resources/PlanReview/<city key>.json).
    // Grid arrays cover the whole model area, row by row from the south-west corner.
    [Serializable]
    public class PlanReviewData
    {
        [Serializable] public class Curve { public string input; public double[] edges, adds; public double low, high; }
        [Serializable] public class BlockType { public string name; public int realBlocks; public double[] inputs; }
        [Serializable] public class TestInfo { public int developments; public float pairsRight, maeC, areaMeanMaeC; }
        [Serializable] public class SelfTestPlan { public int[] blocks, types; public double[] lstC; public int score; }

        public string area, crs;
        public int blockSize, rows, cols, digits, tile, minBlocks, trainingBlocks;
        public double originX, originY, intercept, desertSandMin, desertRoofMax;
        public string[] inputs;
        public int[] ringsM, layouts;
        public Curve[] curves;
        public double[] elevationM, relElevM;
        public double[] @base;          // blocks x inputs
        public BlockType[] types;
        public TestInfo test;
        public SelfTestPlan selftest;
    }

    // The measures Plan Review can suggest for a drawn plan.
    public enum PlanFix { Plant, Trees, CoolRoofs, Park }

    // Scores a compound that is not built yet (first version, in development).
    // The heat model is additive: one step curve per input. So the app looks the curves up for the
    // drawn blocks and needs no Python. The score compares the drawing with finished neighbourhoods
    // of the same city, each laid over the same site like tiles: how many would be hotter there.
    // A rank, not a temperature: that is what the test on real developments supports.
    public class PlanReviewModel
    {
        const int Veg = 0, DarkRoof = 1, DarkGround = 2, Soil = 3, Roof = 4, Height = 5, Inputs = 6;
        public const int Villas = 0, Apartments = 1, DenseApartments = 2, Tall = 3, Park = 4, Asphalt = 5;
        public const float BuildableRoofMax = 0.05f;   // a block with more roof than this is built already
        const double HottestShare = 1.0 / 3.0;
        const double PlantSoilShare = 0.5;             // Plant: this share of a block's bare sand
        const double TreePavedShare = 0.5, TreeMax = 0.15; // Trees: half the paving, at most 15 % of a block
        // Cool roofs: the app's published physics, not the curves (no coated roofs to learn from).
        // The low end of the published -4 to -8 C per unit albedo (the app's "weak" end), as dust dulls
        // white roofs in Cairo; roofs 0.25 -> 0.70, per unit of roof share.
        const double CoolRoofPerRoof = InterventionModel.DtsPerAlbedo / 2 * (InterventionModel.StandardCoatingAlbedo - 0.25f);

        public readonly PlanReviewData Data;
        readonly DistrictData _d;
        readonly int _rowOff, _colOff;
        readonly (int dr, int dc, int ring)[] _near;
        readonly int[] _group;         // per curve: which reason it belongs to
        static readonly string[] GroupInputs = { "veg_frac", "soil_frac", "dark_ground_frac" };

        // The drawing: block type per district block (-1 empty), and the accepted suggestions.
        readonly int[] _type;
        readonly Dictionary<int, double[]> _own = new Dictionary<int, double[]>();   // blocks of an imported drawing: their own inputs
        readonly bool[][] _fix;

        public PlanReviewModel(PlanReviewData data, DistrictData district)
        {
            Data = data;
            _d = district;
            _colOff = (int)Math.Round((district.originX - data.originX) / data.blockSize);
            _rowOff = (int)Math.Round((district.originY - data.originY) / data.blockSize);
            if (data.crs != district.crs || Math.Abs(data.originX + _colOff * data.blockSize - district.originX) > 1 ||
                Math.Abs(data.originY + _rowOff * data.blockSize - district.originY) > 1 ||
                data.curves.Length != Inputs * 4 + 3)
                throw new InvalidOperationException("Plan Review data does not match this district");
            var near = new List<(int, int, int)>();
            int reach = data.ringsM.Max() / data.blockSize + 1;
            for (int r = -reach; r <= reach; r++)
            for (int c = -reach; c <= reach; c++)
            {
                double m = data.blockSize * Math.Sqrt(r * r + c * c);
                for (int k = 0; k < data.ringsM.Length / 2; k++)
                    if (m > data.ringsM[2 * k] && m <= data.ringsM[2 * k + 1]) near.Add((r, c, k));
            }
            _near = near.ToArray();
            _group = data.curves.Select(GroupOf).ToArray();
            _type = Enumerable.Repeat(-1, district.BlockCount).ToArray();
            _fix = Enum.GetValues(typeof(PlanFix)).Cast<PlanFix>().Select(_ => new bool[district.BlockCount]).ToArray();
        }

        // 0 greenery, 1 bare sand (and the open desert's distance), 2 asphalt, 3 buildings, 4 the place
        static int GroupOf(PlanReviewData.Curve c)
        {
            for (int k = 0; k < GroupInputs.Length; k++) if (c.input.EndsWith(GroupInputs[k])) return k;
            return c.input == "dist_desert_m" ? 1 : c.input.EndsWith("elevation_m") || c.input.EndsWith("rel_elev_m") ? 4 : 3;
        }

        public int Version { get; private set; }
        public int TypeAt(int block) => _type[block];
        // What stands there with the accepted suggestions: a swapped block is a park.
        public int ShownType(int block) => _type[block] >= 0 && _fix[(int)PlanFix.Park][block] ? Park : _type[block];
        public bool HasFix(PlanFix f, int block) => _type[block] >= 0 && _fix[(int)f][block];
        public bool FixOn(PlanFix f) => Site().Any(b => _fix[(int)f][b]);
        public bool AnyFix => Enum.GetValues(typeof(PlanFix)).Cast<PlanFix>().Any(FixOn);
        public int Count => _type.Count(t => t >= 0);
        public bool CanScore => Count >= Data.minBlocks;

        int Global(int block) => (block / _d.cols + _rowOff) * Data.cols + block % _d.cols + _colOff;
        double Base(int global, int input) => Data.@base[global * Inputs + input];

        // Only land that is still empty can be planned on.
        public bool CanBuild(int block) => Base(Global(block), Roof) < BuildableRoofMax;

        // Draw one block (type -1 erases). Redrawing a block drops its suggestions.
        public bool Set(int block, int type)
        {
            if (type >= 0 && !CanBuild(block)) return false;
            if (_type[block] == type && !_own.ContainsKey(block)) return false;
            _type[block] = type;
            _own.Remove(block);
            foreach (var f in _fix) f[block] = false;
            Version++;
            return true;
        }

        public void Clear()
        {
            for (int b = 0; b < _type.Length; b++) _type[b] = -1;
            _own.Clear();
            foreach (var f in _fix) Array.Clear(f, 0, f.Length);
            Version++;
        }

        // An imported drawing: each block with its own surfaces instead of a block type's. The type
        // kept beside them is only the nearest name.
        public void Import(Dictionary<int, double[]> blocks)
        {
            Clear();
            foreach (var kv in blocks)
            {
                if (!CanBuild(kv.Key)) continue;
                var x = kv.Value;
                _own[kv.Key] = x;
                _type[kv.Key] = x[Roof] < BuildableRoofMax ? (x[Veg] >= x[DarkGround] + x[Soil] ? Park : Asphalt)
                    : Enumerable.Range(0, Park).OrderBy(t => Math.Abs(Data.types[t].inputs[Roof] - x[Roof]) + Math.Abs(Data.types[t].inputs[Height] - x[Height]) / 30).First();
            }
        }

        public bool Imported => _own.Count > 0;
        // What is drawn on a block, before any suggestion.
        public double[] InputsAt(int block) => _own.TryGetValue(block, out var x) ? x : Data.types[_type[block]].inputs;
        // The ground as it is today.
        public double[] Existing(int block) => Enumerable.Range(0, Inputs).Select(v => Base(Global(block), v)).ToArray();

        public List<int> Site() => Enumerable.Range(0, _type.Length).Where(b => _type[b] >= 0).ToList();

        // District block of a model-area block, or -1 outside the district.
        public int FromGlobal(int global)
        {
            int r = global / Data.cols - _rowOff, c = global % Data.cols - _colOff;
            return r < 0 || c < 0 || r >= _d.rows || c >= _d.cols ? -1 : r * _d.cols + c;
        }

        // ---------- the plan's inputs ----------

        // One block's surface shares after the given suggestions, and how much of each measure it took.
        double[] PlanInputs(int block, Func<PlanFix, int, bool> on, double[] area)
        {
            bool park = on(PlanFix.Park, block);
            var x = (double[])(park ? Data.types[Park].inputs : InputsAt(block)).Clone();
            if (park && _type[block] != Park) area[(int)PlanFix.Park] += x[Veg];
            if (on(PlanFix.Plant, block))
            {
                double a = x[Soil] * PlantSoilShare;
                x[Soil] -= a;
                x[Veg] += a;
                area[(int)PlanFix.Plant] += a;
            }
            if (on(PlanFix.Trees, block))
            {
                double pale = Math.Max(0, 1 - x[Veg] - x[DarkGround] - x[Soil] - x[Roof]);
                double a = Math.Min(TreeMax, TreePavedShare * (pale + x[DarkGround]));
                x[DarkGround] -= Math.Min(a, x[DarkGround]);   // dark paving first, it is the hottest
                x[Veg] += a;
                area[(int)PlanFix.Trees] += a;
            }
            if (on(PlanFix.CoolRoofs, block)) area[(int)PlanFix.CoolRoofs] += x[Roof];
            return x;
        }

        // ---------- the model ----------

        // Everything about the site that does not depend on what is drawn there.
        class Ground
        {
            public List<int> Site;
            public int[] Global;
            public double[][] OutSum;      // per block: ring x input sums over blocks outside the site
            public int[][] RingCount;
            public (int other, int ring)[][] Inside;
            public double[] DesertM;       // distance to the nearest open-desert block off the site
            public double[] RefMean;       // each finished neighbourhood's mean on this site
            public double[] RefGroups;     // and what each reason adds, on average
        }

        Ground _ground;

        bool IsDesert(double soil, double roof) => soil >= Data.desertSandMin && roof < Data.desertRoofMax;

        Ground GroundFor(List<int> site)
        {
            if (_ground != null && _ground.Site.SequenceEqual(site)) return _ground;
            int n = site.Count, rings = Data.ringsM.Length / 2;
            var g = new Ground
            {
                Site = site, Global = site.Select(Global).ToArray(), OutSum = new double[n][], RingCount = new int[n][],
                Inside = new (int, int)[n][], DesertM = new double[n],
            };
            var at = new Dictionary<int, int>();
            for (int i = 0; i < n; i++) at[g.Global[i]] = i;
            var desert = new List<(int r, int c)>();
            for (int b = 0; b < Data.rows * Data.cols; b++)
                if (!at.ContainsKey(b) && IsDesert(Base(b, Soil), Base(b, Roof))) desert.Add((b / Data.cols, b % Data.cols));
            for (int i = 0; i < n; i++)
            {
                int r = g.Global[i] / Data.cols, c = g.Global[i] % Data.cols;
                g.OutSum[i] = new double[rings * Inputs];
                g.RingCount[i] = new int[rings];
                var inside = new List<(int, int)>();
                foreach (var (dr, dc, k) in _near)
                {
                    int rr = r + dr, cc = c + dc;
                    if (rr < 0 || cc < 0 || rr >= Data.rows || cc >= Data.cols) continue;
                    int o = rr * Data.cols + cc;
                    g.RingCount[i][k]++;
                    if (at.TryGetValue(o, out int j)) inside.Add((j, k));
                    else for (int v = 0; v < Inputs; v++) g.OutSum[i][k * Inputs + v] += Base(o, v);
                }
                g.Inside[i] = inside.ToArray();
                long best = long.MaxValue;
                foreach (var (dr, dc) in desert)
                {
                    long q = (long)(dr - r) * (dr - r) + (long)(dc - c) * (dc - c);
                    if (q < best) best = q;
                }
                g.DesertM[i] = Data.blockSize * Math.Sqrt(best);
            }

            // Lay every finished neighbourhood over the site, repeated like tiles.
            int r0 = g.Global.Min(b => b / Data.cols), c0 = g.Global.Min(b => b % Data.cols);
            g.RefMean = new double[Data.layouts.Length];
            g.RefGroups = new double[5];
            var x = new double[n][];
            for (int k = 0; k < Data.layouts.Length; k++)
            {
                for (int i = 0; i < n; i++)
                {
                    int from = Data.layouts[k] + (g.Global[i] / Data.cols - r0) % Data.tile * Data.cols + (g.Global[i] % Data.cols - c0) % Data.tile;
                    x[i] ??= new double[Inputs];
                    for (int v = 0; v < Inputs; v++) x[i][v] = Base(from, v);
                }
                var groups = new double[5];
                g.RefMean[k] = Predict(g, x, groups).Average();
                for (int q = 0; q < 5; q++) g.RefGroups[q] += groups[q] / Data.layouts.Length;
            }
            return _ground = g;
        }

        // Summer-morning surface temperature of every site block; `groups` gets the mean of each reason.
        double[] Predict(Ground g, double[][] x, double[] groups)
        {
            int n = x.Length, rings = Data.ringsM.Length / 2;
            var t = new double[n];
            var row = new double[Data.curves.Length];
            var sum = new double[rings * Inputs];
            var desert = new List<int>();
            for (int i = 0; i < n; i++) if (IsDesert(x[i][Soil], x[i][Roof])) desert.Add(i);
            for (int i = 0; i < n; i++)
            {
                Array.Copy(g.OutSum[i], sum, sum.Length);
                foreach (var (o, k) in g.Inside[i])
                    for (int v = 0; v < Inputs; v++) sum[k * Inputs + v] += x[o][v];
                for (int v = 0; v < Inputs; v++) row[v] = x[i][v];
                for (int k = 0; k < rings; k++)
                    for (int v = 0; v < Inputs; v++)
                        row[Inputs * (k + 1) + v] = g.RingCount[i][k] > 0 ? sum[k * Inputs + v] / g.RingCount[i][k] : x[i][v];
                double near = g.DesertM[i];
                int ri = g.Global[i] / Data.cols, ci = g.Global[i] % Data.cols;
                foreach (int o in desert)
                {
                    int dr = g.Global[o] / Data.cols - ri, dc = g.Global[o] % Data.cols - ci;
                    near = Math.Min(near, Data.blockSize * Math.Sqrt(dr * dr + dc * dc));
                }
                int at = Inputs * (rings + 1);
                row[at] = Data.elevationM[g.Global[i]];
                row[at + 1] = Data.relElevM[g.Global[i]];
                row[at + 2] = near;
                t[i] = Data.intercept;
                for (int j = 0; j < row.Length; j++)
                {
                    double add = LookUp(Data.curves[j], Math.Round(row[j], Data.digits));
                    t[i] += add;
                    groups[_group[j]] += add / n;
                }
            }
            return t;
        }

        // A value equal to an edge belongs to the step below it, as in the trained model.
        static double LookUp(PlanReviewData.Curve c, double v)
        {
            int lo = 0, hi = c.edges.Length;
            while (lo < hi)
            {
                int mid = (lo + hi) / 2;
                if (c.edges[mid] < v) lo = mid + 1; else hi = mid;
            }
            return c.adds[lo];
        }

        // ---------- the review ----------

        public class Fix
        {
            public PlanFix Kind;
            public bool On;
            public int Blocks;
            public int ScoreWith;              // the score if this one is switched (on when off, off when on)
            public float AreaM2, CostLow, CostHigh, WaterLow, WaterHigh;
        }

        public class Result
        {
            public int Score;                  // 0-100: share of finished neighbourhoods hotter than this plan
            public int ScoreAsDrawn;           // without the accepted suggestions
            public List<int> Site;
            public double[] Lst;               // per site block; internal, shown only as a rank
            public double TypicalLst;          // the median finished neighbourhood on this site
            public List<int> HotSpots;         // the plan's hottest third, hottest first
            public double[] Reasons;           // plan minus the average neighbourhood: greenery, sand, asphalt, buildings
            public List<Fix> Fixes = new List<Fix>();
        }

        int Score(Ground g, double mean) => (int)Math.Round(100.0 * g.RefMean.Count(m => m > mean) / g.RefMean.Length);

        double[] PlanLst(Ground g, Func<PlanFix, int, bool> on, double[] groups, double[] area)
        {
            var x = g.Site.Select(b => PlanInputs(b, on, area)).ToArray();
            var t = Predict(g, x, groups);
            for (int i = 0; i < t.Length; i++)
            {
                if (!on(PlanFix.CoolRoofs, g.Site[i])) continue;
                double cooling = CoolRoofPerRoof * x[i][Roof];
                t[i] += cooling;
                groups[3] += cooling / t.Length;   // counts with the buildings in the reasons
            }
            return t;
        }

        // The blocks a suggestion would treat: the hottest third that has something to treat.
        List<int> Targets(PlanFix f, Ground g, double[] lst)
        {
            bool Suits(int b)
            {
                int t = _type[b];
                var x = InputsAt(b);
                return f switch
                {
                    PlanFix.Plant => x[Soil] >= 0.1,
                    PlanFix.Trees => 1 - x[Veg] - x[Soil] - x[Roof] >= 0.1,
                    PlanFix.CoolRoofs => x[Roof] >= 0.1,
                    _ => t != Park,
                };
            }
            var suited = Enumerable.Range(0, lst.Length).Where(i => Suits(g.Site[i])).OrderByDescending(i => lst[i]).Select(i => g.Site[i]).ToList();
            int most = f == PlanFix.Park ? 1 : f == PlanFix.CoolRoofs ? suited.Count : (int)Math.Ceiling(g.Site.Count * HottestShare);
            return suited.Take(most).ToList();
        }

        public Result Review()
        {
            var site = Site();
            if (site.Count < Data.minBlocks) return null;
            var g = GroundFor(site);
            var area = new double[4];
            var groups = new double[5];
            var lst = PlanLst(g, HasFix, groups, area);
            var plain = PlanLst(g, (_, _) => false, new double[5], new double[4]);
            var sorted = g.RefMean.OrderBy(v => v).ToArray();
            var res = new Result
            {
                Site = site, Lst = lst, Score = Score(g, lst.Average()), ScoreAsDrawn = Score(g, plain.Average()),
                TypicalLst = sorted[sorted.Length / 2],
                HotSpots = Enumerable.Range(0, lst.Length).OrderByDescending(i => lst[i])
                    .Take((int)Math.Ceiling(lst.Length * HottestShare)).Select(i => site[i]).ToList(),
                Reasons = Enumerable.Range(0, 4).Select(k => groups[k] - g.RefGroups[k]).ToArray(),
            };
            foreach (PlanFix f in Enum.GetValues(typeof(PlanFix)))
            {
                bool isOn = FixOn(f);
                var targets = new HashSet<int>(isOn ? site.Where(b => _fix[(int)f][b]) : Targets(f, g, plain));
                if (targets.Count == 0) continue;
                // This suggestion switched, the others as they are.
                bool Switched(PlanFix q, int b) => q == f ? !isOn && targets.Contains(b) : HasFix(q, b);
                var withArea = new double[4];
                var t = PlanLst(g, Switched, new double[5], withArea);
                var fix = new Fix { Kind = f, On = isOn, Blocks = targets.Count, ScoreWith = Score(g, t.Average()) };
                fix.AreaM2 = (float)((isOn ? area : withArea)[(int)f] * Data.blockSize * Data.blockSize);
                Price(fix);
                res.Fixes.Add(fix);
            }
            return res;
        }

        // The app's published unit costs and water factors (unit_costs.json, water_use.json).
        void Price(Fix fix)
        {
            var kind = fix.Kind switch
            {
                PlanFix.Trees => Intervention.Trees,
                PlanFix.CoolRoofs => Intervention.CoolRoof,
                _ => Intervention.PocketPark,
            };
            var costs = UnitCosts.Load();
            var item = costs.For(kind);
            if (item != null)
            {
                float qty = item.unit == "tree" ? fix.AreaM2 / costs.treeCanopyM2 : fix.AreaM2;
                fix.CostLow = qty * item.low;
                fix.CostHigh = qty * item.high;
            }
            var water = WaterUse.Load();
            var city = water.For(_d.CityName);
            var use = water.For(kind);
            if (city == null || use == null) return;
            fix.WaterLow = fix.AreaM2 * city.et0MmDay * use.low / 1000f;
            fix.WaterHigh = fix.AreaM2 * city.et0MmDay * use.high / 1000f;
        }

        // Accept or drop a suggestion. It keeps the blocks it was given until it is dropped.
        public void Toggle(PlanFix f)
        {
            if (!CanScore) return;
            var mine = _fix[(int)f];
            if (FixOn(f)) Array.Clear(mine, 0, mine.Length);
            else
            {
                var g = GroundFor(Site());
                foreach (int b in Targets(f, g, PlanLst(g, (_, _) => false, new double[5], new double[4]))) mine[b] = true;
            }
            Version++;
        }
    }
}
