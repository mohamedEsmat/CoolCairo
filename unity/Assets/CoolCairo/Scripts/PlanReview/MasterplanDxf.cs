using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;

namespace CoolCairo
{
    // DXF, the exchange format of CAD programs: pairs of lines, a code and a value.
    public static partial class MasterplanReader
    {
        class Dxf
        {
            const int MaxDepth = 8;            // blocks inside blocks
            public readonly Masterplan Plan = new Masterplan();
            readonly List<(int code, string value)> _p = new List<(int, string)>();
            readonly Dictionary<string, (P2 origin, List<Entity> items)> _blocks =
                new Dictionary<string, (P2, List<Entity>)>(StringComparer.OrdinalIgnoreCase);
            readonly HashSet<string> _off = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            class Entity
            {
                public string Type, Layer;
                public List<(int code, string value)> P = new List<(int, string)>();
                public List<Entity> Vertices = new List<Entity>();
                public bool Has(int code) => P.Any(x => x.code == code);
                public double D(int code, double or = 0)
                {
                    foreach (var (c, v) in P) if (c == code) return Num(v);
                    return or;
                }
                public int I(int code) => (int)D(code);
                public string S(int code) => P.FirstOrDefault(x => x.code == code).value;
            }

            // A block reference's move, turn and scale.
            struct Frame
            {
                public double A, B, C, D, X, Y;
                public static readonly Frame One = new Frame { A = 1, D = 1 };
                public P2 At(double x, double y) => new P2(A * x + B * y + X, C * x + D * y + Y);
                public double Scale => Math.Sqrt(Math.Abs(A * D - B * C));
                public Frame Then(Frame o) => new Frame   // this first, then o
                {
                    A = o.A * A + o.B * C, B = o.A * B + o.B * D, C = o.C * A + o.D * C, D = o.C * B + o.D * D,
                    X = o.A * X + o.B * Y + o.X, Y = o.C * X + o.D * Y + o.Y,
                };
            }

            static double Num(string v) =>
                double.TryParse(v, NumberStyles.Float, Inv, out double d) && !double.IsNaN(d) && !double.IsInfinity(d) ? d : 0;

            // ---------- the file ----------

            public Dxf(byte[] bytes)
            {
                if (Encoding.ASCII.GetString(bytes, 0, Math.Min(22, bytes.Length)).StartsWith("AutoCAD Binary DXF", StringComparison.Ordinal))
                    throw new FormatException(L.T("This is a binary DXF. Save it again as an ASCII (text) DXF."));
                using (var r = new StringReader(Decode(bytes)))
                {
                    string code, value;
                    while ((code = r.ReadLine()) != null && (value = r.ReadLine()) != null)
                    {
                        if (!int.TryParse(code.Trim('\uFEFF', ' ', '\t'), out int c)) throw new FormatException(L.T("This file is not a readable DXF drawing."));
                        _p.Add((c, value.Trim()));
                    }
                }
                int units = 0;
                var entities = new List<Entity>();
                for (int i = 0; i + 1 < _p.Count; i++)
                {
                    if (_p[i].code == 9 && _p[i].value == "$INSUNITS") units = (int)Num(_p[i + 1].value);
                    if (_p[i].code != 0 || _p[i].value != "SECTION") continue;
                    string section = _p[i + 1].value;
                    if (section == "ENTITIES") i = ReadEntities(i + 2, entities, "ENDSEC");
                    else if (section == "BLOCKS") i = ReadBlocks(i + 2);
                    else if (section == "TABLES") ReadLayers(i + 2);
                }
                foreach (var e in entities) Emit(e, Frame.One, null, 0);
                if (Plan.Shapes.Count > 0) ToMetres(units);
            }

            // UTF-8 since AutoCAD 2007; before that a Windows code page, 1256 for Arabic.
            static string Decode(byte[] bytes)
            {
                try { return new UTF8Encoding(false, true).GetString(bytes); }
                catch (DecoderFallbackException) { }
                string plain = Encoding.GetEncoding(28591).GetString(bytes);
                if (plain.IndexOf("ANSI_1256", StringComparison.Ordinal) < 0) return plain;
                try { return Encoding.GetEncoding(1256).GetString(bytes); }
                catch (Exception) { return plain; }   // the code page is not on this computer: odd names, same shapes
            }

            bool At(int i, string value) => _p[i].code == 0 && _p[i].value == value;

            void ReadLayers(int i)
            {
                for (; i < _p.Count && !At(i, "ENDSEC"); i++)
                {
                    if (!At(i, "LAYER")) continue;
                    string name = null;
                    bool off = false;
                    for (int k = i + 1; k < _p.Count && _p[k].code != 0; k++)
                    {
                        if (_p[k].code == 2) name = _p[k].value;
                        if (_p[k].code == 62 && Num(_p[k].value) < 0) off = true;                // switched off
                        if (_p[k].code == 70 && ((int)Num(_p[k].value) & 1) != 0) off = true;    // frozen
                    }
                    if (off && name != null) _off.Add(name);
                }
            }

            int ReadBlocks(int i)
            {
                for (; i < _p.Count && !At(i, "ENDSEC"); i++)
                {
                    if (!At(i, "BLOCK")) continue;
                    string name = null;
                    double x = 0, y = 0;
                    for (i++; i < _p.Count && _p[i].code != 0; i++)
                    {
                        if (_p[i].code == 2) name = _p[i].value;
                        else if (_p[i].code == 10) x = Num(_p[i].value);
                        else if (_p[i].code == 20) y = Num(_p[i].value);
                    }
                    var items = new List<Entity>();
                    i = ReadEntities(i, items, "ENDBLK");
                    if (name != null) _blocks[name] = (new P2(x, y), items);
                }
                return i;
            }

            int ReadEntities(int i, List<Entity> into, string end)
            {
                Entity owner = null;   // the old polyline whose corners follow it
                while (i < _p.Count)
                {
                    if (_p[i].code != 0) { i++; continue; }
                    string type = _p[i].value;
                    if (type == end) return i;
                    var e = new Entity { Type = type, Layer = "0" };
                    for (i++; i < _p.Count && _p[i].code != 0; i++)
                    {
                        if (_p[i].code == 8) e.Layer = _p[i].value;
                        e.P.Add(_p[i]);
                    }
                    if (type == "VERTEX" && owner != null) owner.Vertices.Add(e);
                    else if (type == "SEQEND") owner = null;
                    else if (type != "ATTRIB")
                    {
                        into.Add(e);
                        owner = type == "POLYLINE" ? e : null;
                    }
                }
                return i;
            }

            // ---------- shapes ----------

            void Emit(Entity e, Frame f, string inherit, int depth)
            {
                string layer = e.Layer == "0" && inherit != null ? inherit : e.Layer;
                if (_off.Contains(layer) || e.I(60) == 1 || e.I(67) == 1) return;   // off, hidden, or on a paper sheet
                if (Plan.Shapes.Count > MaxShapes) throw new FormatException(L.T("The drawing has over 200,000 shapes. Save only the site plan's layers to a new file."));
                // Drawn from below: mirrored. Lines, points and 3D faces are stored unmirrored.
                if (e.D(230, 1) < 0 && e.Type != "LINE" && e.Type != "POINT" && e.Type != "3DFACE") f = new Frame { A = -1, D = 1 }.Then(f);
                double height = Math.Abs(e.D(39)) * f.Scale;
                void Add(List<P2> ring, bool closed, double width = 0)
                {
                    if (closed && ring.Count > 1 && Same(ring[0], ring[ring.Count - 1])) ring.RemoveAt(ring.Count - 1);
                    if (ring.Count < (closed ? 3 : 2)) return;
                    Plan.Shapes.Add(new PlanShape { Layer = layer, Closed = closed, Width = width * f.Scale, HeightM = height, Rings = { ring } });
                }
                switch (e.Type)
                {
                    case "LINE":
                        Add(new List<P2> { f.At(e.D(10), e.D(20)), f.At(e.D(11), e.D(21)) }, false);
                        break;
                    case "LWPOLYLINE":
                    {
                        var v = Corners(e.P);
                        bool closed = (e.I(70) & 1) != 0 || v.Count > 3 && Math.Abs(v[0].x - v[v.Count - 1].x) + Math.Abs(v[0].y - v[v.Count - 1].y) < 1e-6;
                        Add(Bulged(v, closed, f), closed, e.D(43));
                        break;
                    }
                    case "POLYLINE":
                    {
                        if ((e.I(70) & (16 | 64)) != 0) { Plan.Skipped++; break; }   // meshes
                        var v = e.Vertices.Where(x => (x.I(70) & 16) == 0).Select(x => (x.D(10), x.D(20), x.D(42))).ToList();
                        bool closed = (e.I(70) & 1) != 0;
                        Add(Bulged(v, closed, f), closed, e.D(40));
                        break;
                    }
                    case "CIRCLE":
                        Add(Ellipse(e.D(10), e.D(20), e.D(40), 0, 1, 0, 2 * Math.PI, f), true);
                        break;
                    case "ARC":
                    {
                        double a0 = e.D(50) * Math.PI / 180, a1 = e.D(51) * Math.PI / 180;
                        if (a1 <= a0) a1 += 2 * Math.PI;
                        Add(Ellipse(e.D(10), e.D(20), e.D(40), 0, 1, a0, a1, f), false);
                        break;
                    }
                    case "ELLIPSE":
                    {
                        double a0 = e.D(41), a1 = e.D(42, 2 * Math.PI);
                        if (a1 <= a0) a1 += 2 * Math.PI;
                        Add(Ellipse(e.D(10), e.D(20), e.D(11), e.D(21), e.D(40, 1), a0, a1, f), a1 - a0 > 2 * Math.PI - 1e-3);
                        break;
                    }
                    case "SPLINE":
                    {
                        // Through its fit points, or else its control points: close enough at a 3 m cell.
                        var fit = Pairs(e.P, 11, 21);
                        Add((fit.Count > 1 ? fit : Pairs(e.P, 10, 20)).Select(q => f.At(q.X, q.Y)).ToList(), (e.I(70) & 1) != 0);
                        break;
                    }
                    case "SOLID":
                    case "3DFACE":
                    {
                        var q = Enumerable.Range(0, 4).Where(k => e.Has(10 + k)).Select(k => f.At(e.D(10 + k), e.D(20 + k))).ToList();
                        if (e.Type == "SOLID" && q.Count == 4) (q[2], q[3]) = (q[3], q[2]);   // a solid's corners are in Z order
                        Add(q, true);
                        break;
                    }
                    case "HATCH":
                        Hatch(e, f, layer, height);
                        break;
                    case "POINT":
                        Spot(f.At(e.D(10), e.D(20)), layer);
                        break;
                    case "INSERT":
                        Insert(e, f, layer, depth);
                        break;
                    case "TEXT": case "MTEXT": case "DIMENSION": case "LEADER": case "VIEWPORT": case "ATTDEF":
                        break;
                    default:
                        Plan.Skipped++;
                        break;
                }
            }

            void Insert(Entity e, Frame f, string layer, int depth)
            {
                if (depth >= MaxDepth || e.S(2) == null || !_blocks.TryGetValue(e.S(2), out var block)) { Plan.Skipped++; return; }
                double t = e.D(50) * Math.PI / 180, sx = e.D(41, 1), sy = e.D(42, 1), cos = Math.Cos(t), sin = Math.Sin(t);
                int cols = Math.Max(1, Math.Min(1000, e.I(70))), rows = Math.Max(1, Math.Min(1000, e.I(71)));
                // A tree symbol is a tree, whatever lines it is drawn with.
                string name = e.S(2).ToUpperInvariant();
                bool tree = name.Contains("TREE") || name.Contains("PALM") || Guess(layer) == PlanSurface.Green && name.Contains("PLANT");
                for (int r = 0; r < rows; r++)
                for (int c = 0; c < cols; c++)
                {
                    double ox = c * e.D(44) - sx * block.origin.X, oy = r * e.D(45) - sy * block.origin.Y;
                    var place = new Frame
                    {
                        A = cos * sx, B = -sin * sy, C = sin * sx, D = cos * sy,
                        X = e.D(10) + cos * ox - sin * oy, Y = e.D(20) + sin * ox + cos * oy,
                    }.Then(f);
                    if (tree) Spot(place.At(block.origin.X, block.origin.Y), layer);
                    else foreach (var item in block.items) Emit(item, place, layer, depth + 1);
                }
            }

            void Spot(P2 at, string layer) =>
                Plan.Shapes.Add(new PlanShape { Layer = layer, Spot = true, Rings = { new List<P2> { at } } });

            static bool Same(P2 a, P2 b) => Math.Abs(a.X - b.X) + Math.Abs(a.Y - b.Y) < 1e-9;

            static List<P2> Pairs(IEnumerable<(int code, string value)> p, int xCode, int yCode)
            {
                var o = new List<P2>();
                foreach (var (code, value) in p)
                    if (code == xCode) o.Add(new P2(Num(value), 0));
                    else if (code == yCode && o.Count > 0) o[o.Count - 1] = new P2(o[o.Count - 1].X, Num(value));
                return o;
            }

            static List<(double x, double y, double bulge)> Corners(IEnumerable<(int code, string value)> p)
            {
                var v = new List<(double x, double y, double bulge)>();
                foreach (var (code, value) in p)
                {
                    if (code == 10) { v.Add((Num(value), 0, 0)); continue; }
                    if (v.Count == 0 || code != 20 && code != 42) continue;
                    var last = v[v.Count - 1];
                    v[v.Count - 1] = code == 20 ? (last.x, Num(value), last.bulge) : (last.x, last.y, Num(value));
                }
                return v;
            }

            static List<P2> Ellipse(double cx, double cy, double mx, double my, double ratio, double a0, double a1, Frame f)
            {
                int n = Math.Max(2, (int)Math.Ceiling(Math.Abs(a1 - a0) / (Math.PI / 12)));
                var o = new List<P2>(n + 1);
                for (int i = 0; i <= n; i++)
                {
                    double a = a0 + (a1 - a0) * i / n, c = Math.Cos(a), s = Math.Sin(a) * ratio;
                    o.Add(f.At(cx + c * mx - s * my, cy + c * my + s * mx));
                }
                return o;
            }

            // Polyline corners with arcs between them (bulge = tan of a quarter of the arc's angle).
            static List<P2> Bulged(List<(double x, double y, double bulge)> v, bool closed, Frame f)
            {
                var o = new List<P2>();
                for (int i = 0; i < v.Count; i++)
                {
                    o.Add(f.At(v[i].x, v[i].y));
                    if (v[i].bulge == 0 || !closed && i == v.Count - 1) continue;
                    var q = v[(i + 1) % v.Count];
                    double angle = 4 * Math.Atan(v[i].bulge), k = 0.5 / Math.Tan(angle / 2), dx = q.x - v[i].x, dy = q.y - v[i].y;
                    double cx = (v[i].x + q.x) / 2 - dy * k, cy = (v[i].y + q.y) / 2 + dx * k, rx = v[i].x - cx, ry = v[i].y - cy;
                    int n = Math.Max(1, (int)Math.Ceiling(Math.Abs(angle) / (Math.PI / 12)));
                    for (int s = 1; s < n; s++)
                    {
                        double a = angle * s / n, c = Math.Cos(a), sn = Math.Sin(a);
                        o.Add(f.At(cx + rx * c - ry * sn, cy + rx * sn + ry * c));
                    }
                }
                return o;
            }

            // A hatch is the fill itself: its boundary is a list of paths, each a polyline or a run of edges.
            void Hatch(Entity e, Frame f, string layer, double height)
            {
                var shape = new PlanShape { Layer = layer, Closed = true, HeightM = height };
                var p = e.P;
                int i = p.FindIndex(x => x.code == 91);
                int paths = i < 0 ? 0 : (int)Num(p[i].value);
                int Seek(int code) { while (i < p.Count && p[i].code != code) i++; return i < p.Count ? (int)Num(p[i++].value) : 0; }
                for (int k = 0; k < paths && i < p.Count; k++)
                {
                    int flags = Seek(92);
                    var ring = new List<P2>();
                    if ((flags & 2) != 0)
                    {
                        int corners = Seek(93), from = i;
                        for (int seen = 0; i < p.Count && (p[i].code == 10 || p[i].code == 20 || p[i].code == 42); i++)
                            if (p[i].code == 10 && ++seen > corners) break;
                        ring = Bulged(Corners(p.GetRange(from, i - from)), true, f);
                    }
                    else
                    {
                        int edges = Seek(93);
                        for (int q = 0; q < edges && i < p.Count && p[i].code == 72; q++)
                        {
                            int kind = (int)Num(p[i].value), from = ++i;
                            while (i < p.Count && p[i].code != 72 && p[i].code != 92 && p[i].code != 75 &&
                                   !(p[i].code == 97 && (kind != 4 || q == edges - 1 && i + 1 < p.Count && p[i + 1].code != 11))) i++;
                            var part = new Entity { P = p.GetRange(from, i - from) };
                            if (kind == 1) { ring.Add(f.At(part.D(10), part.D(20))); ring.Add(f.At(part.D(11), part.D(21))); }
                            else if (kind == 2 || kind == 3)
                            {
                                double s = part.Has(73) && part.I(73) == 0 ? -Math.PI / 180 : Math.PI / 180;   // clockwise
                                ring.AddRange(kind == 2
                                    ? Ellipse(part.D(10), part.D(20), part.D(40), 0, 1, part.D(50) * s, part.D(51) * s, f)
                                    : Ellipse(part.D(10), part.D(20), part.D(11), part.D(21), part.D(40, 1), part.D(50) * s, part.D(51) * s, f));
                            }
                            else ring.AddRange(Pairs(part.P, 10, 20).Select(v => f.At(v.X, v.Y)));
                        }
                    }
                    if (ring.Count >= 3) shape.Rings.Add(ring);
                }
                if (shape.Rings.Count > 0) Plan.Shapes.Add(shape);
                else Plan.Skipped++;
            }

            // Drawing units to metres. Many files leave the unit out: then the size of the plan decides.
            void ToMetres(int units)
            {
                double k;
                (k, Plan.Units) = units switch
                {
                    1 => (0.0254, "inches"), 2 => (0.3048, "feet"), 4 => (0.001, "millimetres"), 5 => (0.01, "centimetres"),
                    6 => (1.0, "metres"), 7 => (1000.0, "kilometres"), 14 => (0.1, "decimetres"), _ => (0.0, (string)null),
                };
                if (k == 0)
                {
                    Plan.UnitsGuessed = true;
                    var known = Plan.Shapes.Where(s => Guess(s.Layer) != PlanSurface.Ignore).ToList();
                    var all = (known.Count > 0 ? known : Plan.Shapes).SelectMany(s => s.Rings).SelectMany(r => r).ToList();
                    double span = Math.Max(all.Max(p => p.X) - all.Min(p => p.X), all.Max(p => p.Y) - all.Min(p => p.Y));
                    (k, Plan.Units) = span > 50000 ? (0.001, "millimetres") : span > 12000 ? (0.01, "centimetres") : (1.0, "metres");
                }
                if (k == 1.0) return;
                foreach (var s in Plan.Shapes)
                {
                    s.Width *= k;
                    s.HeightM *= k;
                    foreach (var r in s.Rings)
                        for (int i = 0; i < r.Count; i++) r[i] = new P2(r[i].X * k, r[i].Y * k);
                }
            }
        }
    }
}
