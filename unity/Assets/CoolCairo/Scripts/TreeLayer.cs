using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace CoolCairo
{
    // Visual feedback for the tree intervention: instanced placeholder trees in planted blocks.
    // Positions are symbolic (the model is block-level): fixed pseudo-random spots per block,
    // outside building footprints. Replace the mesh with the designed tree model later.
    public class TreeLayer : MonoBehaviour
    {
        const int MaxTreesPerBlock = 14;
        const int BatchSize = 1023;
        const float CanopyDiameter = 6f;

        DistrictView _district;
        Mesh _mesh;
        RenderParams _params, _leftParams;
        List<Vector3>[] _spots;
        readonly List<Matrix4x4> _visible = new List<Matrix4x4>();
        // Before/after swipe: the current plan's trees stay right of the divider, the left plan's
        // trees (a saved plan; today has none) left of it.
        readonly List<Matrix4x4> _left = new List<Matrix4x4>();
        InterventionModel.Snapshot _leftPlan;
        // Shade canopies (scenario) stand on every fourth spot, in place of a tree.
        const int CanopyEvery = 4;
        readonly List<Matrix4x4> _canopies = new List<Matrix4x4>(), _leftCanopies = new List<Matrix4x4>();
        Mesh _canopyMesh;
        readonly Matrix4x4[] _batch = new Matrix4x4[BatchSize];

        public void Init(DistrictView district, Material material)
        {
            _district = district;
            material.enableInstancing = true;
            var right = new Material(material) { name = "Trees (right of the swipe)" };
            right.SetFloat("_Side", 1f);
            var left = new Material(material) { name = "Trees (left of the swipe)" };
            left.SetFloat("_Side", -1f);
            _params = new RenderParams(right);
            _leftParams = new RenderParams(left);
            _mesh = BuildTreeMesh();
            _canopyMesh = BuildCanopyMesh();
            _spots = ComputeSpots(district.Data);
            district.Model.Changed += Rebuild;
            Rebuild();
        }

        // The trees of a saved plan left of the swipe divider; null: none (today).
        public void SetLeft(InterventionModel.Snapshot plan)
        {
            _leftPlan = plan;
            Fill(_left, _leftCanopies, plan == null ? null : (System.Func<Intervention, int, float>)((k, b) => InterventionModel.Share(plan, k, b)));
        }

        public int TreeCount => _visible.Count;
        public int LeftTreeCount => _left.Count;
        public int CanopyCount => _canopies.Count;

        float _crown = 1f;

        void Rebuild()
        {
            var model = _district.Model;
            _crown = Mathf.Sqrt(model.TreeGrowth);
            Fill(_visible, _canopies, model.Share);
        }

        void Fill(List<Matrix4x4> list, List<Matrix4x4> canopies, System.Func<Intervention, int, float> share)
        {
            list.Clear();
            canopies.Clear();
            if (share == null) return;
            for (int block = 0; block < _spots.Length; block++)
            {
                // Street trees and pocket parks both show as trees in the block.
                float s = Mathf.Clamp01(share(Intervention.Trees, block) + share(Intervention.PocketPark, block));
                int n = Mathf.RoundToInt(s * _spots[block].Count);
                int shades = Mathf.RoundToInt(share(Intervention.ShadeCanopy, block) * (_spots[block].Count / CanopyEvery));
                for (int i = 0; i < shades; i++)
                    canopies.Add(Matrix4x4.Translate(_spots[block][i * CanopyEvery + CanopyEvery - 1]));
                for (int i = 0; i < n; i++)
                {
                    if (i % CanopyEvery == CanopyEvery - 1 && i / CanopyEvery < shades) continue;
                    var p = _spots[block][i];
                    float scale = (0.8f + 0.4f * Hash(block * 31 + i)) * _crown; // Stable size variation; young trees are smaller.
                    list.Add(Matrix4x4.TRS(p, Quaternion.Euler(0f, 360f * Hash(block + i * 7), 0f),
                                           Vector3.one * scale));
                }
            }
        }

        void Update()
        {
            Draw(_visible, _params, _mesh);
            Draw(_canopies, _params, _canopyMesh);
            if (!_district.SwipeOn) return;
            Draw(_left, _leftParams, _mesh);
            Draw(_leftCanopies, _leftParams, _canopyMesh);
        }

        void Draw(List<Matrix4x4> list, RenderParams rp, Mesh mesh)
        {
            for (int start = 0; start < list.Count; start += BatchSize)
            {
                int count = Mathf.Min(BatchSize, list.Count - start);
                list.CopyTo(start, _batch, 0, count);
                Graphics.RenderMeshInstanced(rp, mesh, 0, _batch, count);
            }
        }

        // Street-tree spots from OSM kerbs where the block has any (v1.5); elsewhere, as before,
        // symbolic spots outside the footprints (yards, squares).
        static List<Vector3>[] ComputeSpots(DistrictData d)
        {
            var spots = ComputeSymbolicSpots(d);
            if (!d.HasTreeSpots) return spots;
            for (int block = 0; block < d.BlockCount; block++)
            {
                int n = d.blocks.treeSpotCount[block];
                if (n == 0) continue;
                int s = d.blocks.treeSpotStart[block];
                var list = new List<Vector3>(n);
                for (int i = 0; i < n; i++) list.Add(new Vector3(d.treeSpots.xz[2 * (s + i)], 0f, d.treeSpots.xz[2 * (s + i) + 1]));
                // Spread the first ones along the block, so a light share does not fill one street first.
                spots[block] = list.OrderBy(p => Hash(Mathf.RoundToInt(p.x * 10f) * 7919 + Mathf.RoundToInt(p.z * 10f))).ToList();
            }
            return spots;
        }

        public int SpotCount(int block) => _spots[block].Count;

        static List<Vector3>[] ComputeSymbolicSpots(DistrictData d)
        {
            // Buildings per block, so each candidate spot is only tested against nearby footprints.
            var byBlock = new List<int>[d.BlockCount];
            for (int i = 0; i < d.BlockCount; i++) byBlock[i] = new List<int>();
            for (int b = 0; b < d.buildings.count; b++) byBlock[d.buildings.blockIndex[b]].Add(b);

            var spots = new List<Vector3>[d.BlockCount];
            float margin = CanopyDiameter / 2f;
            for (int block = 0; block < d.BlockCount; block++)
            {
                spots[block] = new List<Vector3>();
                int row = block / d.cols, col = block % d.cols;
                for (int attempt = 0; attempt < MaxTreesPerBlock * 4 && spots[block].Count < MaxTreesPerBlock; attempt++)
                {
                    float x = (col + Hash(block * 97 + attempt * 2)) * d.blockSize;
                    float z = (row + Hash(block * 89 + attempt * 2 + 1)) * d.blockSize;
                    if (!InsideAnyNearbyBuilding(d, byBlock, row, col, x, z, margin))
                        spots[block].Add(new Vector3(x, 0f, z));
                }
            }
            return spots;
        }

        static bool InsideAnyNearbyBuilding(DistrictData d, List<int>[] byBlock, int row, int col,
                                            float x, float z, float margin)
        {
            // Footprints are assigned to blocks by centroid, so neighbours can overlap this block.
            for (int r = row - 1; r <= row + 1; r++)
            for (int c = col - 1; c <= col + 1; c++)
            {
                if (r < 0 || r >= d.rows || c < 0 || c >= d.cols) continue;
                foreach (int b in byBlock[r * d.cols + c])
                    if (PointInFootprint(d.buildings, b, x, z) ||
                        PointInFootprint(d.buildings, b, x + margin, z) ||
                        PointInFootprint(d.buildings, b, x - margin, z) ||
                        PointInFootprint(d.buildings, b, x, z + margin) ||
                        PointInFootprint(d.buildings, b, x, z - margin))
                        return true;
            }
            return false;
        }

        internal static bool PointInFootprint(BuildingArrays b, int building, float x, float z)
        {
            int start = b.vertexStart[building], n = b.vertexCount[building];
            bool inside = false;
            for (int i = 0, j = n - 1; i < n; j = i++)
            {
                float xi = b.xz[2 * (start + i)], zi = b.xz[2 * (start + i) + 1];
                float xj = b.xz[2 * (start + j)], zj = b.xz[2 * (start + j) + 1];
                if ((zi > z) != (zj > z) && x < (xj - xi) * (z - zi) / (zj - zi) + xi)
                    inside = !inside;
            }
            return inside;
        }

        // Deterministic 0..1 hash so trees stay put between repaints and sessions.
        static float Hash(int n)
        {
            unchecked
            {
                uint h = (uint)n * 747796405u + 2891336453u;
                h = ((h >> (int)((h >> 28) + 4u)) ^ h) * 277803737u;
                return ((h >> 22) ^ h) / (float)uint.MaxValue;
            }
        }

        // A light roof on four posts, 8 x 8 m.
        static Mesh BuildCanopyMesh()
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            var cube = go.GetComponent<MeshFilter>().sharedMesh;
            Destroy(go);
            CombineInstance Box(Vector3 at, Vector3 size) => new CombineInstance { mesh = cube, transform = Matrix4x4.TRS(at, Quaternion.identity, size) };
            var parts = new List<CombineInstance> { Box(new Vector3(0f, 4.2f, 0f), new Vector3(8f, 0.3f, 8f)) };
            foreach (float x in new[] { -3.6f, 3.6f })
                foreach (float z in new[] { -3.6f, 3.6f })
                    parts.Add(Box(new Vector3(x, 2f, z), new Vector3(0.25f, 4f, 0.25f)));
            var mesh = new Mesh { name = "ShadeCanopy" };
            mesh.CombineMeshes(parts.ToArray(), true, true);
            var colors = new Color32[mesh.vertexCount];
            Color32 fabric = new Color(0.90f, 0.84f, 0.98f), posts = new Color(0.35f, 0.35f, 0.40f);
            for (int i = 0; i < colors.Length; i++) colors[i] = i < cube.vertexCount ? fabric : posts;
            mesh.colors32 = colors;
            return mesh;
        }

        static Mesh BuildTreeMesh()
        {
            // Trunk (brown cylinder) + canopy (green sphere), combined into one vertex-coloured mesh.
            var trunkGo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            var canopyGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            var trunk = trunkGo.GetComponent<MeshFilter>().sharedMesh;
            var canopy = canopyGo.GetComponent<MeshFilter>().sharedMesh;
            Destroy(trunkGo);
            Destroy(canopyGo);

            var mesh = new Mesh { name = "PlaceholderTree" };
            mesh.CombineMeshes(new[]
            {
                new CombineInstance
                {
                    mesh = trunk,
                    transform = Matrix4x4.TRS(new Vector3(0f, 1.5f, 0f), Quaternion.identity,
                                              new Vector3(0.5f, 1.5f, 0.5f)),
                },
                new CombineInstance
                {
                    mesh = canopy,
                    transform = Matrix4x4.TRS(new Vector3(0f, 5f, 0f), Quaternion.identity,
                                              new Vector3(CanopyDiameter, 4.5f, CanopyDiameter)),
                },
            }, true, true);

            var colors = new Color32[mesh.vertexCount];
            Color32 bark = new Color(0.40f, 0.29f, 0.20f), leaves = new Color(0.30f, 0.52f, 0.24f);
            for (int i = 0; i < colors.Length; i++) colors[i] = i < trunk.vertexCount ? bark : leaves;
            mesh.colors32 = colors;
            return mesh;
        }
    }
}
