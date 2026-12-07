using System.Collections.Generic;
using UnityEngine;

namespace CoolCairo
{
    // Open space for public use, before and after a plan (app v1.5), after SDG 11.7.1:
    //   - share of the district's land that is public open space (OpenStreetMap parks, gardens,
    //     playgrounds, squares; streets not counted), plus the plan's pocket parks;
    //   - residents within 300 m (straight line) of an open space of at least 1 ha (WHO Europe's
    //     proposed indicator). Pocket parks in touching blocks count together; a group reaching
    //     1 ha counts from its block centres less half a block.
    // UN-Habitat's planning guide gives 15-20 % of land to open public space.
    public static class OpenSpaceIndicator
    {
        public const float GuideShareLow = 0.15f, GuideShareHigh = 0.20f;

        public readonly struct Result
        {
            public readonly float ShareBefore, ShareAfter, WithinBefore, WithinAfter, ParkM2;
            public readonly int NewLargeGroups;

            public Result(float shareBefore, float shareAfter, float withinBefore, float withinAfter, float parkM2, int groups)
            {
                ShareBefore = shareBefore;
                ShareAfter = shareAfter;
                WithinBefore = withinBefore;
                WithinAfter = withinAfter;
                ParkM2 = parkM2;
                NewLargeGroups = groups;
            }
        }

        public static Result Compute(DistrictData d, InterventionModel model)
        {
            var b = d.blocks;
            var info = d.openSpace;
            float land = 0f, open = 0f, park = 0f, residents = 0f, within = 0f;
            var parkArea = new float[d.BlockCount];
            for (int i = 0; i < d.BlockCount; i++)
            {
                if (!model.IsValid(i)) continue;
                land += d.blockSize * d.blockSize;
                open += b.openSpaceM2[i];
                parkArea[i] = model.TreatedAreaM2(Intervention.PocketPark, i);
                park += parkArea[i];
            }

            // Groups of touching blocks with pocket parks; those of 1 ha or more are new large spaces.
            var large = new List<int>();
            int groups = 0;
            var seen = new bool[d.BlockCount];
            var stack = new Stack<int>();
            for (int i = 0; i < d.BlockCount; i++)
            {
                if (seen[i] || parkArea[i] <= 0f) continue;
                var group = new List<int>();
                float area = 0f;
                stack.Push(i);
                seen[i] = true;
                while (stack.Count > 0)
                {
                    int k = stack.Pop();
                    group.Add(k);
                    area += parkArea[k];
                    int r = k / d.cols, c = k % d.cols;
                    foreach (var (nr, nc) in new[] { (r - 1, c), (r + 1, c), (r, c - 1), (r, c + 1) })
                    {
                        if (nr < 0 || nr >= d.rows || nc < 0 || nc >= d.cols) continue;
                        int n = nr * d.cols + nc;
                        if (seen[n] || parkArea[n] <= 0f) continue;
                        seen[n] = true;
                        stack.Push(n);
                    }
                }
                if (area >= info.largeM2) { large.AddRange(group); groups++; }
            }

            float withinAfter = 0f;
            for (int i = 0; i < d.BlockCount; i++)
            {
                if (!model.IsValid(i)) continue;
                float pop = Mathf.Max(0f, b.population[i]);
                residents += pop;
                bool before = b.openSpaceLargeDistM[i] <= info.largeAccessM;
                if (before) within += pop;
                bool after = before;
                if (!after)
                {
                    var centre = d.BlockCentre(i);
                    foreach (int k in large)
                        if (Vector3.Distance(centre, d.BlockCentre(k)) - d.blockSize / 2f <= info.largeAccessM) { after = true; break; }
                }
                if (after) withinAfter += pop;
            }
            return new Result(land > 0f ? open / land : 0f, land > 0f ? (open + park) / land : 0f,
                              residents > 0f ? within / residents : 0f, residents > 0f ? withinAfter / residents : 0f,
                              park, groups);
        }

        // Street trees: the plan's planted canopy in trees of 6 m crowns, against the OSM kerb spots
        // of the same blocks (the model plants on dark ground, which also counts car parks and yards).
        public const float CrownDiameterM = 6f;
        public static float CrownM2 => Mathf.PI * CrownDiameterM * CrownDiameterM / 4f;

        public static (int needed, int room, int blocks) StreetTrees(DistrictData d, InterventionModel model)
        {
            float canopy = 0f;
            int room = 0, blocks = 0;
            for (int i = 0; i < d.BlockCount; i++)
            {
                if (model.Share(Intervention.Trees, i) <= 0f) continue;
                canopy += model.TreatedAreaM2(Intervention.Trees, i);
                room += d.TreeSpots(i);
                blocks++;
            }
            return (Mathf.RoundToInt(canopy / CrownM2), room, blocks);
        }

        public static string TreesLine(DistrictData d, InterventionModel model)
        {
            if (!d.HasTreeSpots) return "";
            var (needed, room, blocks) = StreetTrees(d, model);
            if (blocks == 0) return "";
            string fits = needed <= room
                ? $"<color=#4CD08A>the streets of those {blocks} blocks have room for {room:N0}</color>"
                : $"<color=#FFB547>the streets of those {blocks} blocks have room for {room:N0}; the rest needs yards, car parks or squares</color>";
            return $"Street trees: the plan's canopy is ≈ {needed:N0} trees of {CrownDiameterM:0} m crowns; {fits} " +
                   $"(OSM kerbs, {d.treeSpots.spacingM:0} m apart, off crossings and buildings).";
        }

        // One line for the plan panel.
        public static string Line(DistrictData d, InterventionModel model)
        {
            if (!d.HasOpenSpace) return "";
            var r = Compute(d, model);
            string share = model.HasPlan && r.ParkM2 > 0f
                ? $"{100f * r.ShareBefore:0.0}% → {100f * r.ShareAfter:0.0}%"
                : $"{100f * r.ShareBefore:0.0}%";
            string within = r.WithinAfter > r.WithinBefore + 1e-4f
                ? $"{100f * r.WithinBefore:0}% → {100f * r.WithinAfter:0}%"
                : $"{100f * r.WithinBefore:0}%";
            return $"<color=#E6F1FF>Open space (SDG 11.7.1): {share} of the land</color> " +
                   $"(UN-Habitat guide {100f * GuideShareLow:0}–{100f * GuideShareHigh:0}%) · residents within " +
                   $"{d.openSpace.largeAccessM:0} m of a 1 ha+ space: {within}. OpenStreetMap, streets not counted; straight line.";
        }
    }
}
