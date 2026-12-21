using System;
using System.Collections;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

namespace CoolCairo
{
    // Globe search (app v1.4): a city name or "lat, lon". Shows the place on the globe and says
    // whether we have an analysed district there. For a place without one, the card offers
    // ANALYZE (CityAnalysis): an archive check, then the pipeline on a PC that has it.
    //   1. "lat, lon" in decimal degrees (also 30.06N 31.34E), parsed here, works offline.
    //   2. A city or district on our list (Cairo, Nasr City, Doha ...), works offline.
    //   3. Anything else: one OpenStreetMap Nominatim lookup (needs internet; one request per
    //      search, never while typing, as Nominatim's usage policy asks).
    // A point within DistrictRadiusKm of a live district's centre opens that district.
    public static class GlobeSearch
    {
        public const float DistrictRadiusKm = 3f;   // a district is ~2.2 km across
        const string NominatimUrl = "https://nominatim.openstreetmap.org/search?format=jsonv2&limit=1&addressdetails=1&q=";
        const string UserAgent = "CoolCairo/1.4 (urban heat planning tool)";

        public class Result
        {
            public string Name;            // what to call the place
            public float Lat, Lon;
            public string Source;          // "coordinates", "city list", "OpenStreetMap"
            public CityCatalog.City City;  // a city on our list here (live or coming soon), else null
            public CityCatalog.City Nearest;   // nearest live district
            public float NearestKm;
            public string CountryCode;     // ISO 3166 alpha-2 from OpenStreetMap, when known
            public bool Analysed => City != null && City.Live;
            public int CityIndex => City == null ? -1 : Array.IndexOf(CityCatalog.All, City);

            public string Status => Analysed
                ? L.F($"Analysed: {City.PlaceShown}. Open the 3D district to plan cooling.")
                : City != null
                    ? L.F($"Not analysed yet: {City.NameShown} is on the list of next cities. Nearest analysed district: {Nearest.PlaceShown} ({NearestKm:N0} km).")
                    : L.F($"Not analysed yet. Nearest analysed district: {Nearest.PlaceShown} ({NearestKm:N0} km).");

            // Name for the screen: our own cities and typed coordinates in the app's language
            // (Name stays English: it names the analysis and its folder).
            public string NameShown => Source == "coordinates" ? LatLonShown(Lat, Lon)
                : Source == "city list" && City != null ? (City.Live ? City.PlaceShown : City.NameShown)
                : Name;
        }

        // "30.060° N, 31.340° E" in the app's language.
        public static string LatLonShown(float lat, float lon) =>
            (lat >= 0 ? L.F($"{Math.Abs(lat):0.000}° N") : L.F($"{Math.Abs(lat):0.000}° S")) + L.T(", ") +
            (lon >= 0 ? L.F($"{Math.Abs(lon):0.000}° E") : L.F($"{Math.Abs(lon):0.000}° W"));

        // "30.06, 31.34", "30.06 31.34", "30.06N 31.34E", "33.58° N, 7.56° W".
        static readonly Regex Coords = new Regex(
            @"^\s*(-?\d{1,2}(?:\.\d+)?)\s*°?\s*([NS])?\s*[,;\s]\s*(-?\d{1,3}(?:\.\d+)?)\s*°?\s*([EW])?\s*$",
            RegexOptions.IgnoreCase);

        public static bool TryParseCoordinates(string q, out float lat, out float lon)
        {
            lat = lon = 0f;
            var m = Coords.Match(q ?? "");
            if (!m.Success) return false;
            lat = float.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture);
            lon = float.Parse(m.Groups[3].Value, CultureInfo.InvariantCulture);
            if (m.Groups[2].Success && char.ToUpperInvariant(m.Groups[2].Value[0]) == 'S') lat = -Mathf.Abs(lat);
            if (m.Groups[4].Success && char.ToUpperInvariant(m.Groups[4].Value[0]) == 'W') lon = -Mathf.Abs(lon);
            return Mathf.Abs(lat) <= 90f && Mathf.Abs(lon) <= 180f;
        }

        // A city or district on our list, by name, district or key (case and accents as typed).
        public static CityCatalog.City MatchCatalog(string q)
        {
            q = (q ?? "").Trim();
            if (q.Length < 2) return null;
            bool Eq(string a) => a != null && string.Equals(a, q, StringComparison.OrdinalIgnoreCase);
            bool Starts(string a) => a != null && q.Length >= 3 && a.StartsWith(q, StringComparison.OrdinalIgnoreCase);
            return CityCatalog.All.FirstOrDefault(c => Eq(c.Name) || Eq(c.District) || Eq(c.Key))
                   ?? CityCatalog.All.FirstOrDefault(c => Starts(c.Name) || Starts(c.District));
        }

        public static float DistanceKm(float lat1, float lon1, float lat2, float lon2)
        {
            const float R = 6371f;
            float p1 = lat1 * Mathf.Deg2Rad, p2 = lat2 * Mathf.Deg2Rad;
            float dp = p2 - p1, dl = (lon2 - lon1) * Mathf.Deg2Rad;
            float a = Mathf.Sin(dp / 2) * Mathf.Sin(dp / 2) + Mathf.Cos(p1) * Mathf.Cos(p2) * Mathf.Sin(dl / 2) * Mathf.Sin(dl / 2);
            return 2f * R * Mathf.Asin(Mathf.Min(1f, Mathf.Sqrt(a)));
        }

        // A place at (lat, lon): the live district it falls in, else the nearest one.
        public static Result At(string name, float lat, float lon, string source, CityCatalog.City listed = null)
        {
            var nearest = CityCatalog.All.Where(c => c.Live)
                .OrderBy(c => DistanceKm(lat, lon, c.Lat, c.Lon)).First();
            float km = DistanceKm(lat, lon, nearest.Lat, nearest.Lon);
            var city = listed ?? (km <= DistrictRadiusKm ? nearest : null);
            return new Result { Name = name, Lat = lat, Lon = lon, Source = source, City = city, Nearest = nearest, NearestKm = km };
        }

        // Offline answer, or null when the name needs an online lookup.
        public static Result Offline(string q)
        {
            if (TryParseCoordinates(q, out float lat, out float lon))
                return At($"{Math.Abs(lat):0.000}° {(lat >= 0 ? "N" : "S")}, {Math.Abs(lon):0.000}° {(lon >= 0 ? "E" : "W")}", lat, lon, "coordinates");
            var c = MatchCatalog(q);
            if (c == null) return null;
            return At(c.Live ? c.Place : c.Name, c.Lat, c.Lon, "city list", c);
        }

        [Serializable] class Address { public string country_code; }
        [Serializable] class Place { public string lat, lon, display_name; public Address address; }
        [Serializable] class Places { public Place[] items; }

        // One Nominatim lookup. Calls done(result) or fail(message).
        public static IEnumerator Online(string q, Action<Result> done, Action<string> fail)
        {
            using (var req = UnityWebRequest.Get(NominatimUrl + UnityWebRequest.EscapeURL(q.Trim())))
            {
                req.SetRequestHeader("User-Agent", UserAgent);
                req.SetRequestHeader("Accept-Language", "en");
                req.timeout = 8;
                yield return req.SendWebRequest();
                if (req.result != UnityWebRequest.Result.Success)
                {
                    fail(L.T("Name search needs internet. Offline, type coordinates, e.g. 30.06, 31.34"));
                    yield break;
                }
                Places found = null;
                try { found = JsonUtility.FromJson<Places>("{\"items\":" + req.downloadHandler.text + "}"); }
                catch (Exception) { /* reported below */ }
                var p = found?.items?.FirstOrDefault();
                if (p == null ||
                    !float.TryParse(p.lat, NumberStyles.Float, CultureInfo.InvariantCulture, out float lat) ||
                    !float.TryParse(p.lon, NumberStyles.Float, CultureInfo.InvariantCulture, out float lon))
                {
                    fail(L.F($"No place found for \"{q.Trim()}\"."));
                    yield break;
                }
                // "Jeddah, Makkah Province, Saudi Arabia": keep the first and last parts.
                var parts = (p.display_name ?? q).Split(',').Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
                string name = parts.Length > 1 ? $"{parts[0]}, {parts[parts.Length - 1]}" : parts.FirstOrDefault() ?? q;
                var result = At(name, lat, lon, "OpenStreetMap");
                result.CountryCode = p.address?.country_code;
                done(result);
            }
        }
    }
}
