using System;
using UnityEngine;

namespace CoolCairo
{
    // The numbers behind the analysis charts (app v1.6), from analysis/report/chart_data.py:
    // Resources/Districts/<key>/charts.json. The app draws the charts itself from these.
    [Serializable]
    public class ChartData
    {
        public int schemaVersion;
        public string district;
        public Density fit, fitEnmap;
        public Interventions interventions;
        public Hyperspectral hyperspectral;
        public Growth growth;
        public SurfaceAir surfaceAir;

        [Serializable]
        public class Density
        {
            public float r2, mae, lo, hi;
            public int n, bins;
            public int[] counts;   // bins × bins, row = predicted (from the bottom), column = measured
            public bool Has => bins > 0 && counts != null && counts.Length == bins * bins;
        }

        [Serializable]
        public class Measure
        {
            public string name, detail;
            public float pct;
        }

        [Serializable]
        public class Interventions
        {
            public Measure[] measures;
            public Measure targeted;
            public bool Has => measures != null && measures.Length > 0;
        }

        [Serializable]
        public class HyperRow
        {
            public string name;
            public float[] r2;
        }

        [Serializable]
        public class Hyperspectral
        {
            public int[] tilesM;
            public HyperRow[] rows;
            public bool Has => tilesM != null && tilesM.Length > 0 && rows != null && rows.Length > 0;
        }

        [Serializable]
        public class GrowthClass
        {
            public string key, name;
            public float meanC;
            public int blocks;
        }

        [Serializable]
        public class Growth
        {
            public int[] years;
            public float[] areaKm2;
            public float referenceC;
            public GrowthClass[] classes;
            public bool Has => years != null && areaKm2 != null && years.Length > 1 && years.Length == areaKm2.Length;
        }

        // A mean summer day (v1.11, make_surface_air.py): air at Cairo Airport and ERA5-Land ground by
        // hour, and the district's Landsat surface temperature at the morning overpass.
        [Serializable]
        public class SurfaceAir
        {
            public float[] airStation, groundEra5;
            public float overpassHour, surfaceMeanC, surfaceLoC, surfaceHiC, airAtOverpassC, airPeakC;
            public int airPeakHour, nScenes, utcOffsetH;
            public int[] years;
            public string station;
            public bool Has => airStation != null && airStation.Length == 24 && groundEra5 != null && groundEra5.Length == 24 && surfaceMeanC > 0;
        }

        public static ChartData Load(string key)
        {
            var asset = Resources.Load<TextAsset>($"Districts/{key}/charts");
            if (asset == null) return null;
            try { return JsonUtility.FromJson<ChartData>(asset.text); }
            catch (Exception e) { Debug.LogWarning($"charts.json for {key}: {e.Message}"); return null; }
        }
    }
}
