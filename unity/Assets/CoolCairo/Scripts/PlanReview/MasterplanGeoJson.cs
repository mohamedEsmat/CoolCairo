using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace CoolCairo
{
    // GeoJSON, as QGIS and ArcGIS export it.
    public static partial class MasterplanReader
    {
        static readonly string BadJson = L.T("This file is not readable GeoJSON.");

        static Masterplan GeoJson(string text, string crs)
        {
            var plan = new Masterplan { Units = "metres" };
            try
            {
                var root = (Dictionary<string, object>)new Json(text).Parse();
                var features = root.TryGetValue("features", out var list) && list is List<object> l ? l : new List<object> { root };
                foreach (var item in features.OfType<Dictionary<string, object>>()) Feature(item, plan);
            }
            catch (Exception e) when (e is FormatException || e is InvalidCastException || e is IndexOutOfRangeException || e is ArgumentException)
            {
                throw new FormatException(BadJson);
            }
            // Longitude and latitude is the format's own rule; some programs write map metres instead.
            var rings = plan.Shapes.SelectMany(s => s.Rings).ToList();
            if (rings.Count > 0 && rings.All(r => r.All(p => Math.Abs(p.X) <= 180 && Math.Abs(p.Y) <= 90)))
            {
                foreach (var r in rings)
                    for (int i = 0; i < r.Count; i++) r[i] = ToUtm(crs, r[i].X, r[i].Y);
                plan.Units = "longitude and latitude";
            }
            return plan;
        }

        static void Feature(Dictionary<string, object> item, Masterplan plan)
        {
            var props = item.TryGetValue("properties", out var q) ? q as Dictionary<string, object> : null;
            string Prop(params string[] names) => props == null ? null : names
                .Select(n => props.FirstOrDefault(kv => string.Equals(kv.Key, n, StringComparison.OrdinalIgnoreCase)).Value)
                .Where(v => v != null).Select(v => Convert.ToString(v, Inv)).FirstOrDefault(v => v.Length > 0);
            string layer = Prop("layer", "class", "type", "landuse", "leisure", "category", "name");
            if (Prop("building") is string b && b != "no") layer = "building";
            else if (layer == null && Prop("highway") != null) layer = "road";
            double height = Number(Prop("height", "height_m"));
            if (height <= 0) height = Number(Prop("building:levels", "levels", "floors", "storeys")) * StoreyM;
            double width = Number(Prop("width"));
            foreach (var shape in Geometry(item.TryGetValue("geometry", out var g) ? g as Dictionary<string, object> : item))
            {
                shape.Layer = layer ?? "(no layer)";
                shape.HeightM = height;
                shape.Width = width;
                plan.Shapes.Add(shape);
            }
        }

        static double Number(string s)
        {
            string digits = new string((s ?? "").Trim().TakeWhile(c => char.IsDigit(c) || c == '.').ToArray());
            return double.TryParse(digits, NumberStyles.Float, Inv, out double v) ? v : 0;
        }

        static IEnumerable<PlanShape> Geometry(Dictionary<string, object> g)
        {
            if (g == null || !g.TryGetValue("type", out var type)) return Enumerable.Empty<PlanShape>();
            if (g.TryGetValue("geometries", out var many)) return ((List<object>)many).OfType<Dictionary<string, object>>().SelectMany(Geometry);
            if (!g.TryGetValue("coordinates", out var at)) return Enumerable.Empty<PlanShape>();
            P2 Point(object v) { var c = (List<object>)v; return new P2((double)c[0], (double)c[1]); }
            List<P2> Line(object v) => ((List<object>)v).Select(Point).ToList();
            PlanShape Spot(object v) => new PlanShape { Spot = true, Rings = { new List<P2> { Point(v) } } };
            PlanShape Polygon(object v)
            {
                var s = new PlanShape { Closed = true };
                foreach (var ring in ((List<object>)v).Select(Line))
                {
                    if (ring.Count > 1 && ring[0].X == ring[ring.Count - 1].X && ring[0].Y == ring[ring.Count - 1].Y) ring.RemoveAt(ring.Count - 1);
                    if (ring.Count >= 3) s.Rings.Add(ring);
                }
                return s;
            }
            var all = (List<object>)at;
            IEnumerable<PlanShape> shapes = (string)type switch
            {
                "Point" => new[] { Spot(at) },
                "MultiPoint" => all.Select(Spot),
                "LineString" => new[] { new PlanShape { Rings = { Line(at) } } },
                "MultiLineString" => all.Select(v => new PlanShape { Rings = { Line(v) } }),
                "Polygon" => new[] { Polygon(at) },
                "MultiPolygon" => all.Select(Polygon),
                _ => Enumerable.Empty<PlanShape>(),
            };
            return shapes.Where(s => s.Rings.Count > 0 && (s.Spot || s.Closed || s.Rings[0].Count > 1));
        }

        // Longitude / latitude to UTM, WGS 84 (Snyder 1987); the way back is PlanTools.UtmToLonLat.
        public static P2 ToUtm(string crs, double lon, double lat)
        {
            int code = int.Parse(crs.Substring(crs.IndexOf(':') + 1), Inv), zone = code % 100;
            const double a = 6378137.0, fl = 1 / 298.257223563, k0 = 0.9996;
            double e2 = fl * (2 - fl), ep = e2 / (1 - e2), phi = lat * Math.PI / 180, dl = (lon - (zone * 6 - 183)) * Math.PI / 180;
            double sin = Math.Sin(phi), cos = Math.Cos(phi), tan = Math.Tan(phi);
            double n = a / Math.Sqrt(1 - e2 * sin * sin), t = tan * tan, c = ep * cos * cos, A = cos * dl;
            double m = a * ((1 - e2 / 4 - 3 * e2 * e2 / 64 - 5 * e2 * e2 * e2 / 256) * phi
                            - (3 * e2 / 8 + 3 * e2 * e2 / 32 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(2 * phi)
                            + (15 * e2 * e2 / 256 + 45 * e2 * e2 * e2 / 1024) * Math.Sin(4 * phi)
                            - 35 * e2 * e2 * e2 / 3072 * Math.Sin(6 * phi));
            double x = k0 * n * (A + (1 - t + c) * Math.Pow(A, 3) / 6 + (5 - 18 * t + t * t + 72 * c - 58 * ep) * Math.Pow(A, 5) / 120) + 500000;
            double y = k0 * (m + n * tan * (A * A / 2 + (5 - t + 9 * c + 4 * c * c) * Math.Pow(A, 4) / 24
                                            + (61 - 58 * t + t * t + 600 * c - 330 * ep) * Math.Pow(A, 6) / 720));
            return new P2(x, code / 100 == 327 ? y + 1e7 : y);
        }

        // Just enough JSON: objects, arrays, strings, numbers (as double), true, false, null.
        class Json
        {
            readonly string _s;
            int _i, _deep;
            public Json(string s) { _s = s; }

            public object Parse()
            {
                var v = Value();
                Space();
                return _i >= _s.Length ? v : throw new FormatException(BadJson);
            }

            void Space() { while (_i < _s.Length && (char.IsWhiteSpace(_s[_i]) || _s[_i] == '\uFEFF')) _i++; }

            object Value()
            {
                if (++_deep > 100) throw new FormatException(BadJson);
                Space();
                object v;
                char c = _s[_i];
                if (c == '{')
                {
                    var o = new Dictionary<string, object>();
                    _i++;
                    for (Space(); _s[_i] != '}'; Space())
                    {
                        if (_s[_i] == ',') { _i++; Space(); }
                        string key = Text();
                        Space();
                        if (_s[_i++] != ':') throw new FormatException(BadJson);
                        o[key] = Value();
                    }
                    _i++;
                    v = o;
                }
                else if (c == '[')
                {
                    var a = new List<object>();
                    _i++;
                    for (Space(); _s[_i] != ']'; Space())
                    {
                        if (_s[_i] == ',') _i++;
                        a.Add(Value());
                    }
                    _i++;
                    v = a;
                }
                else if (c == '"') v = Text();
                else if (Word("true")) v = true;
                else if (Word("false")) v = false;
                else if (Word("null")) v = null;
                else
                {
                    int from = _i;
                    while (_i < _s.Length && "+-.0123456789eE".IndexOf(_s[_i]) >= 0) _i++;
                    v = double.Parse(_s.Substring(from, _i - from), NumberStyles.Float, Inv);
                }
                _deep--;
                return v;
            }

            bool Word(string w)
            {
                if (string.CompareOrdinal(_s, _i, w, 0, w.Length) != 0) return false;
                _i += w.Length;
                return true;
            }

            string Text()
            {
                if (_s[_i++] != '"') throw new FormatException(BadJson);
                var b = new StringBuilder();
                for (; _s[_i] != '"'; _i++)
                {
                    if (_s[_i] != '\\') { b.Append(_s[_i]); continue; }
                    char c = _s[++_i];
                    if (c == 'u') { b.Append((char)int.Parse(_s.Substring(_i + 1, 4), NumberStyles.HexNumber, Inv)); _i += 4; }
                    else b.Append(c switch { 'n' => '\n', 't' => '\t', 'r' => '\r', 'b' => '\b', 'f' => '\f', _ => c });
                }
                _i++;
                return b.ToString();
            }
        }
    }
}
