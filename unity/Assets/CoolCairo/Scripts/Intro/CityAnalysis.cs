using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace CoolCairo
{
    // ANALYZE for a searched place that has no district yet, in two steps:
    //   1. Check (works anywhere, needs internet): how many clear summer Landsat and Sentinel-2
    //      scenes the archive has over the point (Microsoft Planetary Computer, the pipeline's own
    //      source), how many OpenStreetMap buildings the ~2.2 km district holds (Overpass), and
    //      whether WorldPop has the country (else the pipeline uses GHS-POP), and whether one of
    //      Planet's free Tanager hyperspectral scenes (open data, CC BY 4.0) covers the point: an
    //      offline lookup in Resources/tanager_open_index.json (analysis/tools/make_tanager_open_index.py).
    //   2. Run: starts analysis/analyze_city.py in the background, from the repository and its
    //      Python environment when the app runs inside it, else from the analysis bundled next
    //      to the exe (<exe folder>/Analysis: its own Python + the pipeline, made by
    //      analysis/tools/make_analysis_bundle.py). It writes the city config, runs the pipeline
    //      and leaves district.json + city.json in <app data>/Cities/<key>; the app follows its
    //      status.json and lists the place as analysed when it is done. With neither, the button
    //      saves a request file with the command to run instead.
    public class CityAnalysis
    {
        public enum Phase { Idle, Checking, Checked, Running, Done, Failed, Requested }

        public const int MinScenes = 8;        // clear summer scenes for a stable median
        public const int MinBuildings = 200;   // enough footprints for a 3D district
        const string Stac = "https://planetarycomputer.microsoft.com/api/stac/v1/search";
        // The main Overpass server, then a mirror: both are often at capacity.
        static readonly string[] Overpass = { "https://overpass-api.de/api/interpreter", "https://overpass.kumi.systems/api/interpreter" };
        const string Reverse = "https://nominatim.openstreetmap.org/reverse?format=jsonv2&zoom=10&addressdetails=1";
        const string UserAgent = "CoolCairo/1.5 (urban heat planning tool)";
        static readonly int[] Years = { 2023, 2024, 2025 };

        public string Key, Name;
        public float Lat, Lon;
        public string Iso2, Iso3, Country;
        public int Landsat = -1, Sentinel2 = -1, Buildings = -1;   // -1 not checked yet, -2 lookup failed
        public int WorldPop = -1;                                  // 1 yes, 0 no (GHS-POP instead), -2 unknown
        public List<TanagerScene> Tanager;                         // free Tanager scenes over the point; null not checked
        public string CheckError;
        public Phase State;
        public string Stage = "", Detail = "";
        public int Step, Steps = 4;
        public int ElapsedSeconds;
        public CityCatalog.City Result;   // the analysed city, once done
        // The heat model's held-out score once done (district.json "model"): R2 and mean error on
        // 1 km areas it never saw, and which model ("v3-sentinel2" from app v1.11). R2 -1 unknown.
        public float ModelR2 = -1f, ModelMae = -1f;
        public string HeatModel = "";

        public string Dir => Path.Combine(CityCatalog.UserDir, Key);
        public bool Ready => Landsat >= MinScenes && Sentinel2 >= MinScenes && (Buildings >= MinBuildings || Buildings == -2);

        // Every analysis started this session or left running by an earlier one.
        public static readonly List<CityAnalysis> Jobs = new List<CityAnalysis>();

        // ---------- the place ----------

        // The job for a searched place: one already under way within a district's radius, else a new one.
        public static CityAnalysis For(GlobeSearch.Result r)
        {
            LoadPending();
            var near = Jobs.FirstOrDefault(j => GlobeSearch.DistanceKm(j.Lat, j.Lon, r.Lat, r.Lon) <= GlobeSearch.DistrictRadiusKm);
            if (near != null) return near;
            var job = new CityAnalysis { Name = ShortName(r.Name), Lat = r.Lat, Lon = r.Lon, Iso2 = r.CountryCode };
            job.Key = UniqueKey(r.City != null && !r.City.Live ? r.City.Key : Slug(job.Name));
            return job;
        }

        public static CityAnalysis Find(GlobeSearch.Result r)
        {
            LoadPending();
            return Jobs.FirstOrDefault(j => GlobeSearch.DistanceKm(j.Lat, j.Lon, r.Lat, r.Lon) <= GlobeSearch.DistrictRadiusKm);
        }

        // "Jeddah, Saudi Arabia" -> "Jeddah"; typed coordinates keep their text until the reverse lookup names them.
        public static string ShortName(string name) => (name ?? "").Split(',')[0].Trim();

        public static string Slug(string name)
        {
            var sb = new StringBuilder();
            foreach (char ch in (name ?? "").Normalize(NormalizationForm.FormD).ToLowerInvariant())
            {
                if (ch >= 'a' && ch <= 'z' || ch >= '0' && ch <= '9') sb.Append(ch);
                else if ((ch == ' ' || ch == '-' || ch == '_' || ch == '.') && sb.Length > 0 && sb[sb.Length - 1] != '_') sb.Append('_');
            }
            var s = sb.ToString().Trim('_');
            return s.Length == 0 ? "place" : s.Length > 40 ? s.Substring(0, 40) : s;
        }

        static string UniqueKey(string key)
        {
            string k = key;
            for (int n = 2; CityCatalog.All.Any(c => c.Key == k && c.Live) || Directory.Exists(Path.Combine(CityCatalog.UserDir, k)) || Jobs.Any(j => j.Key == k); n++)
                k = $"{key}_{n}";
            return k;
        }

        // "SA" -> "SAU" (WorldPop names its files by ISO 3166 alpha-3).
        public static string ToIso3(string iso2)
        {
            if (string.IsNullOrEmpty(iso2)) return null;
            try { return new RegionInfo(iso2.ToUpperInvariant()).ThreeLetterISORegionName.ToUpperInvariant(); }
            catch (ArgumentException) { return null; }
        }

        // Square of 2 x halfKm around the point: [min lon, min lat, max lon, max lat] (as analyze_city.py).
        public static float[] Bbox(float lat, float lon, float halfKm)
        {
            float dlat = halfKm / 111.32f, dlon = halfKm / (111.32f * Mathf.Cos(lat * Mathf.Deg2Rad));
            return new[] { lon - dlon, lat - dlat, lon + dlon, lat + dlat };
        }

        static string F(float v) => v.ToString("0.#####", CultureInfo.InvariantCulture);

        // ---------- step 1: the archive check ----------

        public IEnumerator Check()
        {
            State = Phase.Checking;
            CheckError = null;
            Landsat = Sentinel2 = Buildings = WorldPop = -1;
            Tanager = TanagerOpenAt(Lat, Lon);
            // Country (for WorldPop) and a proper name for typed coordinates. Nominatim: one request
            // per second, and the search itself may have just used one.
            yield return new WaitForSeconds(1.1f);
            using (var req = UnityWebRequest.Get($"{Reverse}&lat={F(Lat)}&lon={F(Lon)}"))
            {
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept-Language", "en");
                req.timeout = 10;
                yield return req.SendWebRequest();
                if (req.result == UnityWebRequest.Result.Success)
                {
                    string t = req.downloadHandler.text;
                    Iso2 = Field(t, "country_code") ?? Iso2;
                    Country = Field(t, "country");
                    string place = Field(t, "city") ?? Field(t, "town") ?? Field(t, "municipality") ?? Field(t, "county") ?? Field(t, "state");
                    if (place != null && Regex.IsMatch(Name ?? "", @"^\s*-?\d")) Name = place;   // typed coordinates
                }
            }
            if (string.IsNullOrEmpty(Iso2))
            {
                CheckError = L.T("No internet, or no country at this point (the sea?). The check needs internet.");
                State = Phase.Idle;
                yield break;
            }
            Iso3 = ToIso3(Iso2);

            int landsat = 0, s2 = 0;
            bool stacOk = true;
            foreach (int year in Years)
            {
                int n = -1;
                yield return Scenes("landsat-c2-l2", year, "\"platform\":{\"in\":[\"landsat-8\",\"landsat-9\"]},", c => n = c);
                if (n < 0) { stacOk = false; break; }
                landsat += n;
                Landsat = landsat;
                yield return Scenes("sentinel-2-l2a", year, "", c => n = c);
                if (n < 0) { stacOk = false; break; }
                s2 += n;
                Sentinel2 = s2;
            }
            if (!stacOk)
            {
                Landsat = Sentinel2 = -2;
                CheckError = L.T("The satellite archive (Planetary Computer) did not answer; try again.");
            }

            var b = Bbox(Lat, Lon, 1.1f);
            string q = $"[out:json][timeout:25];(way[\"building\"]({F(b[1])},{F(b[0])},{F(b[3])},{F(b[2])});" +
                       $"relation[\"building\"]({F(b[1])},{F(b[0])},{F(b[3])},{F(b[2])}););out count;";
            Buildings = -2;
            foreach (string server in Overpass)
            {
                var form = new WWWForm();
                form.AddField("data", q);
                using (var req = UnityWebRequest.Post(server, form))
                {
                    req.SetRequestHeader("User-Agent", UserAgent);
                    req.timeout = 30;
                    yield return req.SendWebRequest();
                    var m = req.result == UnityWebRequest.Result.Success
                        ? Regex.Match(req.downloadHandler.text, "\"total\"\\s*:\\s*\"?(\\d+)") : Match.Empty;
                    if (m.Success) { Buildings = int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture); break; }
                }
            }

            if (Iso3 == null) WorldPop = 0;
            else
                using (var req = UnityWebRequest.Head(WorldPopUrl(Iso3)))
                {
                    req.timeout = 15;
                    yield return req.SendWebRequest();
                    WorldPop = req.result == UnityWebRequest.Result.Success ? 1
                             : req.responseCode == 404 ? 0 : -2;
                }
            State = Phase.Checked;
        }

        // ---------- free Tanager hyperspectral scenes ----------

        [Serializable] public class TanagerIndex { public string source, licence, made; public TanagerScene[] scenes; }
        [Serializable] public class TanagerScene
        {
            public string id, collection, datetime, srHref;
            public float cloud;
            public long srBytes;
            public float[] lon, lat;   // the footprint ring, filled from "ring" when the index loads
        }
        [Serializable] class RawIndex { public string source, licence, made; public RawScene[] scenes; }
        [Serializable] class RawScene { public string id, collection, datetime, srHref; public float cloud; public long srBytes; }

        static TanagerIndex s_tanager;

        // Planet's open Tanager catalogue as shipped with the app (null if the file is missing).
        public static TanagerIndex TanagerOpen
        {
            get
            {
                if (s_tanager != null) return s_tanager;
                var file = Resources.Load<TextAsset>("tanager_open_index");
                if (file == null) return null;
                var raw = JsonUtility.FromJson<RawIndex>(file.text);
                // JsonUtility cannot read nested arrays, so the rings are parsed by hand, in order.
                var rings = Regex.Matches(file.text, "\"ring\":\\[(\\[[^\\]]*\\](?:,\\[[^\\]]*\\])*)\\]");
                var scenes = new List<TanagerScene>();
                for (int i = 0; i < raw.scenes.Length && i < rings.Count; i++)
                {
                    var nums = Regex.Matches(rings[i].Groups[1].Value, "-?\\d+(?:\\.\\d+)?")
                        .Cast<Match>().Select(m => float.Parse(m.Value, CultureInfo.InvariantCulture)).ToArray();
                    var r = raw.scenes[i];
                    scenes.Add(new TanagerScene
                    {
                        id = r.id, collection = r.collection, datetime = r.datetime, srHref = r.srHref,
                        cloud = r.cloud, srBytes = r.srBytes,
                        lon = nums.Where((_, k) => k % 2 == 0).ToArray(), lat = nums.Where((_, k) => k % 2 == 1).ToArray(),
                    });
                }
                return s_tanager = new TanagerIndex { source = raw.source, licence = raw.licence, made = raw.made, scenes = scenes.ToArray() };
            }
        }

        // The free scenes whose footprint holds the point, clearest first.
        public static List<TanagerScene> TanagerOpenAt(float lat, float lon)
        {
            var index = TanagerOpen;
            if (index == null) return new List<TanagerScene>();
            return index.scenes.Where(t => Inside(t.lon, t.lat, lon, lat)).OrderBy(t => t.cloud).ToList();
        }

        static bool Inside(float[] xs, float[] ys, float x, float y)
        {
            bool c = false;
            for (int i = 0, j = xs.Length - 1; i < xs.Length; j = i++)
                if ((ys[i] > y) != (ys[j] > y) && x < (xs[j] - xs[i]) * (y - ys[i]) / (ys[j] - ys[i]) + xs[i]) c = !c;
            return c;
        }

        public static string WorldPopUrl(string iso3) =>
            $"https://data.worldpop.org/GIS/Population/Global_2015_2030/R2025A/2024/{iso3}/v1/100m/constrained/{iso3.ToLowerInvariant()}_pop_2024_CN_100m_R2025A_v1.tif";

        // Clear (cloud < 10 %, the pipeline's limit) June–August scenes of one year over the point.
        IEnumerator Scenes(string collection, int year, string extraQuery, Action<int> done)
        {
            string body = "{\"collections\":[\"" + collection + "\"]," +
                          $"\"intersects\":{{\"type\":\"Point\",\"coordinates\":[{F(Lon)},{F(Lat)}]}}," +
                          $"\"datetime\":\"{year}-06-01T00:00:00Z/{year}-08-31T23:59:59Z\"," +
                          "\"query\":{" + extraQuery + "\"eo:cloud_cover\":{\"lt\":10}}," +
                          "\"limit\":500,\"fields\":{\"include\":[\"id\",\"properties.datetime\"],\"exclude\":[\"assets\",\"links\",\"geometry\",\"bbox\"]}}";
            using (var req = new UnityWebRequest(Stac, "POST"))
            {
                req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body));
                req.downloadHandler = new DownloadHandlerBuffer();
                req.SetRequestHeader("Content-Type", "application/json");
                req.timeout = 20;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success) { done(-1); yield break; }
                done(Regex.Matches(req.downloadHandler.text, "\"datetime\"\\s*:").Count);
            }
        }

        static string Field(string json, string name)
        {
            var m = Regex.Match(json, "\"" + Regex.Escape(name) + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"");
            return m.Success ? Regex.Unescape(m.Groups[1].Value) : null;
        }

        // ---------- step 2: the pipeline ----------

        // The repository root when this app runs from inside it (editor, or unity/Builds/...), with
        // analysis/analyze_city.py and its Python environment; else null.
        public static string RepoRoot
        {
            get
            {
                if (s_repoChecked) return s_repo;
                s_repoChecked = true;
                // `-usebundle`: ignore the repository, as on a PC without it (testing the bundle in place).
                if (Environment.GetCommandLineArgs().Contains("-usebundle")) return s_repo = null;
                var dir = new DirectoryInfo(Application.dataPath);
                for (int i = 0; i < 6 && dir != null; i++, dir = dir.Parent)
                {
                    if (File.Exists(Path.Combine(dir.FullName, "analysis", "analyze_city.py")) &&
                        File.Exists(PythonIn(dir.FullName)))
                        return s_repo = dir.FullName;
                }
                return null;
            }
        }
        static string s_repo;
        static bool s_repoChecked;

        static string PythonIn(string repo) => Path.Combine(repo, "analysis", ".venv", "Scripts", "python.exe");

        // The analysis shipped with the app: <exe folder>/Analysis with python/ and analysis/; else null.
        public static string BundleRoot
        {
            get
            {
                if (s_bundleChecked) return s_bundle;
                s_bundleChecked = true;
                var root = Path.Combine(Directory.GetParent(Application.dataPath).FullName, "Analysis");
                return s_bundle = File.Exists(Path.Combine(root, "python", "python.exe")) &&
                                  File.Exists(Path.Combine(root, "analysis", "analyze_city.py")) ? root : null;
            }
        }
        static string s_bundle;
        static bool s_bundleChecked;

        public static bool CanRun => RepoRoot != null || BundleRoot != null;
        public static bool UsesBundle => RepoRoot == null && BundleRoot != null;

        // (python, script, working folder) for this PC: the repository first, then the bundle.
        static (string python, string script, string work) Runner()
        {
            if (RepoRoot != null)
                return (PythonIn(RepoRoot), Path.Combine(RepoRoot, "analysis", "analyze_city.py"), Path.Combine(RepoRoot, "analysis"));
            if (BundleRoot != null)
                return (Path.Combine(BundleRoot, "python", "python.exe"), Path.Combine(BundleRoot, "analysis", "analyze_city.py"),
                        Path.Combine(BundleRoot, "analysis"));
            return ("analysis/.venv/Scripts/python.exe", "analysis/analyze_city.py", null);
        }

        public string Command(string python, string script) =>
            $"\"{python}\" \"{script}\" --key {Key} --name \"{Name.Replace("\"", "")}\" " +
            $"--lat {F(Lat)} --lon {F(Lon)} --iso3 {Iso3 ?? "XXX"} --out \"{Dir}\"" +
            // The bundle sits in the app's folder, which may be read-only: downloads go to app data.
            (UsesBundle ? $" --cache-dir \"{Path.Combine(Dir, "cache")}\"" : "");

        // Saves request.json (what to analyse and the command); on a PC with the pipeline, starts it.
        public void Start()
        {
            Directory.CreateDirectory(Dir);
            var (python, script, work) = Runner();
            var request = new RequestFile
            {
                key = Key, name = Name, lat = Lat, lon = Lon, iso3 = Iso3 ?? "", landsatScenes = Landsat,
                sentinel2Scenes = Sentinel2, buildings = Buildings, command = Command(python, script),
            };
            File.WriteAllText(Path.Combine(Dir, "request.json"), JsonUtility.ToJson(request, true));
            if (!Jobs.Contains(this)) Jobs.Add(this);
            if (!CanRun) { State = Phase.Requested; return; }
            File.Delete(Path.Combine(Dir, "status.json"));
            var args = Command(python, script).Substring(python.Length + 3);   // drop the quoted python
            var info = new ProcessStartInfo(python, args)
            {
                WorkingDirectory = work,
                UseShellExecute = false,
                CreateNoWindow = true,
            };
            // A Python installed on the PC must not leak into the bundled one.
            info.EnvironmentVariables.Remove("PYTHONPATH");
            info.EnvironmentVariables.Remove("PYTHONHOME");
            info.EnvironmentVariables["MPLCONFIGDIR"] = Path.Combine(Dir, "mpl");
            try
            {
                Process.Start(info);
                State = Phase.Running;
                Stage = "Starting the pipeline";   // English, as the pipeline writes its stages: translated where shown
                Detail = "";
                Step = 0;
            }
            catch (Exception e)
            {
                State = Phase.Failed;
                Detail = L.F($"Could not start Python: {e.Message}");
            }
        }

        [Serializable]
        public class RequestFile
        {
            public string key, name, iso3, command;
            public float lat, lon;
            public int landsatScenes, sentinel2Scenes, buildings;
        }

        [Serializable]
        public class StatusFile
        {
            public string state, stage, detail;
            public int step, steps, elapsedSeconds, pid;
        }

        // The model block's score in district.json, without parsing the whole file into classes.
        public void ReadModelScore()
        {
            string path = Path.Combine(Dir, "district.json");
            if (!File.Exists(path)) return;
            string text = File.ReadAllText(path);
            int at = text.IndexOf("\"model\"", StringComparison.Ordinal);
            if (at < 0) return;
            string model = text.Substring(at, Math.Min(4000, text.Length - at));
            float Num(string key)
            {
                var m = Regex.Match(model, $"\"{key}\":\\s*(-?[0-9.eE+-]+)");
                return m.Success ? float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture) : -1f;
            }
            ModelR2 = Num("r2SpatialCv");
            ModelMae = Num("maeSpatialCv");
            var h = Regex.Match(model, "\"heatModel\":\\s*\"([^\"]*)\"");
            HeatModel = h.Success ? h.Groups[1].Value : "linear-sentinel2";
        }

        // How far to trust a new city's model, from its held-out R2: green from 0.5, amber from
        // 0.3, else "rough" (Cairo's Sentinel-2 v3: 0.70; Alexandria: 0.50; linear models 0.15-0.39).
        public string ModelLine
        {
            get
            {
                if (ModelR2 < 0f) return "";
                string colour = ModelR2 >= 0.5f ? "#4CD08A" : ModelR2 >= 0.3f ? "#FFB547" : "#FF7A59";
                string verdict = ModelR2 >= 0.5f ? L.T("good for comparing plans") : ModelR2 >= 0.3f ? L.T("fair: compare plans, not single blocks")
                               : L.T("rough: treat the numbers as indicative");
                string name = HeatModel == "v3-sentinel2" ? L.T("Heat model v3") : L.T("Heat model (straight-line)");
                return L.F($"{name}: <color={colour}>R² {ModelR2:0.00}</color>, ±{ModelMae:0.0} °C on hidden 1 km areas · {verdict}");
            }
        }

        // Read status.json; on "done" the place joins the city list.
        public void Poll()
        {
            if (State != Phase.Running) return;
            string path = Path.Combine(Dir, "status.json");
            StatusFile s = null;
            try { if (File.Exists(path)) s = JsonUtility.FromJson<StatusFile>(File.ReadAllText(path)); }
            catch (IOException) { return; }   // being replaced right now: next time
            if (s == null) return;
            Stage = s.stage ?? "";
            Detail = s.detail ?? "";
            Step = s.step;
            Steps = Mathf.Max(1, s.steps);
            ElapsedSeconds = s.elapsedSeconds;
            if (s.state == "done")
            {
                Result = CityCatalog.AddUser(Dir);
                ReadModelScore();
                State = Result != null ? Phase.Done : Phase.Failed;
                if (Result == null) Detail = L.F($"Finished, but the district could not be read: {Dir}");
            }
            else if (s.state == "failed") State = Phase.Failed;
            else if (s.pid > 0 && !Alive(s.pid))
            {
                State = Phase.Failed;
                Detail = L.T("The analysis stopped (closed or the PC restarted). Run it again; downloads are cached.");
            }
        }

        static bool Alive(int pid)
        {
            try { return !Process.GetProcessById(pid).HasExited; }
            catch (ArgumentException) { return false; }
            catch (InvalidOperationException) { return false; }
        }

        // Analyses started in an earlier session that are not finished: follow them again.
        static bool s_loaded;
        public static void LoadPending()
        {
            if (s_loaded) return;
            s_loaded = true;
            if (!Directory.Exists(CityCatalog.UserDir)) return;
            foreach (var dir in Directory.GetDirectories(CityCatalog.UserDir))
            {
                string req = Path.Combine(dir, "request.json");
                if (!File.Exists(req) || File.Exists(Path.Combine(dir, "city.json"))) continue;
                RequestFile r;
                try { r = JsonUtility.FromJson<RequestFile>(File.ReadAllText(req)); }
                catch (Exception) { continue; }
                if (r == null || string.IsNullOrEmpty(r.key)) continue;
                var job = new CityAnalysis
                {
                    Key = r.key, Name = r.name, Lat = r.lat, Lon = r.lon, Iso3 = r.iso3,
                    Landsat = r.landsatScenes, Sentinel2 = r.sentinel2Scenes, Buildings = r.buildings,
                    State = File.Exists(Path.Combine(dir, "status.json")) ? Phase.Running : Phase.Requested,
                };
                Jobs.Add(job);
                job.Poll();
            }
        }

        // For the self-test: forget every job (files stay).
        public static void ResetForTest()
        {
            Jobs.Clear();
            s_loaded = true;
        }
    }
}
