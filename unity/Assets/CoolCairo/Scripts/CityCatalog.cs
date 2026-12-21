using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace CoolCairo
{
    // The cities on the globe. Live cities have an analysed district: Cairo's district.json is
    // built into the scenes; the others are Resources/Districts/<key>.json, exported by the same
    // pipeline with their own config (analysis/config/aoi_<key>.yaml). The choice made on the
    // globe carries into the district scene through Selected / SelectedJson.
    // Places analysed from the app's ANALYZE button (CityAnalysis) are live too: their
    // district.json and city.json sit in <app data>/Cities/<key> and are read at start.
    public static class CityCatalog
    {
        public class City
        {
            public string Key, Name, District;
            public float Lat, Lon;   // the district's centre for live cities
            public bool Live;
            public bool Hidden;  // too close to another city for its own dot on the globe: city list and search only
            public string Dir;   // a place analysed from the app: its folder, else null
            public string Label => Live && District != Name ? $"{Name} — {District}" : Name;
            // "Nasr City, Cairo"; a place analysed from the app is named once ("Jeddah").
            public string Place => District == null || District == Name ? Name : $"{District}, {Name}";
            // The same for the screen, in the app's language (Name, District, Label and Place stay
            // English: they are keys, search matches and file names). Places analysed from the app
            // have no translation and stay as named.
            public string NameShown => L.T(Name);
            public string LabelShown => Live && District != Name ? L.T(Name) + " — " + L.T(District) : L.T(Name);
            public string PlaceShown => District == null || District == Name ? L.T(Name) : L.T(District) + L.T(", ") + L.T(Name);
        }

        static readonly City[] BuiltIn =
        {
            new City { Key = "cairo", Name = "Cairo", District = "Nasr City", Lat = 30.059f, Lon = 31.336f, Live = true },
            new City { Key = "casablanca", Name = "Casablanca", District = "Hay Mohammadi", Lat = 33.584f, Lon = -7.557f, Live = true },
            new City { Key = "algiers", Name = "Algiers", District = "Bab El Oued", Lat = 36.782f, Lon = 3.048f, Live = true },
            new City { Key = "dubai", Name = "Dubai", District = "Al Karama", Lat = 25.248f, Lon = 55.305f, Live = true },
            new City { Key = "riyadh", Name = "Riyadh", District = "Al Malaz", Lat = 24.656f, Lon = 46.728f, Live = true },
            new City { Key = "newcairo", Name = "Cairo", District = "New Cairo", Lat = 29.983f, Lon = 31.469f, Live = true, Hidden = true },
            new City { Key = "abudhabi", Name = "Abu Dhabi", Lat = 24.45f, Lon = 54.38f },
            new City { Key = "doha", Name = "Doha", Lat = 25.29f, Lon = 51.53f },
            new City { Key = "kuwait", Name = "Kuwait City", Lat = 29.38f, Lon = 47.99f },
            new City { Key = "muscat", Name = "Muscat", Lat = 23.59f, Lon = 58.41f },
            new City { Key = "amman", Name = "Amman", Lat = 31.95f, Lon = 35.93f },
            new City { Key = "beirut", Name = "Beirut", Lat = 33.89f, Lon = 35.50f },
            new City { Key = "baghdad", Name = "Baghdad", Lat = 33.31f, Lon = 44.36f },
            new City { Key = "tunis", Name = "Tunis", Lat = 36.81f, Lon = 10.18f },
        };

        // Built-in cities, then places analysed from the app. One analysed where a "coming soon"
        // city is takes its place (same index, now live).
        static City[] s_all;
        public static City[] All => s_all ??= LoadAll();

        public static string UserDir => Path.Combine(Application.persistentDataPath, "Cities");

        [System.Serializable] class CityFile { public string key, name, district; public float lat, lon; }

        static City[] LoadAll()
        {
            var list = new List<City>(BuiltIn);
            if (Directory.Exists(UserDir))
                foreach (var dir in Directory.GetDirectories(UserDir))
                {
                    var c = ReadUser(dir);
                    if (c != null) Place(list, c);
                }
            return list.ToArray();
        }

        static City ReadUser(string dir)
        {
            string meta = Path.Combine(dir, "city.json");
            if (!File.Exists(meta) || !File.Exists(Path.Combine(dir, "district.json"))) return null;
            try
            {
                var f = JsonUtility.FromJson<CityFile>(File.ReadAllText(meta));
                if (f == null || string.IsNullOrEmpty(f.key)) return null;
                return new City { Key = f.key, Name = f.name, District = f.district ?? f.name, Lat = f.lat, Lon = f.lon, Live = true, Dir = dir };
            }
            catch (System.Exception) { return null; }
        }

        static void Place(List<City> list, City c)
        {
            int i = list.FindIndex(x => x.Key == c.Key);
            if (i >= 0 && !list[i].Live) list[i] = c;
            else if (i < 0) list.Add(c);
        }

        // A place the pipeline just finished: read it and list it. Null if its files are not there.
        public static City AddUser(string dir)
        {
            var c = ReadUser(dir);
            if (c == null) return null;
            var list = new List<City>(All);
            Place(list, c);
            s_all = list.ToArray();
            _parsed.Remove(c.Key);
            return System.Array.Find(s_all, x => x.Key == c.Key);
        }

        // Self-test only: drop a place added with AddUser (built-in cities come back as they were).
        public static void RemoveUser(City c)
        {
            var list = new List<City>(All);
            int i = list.IndexOf(c);
            if (i < 0) return;
            var builtIn = System.Array.Find(BuiltIn, x => x.Key == c.Key);
            if (builtIn != null) list[i] = builtIn; else list.RemoveAt(i);
            s_all = list.ToArray();
            _parsed.Remove(c.Key);
        }

        // The city chosen on the globe; null until one is chosen (the district scene then shows Cairo).
        public static City Selected { get; private set; }
        public static string SelectedJson { get; private set; }

        public static bool CairoSelected => Selected == null || Selected.Key == "cairo";

        // A city's district.json text: Cairo's from the scene's own asset, the others from Resources.
        public static string Json(City city, TextAsset cairo)
        {
            if (city.Dir != null)
            {
                string path = Path.Combine(city.Dir, "district.json");
                return File.Exists(path) ? File.ReadAllText(path) : null;
            }
            return city.Key == "cairo" ? cairo.text : Resources.Load<TextAsset>("Districts/" + city.Key)?.text;
        }

        // Each live city's district, parsed once, for its trust badge on the globe.
        static readonly System.Collections.Generic.Dictionary<string, DistrictData> _parsed =
            new System.Collections.Generic.Dictionary<string, DistrictData>();

        public static DistrictData Data(City city, TextAsset cairo)
        {
            if (!city.Live) return null;
            if (_parsed.TryGetValue(city.Key, out var d)) return d;
            var json = Json(city, cairo);
            d = json == null ? null : DistrictData.FromJson(json);
            _parsed[city.Key] = d;
            return d;
        }

        public static void Select(City city, string json)
        {
            Selected = city;
            SelectedJson = json;
        }
    }
}
