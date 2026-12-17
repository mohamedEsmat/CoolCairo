using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;

namespace CoolCairo
{
    // Export (app v1.12): a GeoTIFF of the block grid and a flythrough video.
    //   GeoTIFF: one float32 band per number (today's and the plan's surface temperature and heat
    //   exposure, residents), in the district's own UTM grid with its EPSG code, so QGIS or ArcGIS
    //   places it without asking. Blocks with no data are -9999 (GDAL_NODATA), band names are in
    //   GDAL_METADATA.
    //   Flythrough: one slow orbit around the district as the map stands (view, layer, plan), as a
    //   Motion-JPEG AVI any player opens. The panels are hidden while it records and each frame is
    //   rendered at a fixed 30 frames per second, however slow the computer.
    public partial class PlanTools
    {
        public const string GeoTiffButton = "ToolsGeoTiff", VideoButton = "ToolsVideo";
        public const float NoData = -9999f;
        public const int VideoFps = 30, VideoSeconds = 12, VideoQuality = 85;

        public string LastGeoTiff { get; private set; }
        public string LastVideo { get; private set; }
        public int LastVideoFrames { get; private set; }

        public static readonly string[] GeoTiffBands =
            { "lst_today_c", "lst_plan_c", "exposure_today", "exposure_plan", "residents" };

        void BuildMediaRow(RectTransform panel)
        {
            var row = PlanDashboard.Row(panel, "ToolsExportRow2", 26, 6);
            var tif = _dash.MakeButton(row, GeoTiffButton, "Grid GeoTIFF", 10, out _);
            PlanDashboard.Flex(tif.gameObject);
            tif.onClick.AddListener(() => ExportGeoTiff());
            var video = _dash.MakeButton(row, VideoButton, "Flythrough video", 10, out _);
            PlanDashboard.Flex(video.gameObject);
            video.onClick.AddListener(() => { if (!Capturing) StartCoroutine(Flythrough()); });
        }

        // ---------- GeoTIFF ----------
        public string ExportGeoTiff(string path = null)
        {
            var d = _district.Data;
            if (!TryEpsg(d.crs, out int epsg))
            {
                ExportSay($"<color=#FF6B5B>No GeoTIFF:</color> the grid's coordinate system {d.crs} has no EPSG code.");
                return null;
            }
            try
            {
                Directory.CreateDirectory(PlanDashboard.ExportDir);
                path ??= Path.Combine(PlanDashboard.ExportDir, ExportStamp + "_grid.tif");
                File.WriteAllBytes(path, GeoTiffBytes(epsg));
                LastGeoTiff = path;
                ExportSay($"<color=#4CD08A>Saved</color> {Path.GetFileName(path)}: {d.cols}×{d.rows} blocks of {d.blockSize:0} m, " +
                          $"{GeoTiffBands.Length} bands, {d.crs}\nin {PlanDashboard.ExportDir}");
                return path;
            }
            catch (Exception e)
            {
                ExportSay($"<color=#FF6B5B>Could not save the GeoTIFF:</color> {e.Message}");
                return null;
            }
        }

        public static bool TryEpsg(string crs, out int epsg)
        {
            epsg = 0;
            return !string.IsNullOrEmpty(crs) && crs.StartsWith("EPSG:") && int.TryParse(crs.Substring(5), out epsg) && epsg > 0;
        }

        public float GeoTiffValue(int band, int block)
        {
            var m = _district.Model;
            if (!m.IsValid(block)) return NoData;
            return band switch
            {
                0 => m.BaselineLst(block),
                1 => m.Lst(block),
                2 => m.Exposure(block, false),
                3 => m.Exposure(block),
                _ => m.Residents(block),
            };
        }

        // Classic little-endian TIFF: header, the band planes (north row first), then the IFD and
        // its longer values. One strip per band (PlanarConfiguration 2).
        byte[] GeoTiffBytes(int epsg)
        {
            var d = _district.Data;
            int w = d.cols, h = d.rows, bands = GeoTiffBands.Length;
            int plane = w * h * 4;
            var ms = new MemoryStream();
            var bw = new BinaryWriter(ms);
            bw.Write((byte)'I'); bw.Write((byte)'I'); bw.Write((ushort)42);
            int ifdOffset = 8 + bands * plane;
            bw.Write(ifdOffset);
            for (int b = 0; b < bands; b++)
                for (int row = h - 1; row >= 0; row--)          // TIFF rows run north to south
                    for (int col = 0; col < w; col++)
                        bw.Write(GeoTiffValue(b, row * w + col));

            var inv = CultureInfo.InvariantCulture;
            var meta = new StringBuilder("<GDALMetadata>");
            meta.Append("<Item name=\"SOURCE\">CoolCairo ").Append(Escape(d.CityName)).Append(", ")
                .Append(_district.Model.Future ? "summers ~2045" : "today").Append("</Item>");
            for (int b = 0; b < bands; b++)
                meta.Append("<Item name=\"DESCRIPTION\" sample=\"").Append(b).Append("\" role=\"description\">")
                    .Append(GeoTiffBands[b]).Append("</Item>");
            meta.Append("</GDALMetadata>");
            ushort[] geoKeys =
            {
                1, 1, 0, 3,
                1024, 0, 1, 1,                 // GTModelType: projected
                1025, 0, 1, 1,                 // GTRasterType: pixel is area
                3072, 0, 1, (ushort)epsg,      // ProjectedCSType
            };
            var entries = new List<(ushort tag, ushort type, int count, byte[] data)>
            {
                (256, 4, 1, BitConverter.GetBytes(w)),
                (257, 4, 1, BitConverter.GetBytes(h)),
                (258, 3, bands, Shorts(Enumerable.Repeat((ushort)32, bands))),
                (259, 3, 1, Shorts(new ushort[] { 1 })),
                (262, 3, 1, Shorts(new ushort[] { 1 })),
                (273, 4, bands, Longs(Enumerable.Range(0, bands).Select(b => 8 + b * plane))),
                (277, 3, 1, Shorts(new[] { (ushort)bands })),
                (278, 4, 1, BitConverter.GetBytes(h)),
                (279, 4, bands, Longs(Enumerable.Repeat(plane, bands))),
                (284, 3, 1, Shorts(new ushort[] { 2 })),
                (338, 3, bands - 1, Shorts(Enumerable.Repeat((ushort)0, bands - 1))),
                (339, 3, bands, Shorts(Enumerable.Repeat((ushort)3, bands))),
                (33550, 12, 3, Doubles(d.blockSize, d.blockSize, 0)),
                (33922, 12, 6, Doubles(0, 0, 0, d.originX, d.originY + h * d.blockSize, 0)),
                (34735, 3, geoKeys.Length, Shorts(geoKeys)),
                (42112, 2, 0, Ascii(meta.ToString())),
                (42113, 2, 0, Ascii(NoData.ToString("0", inv))),
            };
            int extra = ifdOffset + 2 + entries.Count * 12 + 4;
            var tail = new MemoryStream();
            bw.Write((ushort)entries.Count);
            foreach (var (tag, type, count, data) in entries)
            {
                bw.Write(tag);
                bw.Write(type);
                bw.Write(type == 2 ? data.Length : count);
                if (data.Length <= 4)
                {
                    bw.Write(data);
                    for (int k = data.Length; k < 4; k++) bw.Write((byte)0);
                }
                else
                {
                    bw.Write(extra + (int)tail.Length);
                    tail.Write(data, 0, data.Length);
                    if (tail.Length % 2 == 1) tail.WriteByte(0);
                }
            }
            bw.Write(0);                                      // no next IFD
            tail.WriteTo(ms);
            return ms.ToArray();
        }

        static byte[] Shorts(IEnumerable<ushort> v) => v.SelectMany(BitConverter.GetBytes).ToArray();
        static byte[] Longs(IEnumerable<int> v) => v.SelectMany(BitConverter.GetBytes).ToArray();
        static byte[] Doubles(params double[] v) => v.SelectMany(BitConverter.GetBytes).ToArray();
        static byte[] Ascii(string s) => Encoding.ASCII.GetBytes(s + "\0");

        // ---------- flythrough ----------
        public IEnumerator Flythrough(int frames = VideoFps * VideoSeconds, string path = null)
        {
            if (_camera == null) yield break;
            Capturing = true;
            bool wasOpen = Open;
            if (wasOpen) SetOpen(false);
            var hidden = FindObjectsByType<Canvas>(FindObjectsSortMode.None).Where(c => c.enabled && c.isRootCanvas).ToList();
            foreach (var c in hidden) c.enabled = false;
            Vector3 target = _camera.Target;
            float yaw = _camera.Yaw, pitch = _camera.Pitch, dist = _camera.Distance;
            int oldRate = Time.captureFramerate;
            Time.captureFramerate = VideoFps;
            FileStream fs = null;
            string error = null;
            var index = new List<(int offset, int size)>();
            int width = 0, height = 0;
            long moviStart = 0;
            try
            {
                Directory.CreateDirectory(PlanDashboard.ExportDir);
                path ??= Path.Combine(PlanDashboard.ExportDir, ExportStamp + "_flythrough.avi");
                fs = new FileStream(path, FileMode.Create, FileAccess.ReadWrite);
            }
            catch (Exception e) { error = e.Message; }

            var bw = fs != null ? new BinaryWriter(fs) : null;
            for (int f = 0; f < frames && error == null; f++)
            {
                // One full turn, rising from a low oblique view to a higher one and back.
                float t = frames > 1 ? f / (float)(frames - 1) : 0f;
                float p = Mathf.Lerp(30f, 50f, 0.5f - 0.5f * Mathf.Cos(t * 2f * Mathf.PI));
                _camera.SetView(target, yaw + 360f * t, p, Mathf.Max(dist, _camera.StartDistance * 0.9f));
                yield return new WaitForEndOfFrame();
                Texture2D shot = null;
                try
                {
                    shot = ScreenCapture.CaptureScreenshotAsTexture();
                    byte[] jpg = shot.EncodeToJPG(VideoQuality);
                    if (f == 0)
                    {
                        width = shot.width;
                        height = shot.height;
                        WriteAviHeader(bw, width, height, frames);
                        moviStart = fs.Position - 4;          // the 'movi' fourcc: idx1 offsets count from it
                    }
                    index.Add(((int)(fs.Position - moviStart), jpg.Length));
                    bw.Write(Encoding.ASCII.GetBytes("00dc"));
                    bw.Write(jpg.Length);
                    bw.Write(jpg);
                    if (jpg.Length % 2 == 1) bw.Write((byte)0);
                }
                catch (Exception e) { error = e.Message; }
                finally { if (shot != null) Destroy(shot); }
            }
            try
            {
                if (error == null && fs != null) FinishAvi(bw, fs, index, moviStart);
            }
            catch (Exception e) { error = e.Message; }
            fs?.Dispose();

            Time.captureFramerate = oldRate;
            _camera.SetView(target, yaw, pitch, dist);
            foreach (var c in hidden) if (c != null) c.enabled = true;
            if (wasOpen) SetOpen(true);
            Capturing = false;
            if (error != null)
            {
                ExportSay($"<color=#FF6B5B>Could not save the video:</color> {error}");
                yield break;
            }
            LastVideo = path;
            LastVideoFrames = index.Count;
            ExportSay($"<color=#4CD08A>Saved</color> {Path.GetFileName(path)}: {index.Count / (float)VideoFps:0.#} s, " +
                      $"{width}×{height}, {VideoFps} fps (Motion JPEG)\nin {PlanDashboard.ExportDir}");
        }

        // RIFF AVI with one Motion-JPEG video stream; sizes and counts are patched in FinishAvi.
        static void WriteAviHeader(BinaryWriter bw, int w, int h, int frames)
        {
            void Four(string s) => bw.Write(Encoding.ASCII.GetBytes(s));
            Four("RIFF"); bw.Write(0); Four("AVI ");
            Four("LIST"); bw.Write(4 + 8 + 56 + 8 + 4 + 8 + 56 + 8 + 40); Four("hdrl");
            Four("avih"); bw.Write(56);
            bw.Write(1000000 / VideoFps); bw.Write(0); bw.Write(0); bw.Write(0x10);   // has index
            bw.Write(frames); bw.Write(0); bw.Write(1); bw.Write(w * h * 3);
            bw.Write(w); bw.Write(h); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            Four("LIST"); bw.Write(4 + 8 + 56 + 8 + 40); Four("strl");
            Four("strh"); bw.Write(56);
            Four("vids"); Four("MJPG"); bw.Write(0); bw.Write((short)0); bw.Write((short)0);
            bw.Write(0); bw.Write(1); bw.Write(VideoFps); bw.Write(0); bw.Write(frames);
            bw.Write(w * h * 3); bw.Write(-1); bw.Write(0);
            bw.Write((short)0); bw.Write((short)0); bw.Write((short)w); bw.Write((short)h);
            Four("strf"); bw.Write(40);
            bw.Write(40); bw.Write(w); bw.Write(h); bw.Write((short)1); bw.Write((short)24);
            Four("MJPG"); bw.Write(w * h * 3); bw.Write(0); bw.Write(0); bw.Write(0); bw.Write(0);
            Four("LIST"); bw.Write(0); Four("movi");
        }

        static void FinishAvi(BinaryWriter bw, FileStream fs, List<(int offset, int size)> index, long moviStart)
        {
            long moviEnd = fs.Position;
            bw.Write(Encoding.ASCII.GetBytes("idx1"));
            bw.Write(index.Count * 16);
            foreach (var (offset, size) in index)
            {
                bw.Write(Encoding.ASCII.GetBytes("00dc"));
                bw.Write(0x10);                              // key frame
                bw.Write(offset);
                bw.Write(size);
            }
            long end = fs.Position;
            fs.Position = 4; bw.Write((int)(end - 8));
            fs.Position = moviStart - 4; bw.Write((int)(moviEnd - moviStart));
            fs.Position = 32 + 16; bw.Write(index.Count);   // avih total frames
            fs.Position = 32 + 56 + 12 + 8 + 32; bw.Write(index.Count);   // strh length
            fs.Position = end;
        }
    }
}
