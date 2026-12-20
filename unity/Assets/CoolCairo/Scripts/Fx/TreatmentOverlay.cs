using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace CoolCairo
{
    // Coloured rings around every block a measure has been painted on, in every view, so a plan
    // stays visible even where its temperature change is too small to see in the colours.
    // One ring per measure, nested inside each other; a ring is thicker the larger the share of
    // the block that is treated. Rebuilt only when the plan changes.
    public class TreatmentOverlay : MonoBehaviour
    {
        [SerializeField] DistrictView district;
        [SerializeField] Material material;   // CoolCairo/VertexColorUnlit

        // Same order and colours as the tool dock and the legend key.
        public static readonly (Intervention kind, Color color, string label)[] Measures =
        {
            (Intervention.CoolRoof, new Color(0.66f, 0.93f, 1.00f), "Cool roofs"),        // #A8EEFF
            (Intervention.CoolPavement, new Color(0.25f, 0.62f, 0.85f), "Cool pavements"), // #409ED9
            (Intervention.Trees, new Color(0.30f, 0.82f, 0.54f), "Street trees"),          // #4CD08A
            (Intervention.PocketPark, new Color(0.75f, 0.90f, 0.35f), "Pocket parks"),     // #BFE659
            (Intervention.ShadeCanopy, new Color(0.78f, 0.62f, 0.98f), "Shade canopies"),  // #C79EFA
            (Intervention.StreetWatering, new Color(0.20f, 0.42f, 1.00f), "Street watering"), // #336BFF
        };

        const float MinWidth = 2.5f, MaxWidth = 7f, Gap = 1.5f;   // metres
        const float Lift = 0.5f;                                   // below the hover outline

        Mesh _mesh, _leftMesh;
        GameObject _leftGo;
        bool _dirty = true;
        // Before/after swipe: the current plan's rings stay right of the divider, a saved plan's
        // rings left of it (today has none).
        InterventionModel.Snapshot _leftPlan;

        public int RingCount { get; private set; }   // rings drawn now (self-test)
        public int LeftRingCount { get; private set; }

        // Built on first use: SwipeView can call SetLeft before this Start runs (script order
        // follows the scene's object order, which the setup rewrites).
        void Start() => EnsureBuilt();

        void EnsureBuilt()
        {
            if (_mesh != null) return;
            var go = new GameObject("TreatmentRings", typeof(MeshFilter), typeof(MeshRenderer));
            go.transform.SetParent(transform, false);
            _mesh = MakeRenderer(go, 1f);
            _leftGo = new GameObject("TreatmentRingsLeft", typeof(MeshFilter), typeof(MeshRenderer));
            _leftGo.transform.SetParent(transform, false);
            _leftMesh = MakeRenderer(_leftGo, -1f);
            _leftGo.SetActive(false);
            district.Model.Changed += MarkDirty;
        }

        void OnDestroy()
        {
            if (district != null && district.Model != null) district.Model.Changed -= MarkDirty;
        }

        Mesh MakeRenderer(GameObject go, float side)
        {
            var r = go.GetComponent<MeshRenderer>();
            var m = new Material(material);
            m.SetFloat("_Side", side);
            r.sharedMaterial = m;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            var mesh = new Mesh { name = go.name };
            mesh.MarkDynamic();
            go.GetComponent<MeshFilter>().sharedMesh = mesh;
            return mesh;
        }

        // The rings of a saved plan left of the swipe divider; null (today) or swipe off: none.
        public void SetLeft(bool swipeOn, InterventionModel.Snapshot plan)
        {
            EnsureBuilt();
            _leftPlan = plan;
            _leftGo.SetActive(swipeOn && plan != null);
            LeftRingCount = plan == null ? 0 : Build(_leftMesh, (k, b) => InterventionModel.Share(plan, k, b));
        }

        void MarkDirty() => _dirty = true;

        void LateUpdate()
        {
            if (!_dirty) return;
            _dirty = false;
            Rebuild();
        }

        void Rebuild() => RingCount = Build(_mesh, district.Model.Share);

        int Build(Mesh mesh, System.Func<Intervention, int, float> share)
        {
            var d = district.Data;
            int rings = 0;
            var verts = new List<Vector3>();
            var colors = new List<Color>();
            var tris = new List<int>();
            for (int b = 0; b < d.BlockCount; b++)
            {
                float inset = 0f;
                foreach (var (kind, color, _) in Measures)
                {
                    float s = share(kind, b);
                    if (s < 0.01f) continue;
                    float w = Mathf.Min(Mathf.Lerp(MinWidth, MaxWidth, s), d.blockSize / 2f - inset);
                    if (w < 0.5f) continue;   // six full rings do not fit a block
                    Ring(d, b, inset, w, color, verts, colors, tris);
                    inset += w + Gap;
                    rings++;
                }
            }
            mesh.Clear();
            mesh.indexFormat = verts.Count > 65000 ? IndexFormat.UInt32 : IndexFormat.UInt16;
            mesh.SetVertices(verts);
            mesh.SetColors(colors);
            mesh.SetTriangles(tris, 0);
            mesh.RecalculateBounds();
            return rings;
        }

        // Four strips along the inside of the block's edges, `inset` metres in from the edge.
        static void Ring(DistrictData d, int b, float inset, float w, Color c,
                         List<Vector3> v, List<Color> col, List<int> t)
        {
            float s = d.blockSize;
            float x0 = (b % d.cols) * s + inset, z0 = (b / d.cols) * s + inset;
            float x1 = x0 + s - 2f * inset, z1 = z0 + s - 2f * inset;
            Strip(v, col, t, x0, z0, x1, z0 + w, c);
            Strip(v, col, t, x0, z1 - w, x1, z1, c);
            Strip(v, col, t, x0, z0 + w, x0 + w, z1 - w, c);
            Strip(v, col, t, x1 - w, z0 + w, x1, z1 - w, c);
        }

        static void Strip(List<Vector3> v, List<Color> col, List<int> t,
                          float xa, float za, float xb, float zb, Color c)
        {
            int i = v.Count;
            v.Add(new Vector3(xa, Lift, za));
            v.Add(new Vector3(xa, Lift, zb));
            v.Add(new Vector3(xb, Lift, zb));
            v.Add(new Vector3(xb, Lift, za));
            for (int k = 0; k < 4; k++) col.Add(c);
            t.Add(i); t.Add(i + 1); t.Add(i + 2);
            t.Add(i); t.Add(i + 2); t.Add(i + 3);
        }
    }
}
