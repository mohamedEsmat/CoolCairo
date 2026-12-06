using UnityEditor;

namespace CoolCairo.EditorTools
{
    // The analysis maps (Figures/*.png for Cairo, Resources/Districts/<key>/*.png for every city,
    // drawn by analysis/report) and each city's fly-in photo and archive previews: UI images with
    // no mipmaps, kept at their own size up to 2048 px. No power-of-two resize: it stretched the
    // charts, so the figure popup showed them the wrong shape.
    // Compressed with BC7 (high quality, 1 byte per pixel instead of 3-4) when both sides are a
    // multiple of 4, which block compression needs; analysis/report pads its charts to that.
    // Any other size stays uncompressed, still sharp and the right shape.
    public class CityFigureImporter : AssetPostprocessor
    {
        // Raise when the settings change: Unity then reimports every texture with them.
        public override uint GetVersion() => 2;

        void OnPreprocessTexture()
        {
            string path = assetPath.Replace('\\', '/');
            if (!path.Contains("/Resources/Districts/") && !path.Contains("/CoolCairo/Figures/")) return;
            var importer = (TextureImporter)assetImporter;
            importer.textureType = TextureImporterType.Default;
            importer.mipmapEnabled = false;
            importer.wrapMode = UnityEngine.TextureWrapMode.Clamp;
            importer.npotScale = TextureImporterNPOTScale.None;
            importer.maxTextureSize = 2048;
            importer.GetSourceTextureWidthAndHeight(out int w, out int h);
            bool blocks = w % 4 == 0 && h % 4 == 0;
            importer.textureCompression = blocks ? TextureImporterCompression.CompressedHQ
                                                 : TextureImporterCompression.Uncompressed;
        }
    }
}
