using System.Collections.Generic;
using UnityEngine;

namespace CoolCairo
{
    // Residents as dots (app v1.5): one dot per PerDot residents of a block (WorldPop), placed on
    // the roofs of the block's buildings (weighted by footprint area × height, so tall blocks of
    // flats get more), coloured by how much hotter than the typical block their block is, with the
    // plan and the hottest-days switch. Positions are symbolic inside the block: the data is per
    // block, not per building. Off by default; R or TOOLS turns it on.
    public class ResidentLayer : MonoBehaviour
    {
        public const int PerDot = 10;
        const float DotSize = 3.2f;
        const int BatchSize = 1023;

        // Bins of excess heat (°C above the typical block): none, a little, more, a lot.
        public static readonly float[] Bins = { 0f, 1f, 2f };
        public static readonly Color[] BinColors =
        {
            new Color(0.80f, 0.90f, 1.00f),
            new Color(1.00f, 0.84f, 0.35f),
            new Color(1.00f, 0.52f, 0.18f),
            new Color(0.92f, 0.16f, 0.16f),
        };
        public static readonly string[] BinNames = { "typical or cooler", "≤1 °C hotter", "1–2 °C hotter", "2 °C+ hotter" };

        DistrictView _district;
        Mesh[] _meshes;
        RenderParams _params;
        List<Vector3>[] _dots;
        readonly List<Matrix4x4>[] _byBin = { new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>(), new List<Matrix4x4>() };
        readonly Matrix4x4[] _batch = new Matrix4x4[BatchSize];
        int _version = -1;
        bool _hotDays;

        public bool Shown { get; private set; }
        public int DotCount { get; private set; }
        public int DotsInBin(int bin) => _byBin[bin].Count;
        public int Dots(int block) => _dots[block].Count;

        public void Init(DistrictView district, Material material)
        {
            _district = district;
            material.enableInstancing = true;
            var mat = new Material(material) { name = "Residents" };
            mat.SetFloat("_Side", 1f);
            _params = new RenderParams(mat);
            _meshes = new Mesh[BinColors.Length];
            for (int k = 0; k < BinColors.Length; k++) _meshes[k] = DotMesh(BinColors[k]);
            _dots = ComputeDots(district.Data, district.Model);
            foreach (var list in _dots) DotCount += list.Count;
        }

        public void SetShown(bool on)
        {
            Shown = on;
            _version = -1;
        }

        public static int Bin(float excess)
        {
            int k = 0;
            while (k < Bins.Length && excess > Bins[k]) k++;
            return k;
        }

        void Update()
        {
            if (!Shown) return;
            var model = _district.Model;
            if (model.Version != _version || _district.HotDays != _hotDays) Rebuild();
            for (int k = 0; k < _byBin.Length; k++) Draw(_byBin[k], _meshes[k]);
        }

        void Draw(List<Matrix4x4> list, Mesh mesh)
        {
            for (int start = 0; start < list.Count; start += BatchSize)
            {
                int count = Mathf.Min(BatchSize, list.Count - start);
                list.CopyTo(start, _batch, 0, count);
                Graphics.RenderMeshInstanced(_params, mesh, 0, _batch, count);
            }
        }

        public void Rebuild()
        {
            _version = _district.Model.Version;
            _hotDays = _district.HotDays;
            foreach (var bin in _byBin) bin.Clear();
            float reference = _district.HeatReference;
            var scale = Vector3.one * DotSize;
            for (int block = 0; block < _dots.Length; block++)
            {
                if (_dots[block].Count == 0) continue;
                int bin = Bin(_district.ShownLst(block) - reference);
                foreach (var p in _dots[block]) _byBin[bin].Add(Matrix4x4.TRS(p, Quaternion.identity, scale));
            }
        }

        // Residents per bin with the current plan (for the legend and the test).
        public int[] ResidentsByBin()
        {
            var sums = new int[BinColors.Length];
            float reference = _district.HeatReference;
            var d = _district.Data;
            for (int block = 0; block < d.BlockCount; block++)
            {
                if (!_district.Model.IsValid(block)) continue;
                sums[Bin(_district.ShownLst(block) - reference)] += Mathf.RoundToInt(Mathf.Max(0f, d.blocks.population[block]));
            }
            return sums;
        }

        static List<Vector3>[] ComputeDots(DistrictData d, InterventionModel model)
        {
            var byBlock = new List<int>[d.BlockCount];
            for (int i = 0; i < d.BlockCount; i++) byBlock[i] = new List<int>();
            for (int b = 0; b < d.buildings.count; b++) byBlock[d.buildings.blockIndex[b]].Add(b);
            var dots = new List<Vector3>[d.BlockCount];
            var rng = new System.Random(20261207);
            for (int block = 0; block < d.BlockCount; block++)
            {
                dots[block] = new List<Vector3>();
                if (!model.IsValid(block)) continue;
                int n = Mathf.RoundToInt(Mathf.Max(0f, d.blocks.population[block]) / PerDot);
                if (n == 0) continue;
                var weights = new List<(int building, float w, Rect box)>();
                float total = 0f;
                foreach (int b in byBlock[block])
                {
                    var box = Bounds(d.buildings, b, out float area);
                    float w = area * Mathf.Max(3f, d.buildings.heightM[b]);
                    if (w <= 0f) continue;
                    weights.Add((b, w, box));
                    total += w;
                }
                int row = block / d.cols, col = block % d.cols;
                for (int i = 0; i < n; i++)
                {
                    if (total <= 0f)
                    {
                        // No buildings drawn here: on the ground, inside the block.
                        dots[block].Add(new Vector3((col + 0.1f + 0.8f * (float)rng.NextDouble()) * d.blockSize, 1.5f,
                                                    (row + 0.1f + 0.8f * (float)rng.NextDouble()) * d.blockSize));
                        continue;
                    }
                    float pick = (float)rng.NextDouble() * total;
                    var chosen = weights[weights.Count - 1];
                    foreach (var w in weights) { if (pick < w.w) { chosen = w; break; } pick -= w.w; }
                    var r = chosen.box;
                    Vector3 p = new Vector3(r.center.x, 0f, r.center.y);
                    for (int tries = 0; tries < 12; tries++)
                    {
                        float x = r.xMin + (float)rng.NextDouble() * r.width, z = r.yMin + (float)rng.NextDouble() * r.height;
                        if (TreeLayer.PointInFootprint(d.buildings, chosen.building, x, z)) { p = new Vector3(x, 0f, z); break; }
                    }
                    p.y = d.buildings.heightM[chosen.building] + DotSize * 0.6f;
                    dots[block].Add(p);
                }
            }
            return dots;
        }

        static Rect Bounds(BuildingArrays b, int building, out float area)
        {
            int s = b.vertexStart[building], n = b.vertexCount[building];
            float xMin = float.MaxValue, zMin = float.MaxValue, xMax = float.MinValue, zMax = float.MinValue;
            area = 0f;
            for (int j = 0; j < n; j++)
            {
                float x = b.xz[2 * (s + j)], z = b.xz[2 * (s + j) + 1];
                int k = (j + 1) % n;
                float x2 = b.xz[2 * (s + k)], z2 = b.xz[2 * (s + k) + 1];
                area += x * z2 - x2 * z;
                xMin = Mathf.Min(xMin, x); xMax = Mathf.Max(xMax, x);
                zMin = Mathf.Min(zMin, z); zMax = Mathf.Max(zMax, z);
            }
            area = Mathf.Abs(area) / 2f;
            return Rect.MinMaxRect(xMin, zMin, xMax, zMax);
        }

        static Mesh DotMesh(Color color)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var src = go.GetComponent<MeshFilter>().sharedMesh;
            Destroy(go);
            var mesh = Instantiate(src);
            mesh.name = "ResidentDot";
            var colors = new Color32[mesh.vertexCount];
            for (int i = 0; i < colors.Length; i++) colors[i] = color;
            mesh.colors32 = colors;
            return mesh;
        }
    }
}
