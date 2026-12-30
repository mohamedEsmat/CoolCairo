using System;
using UnityEngine;

namespace CoolCairo
{
    // Mirrors export/district.json, written by analysis/src/coolcairo/export.py.
    // World origin = south-west corner of the block grid. +X = east, +Z = north, metres.
    // Block arrays are row-major with row 0 = south.

    [Serializable]
    public class DistrictData
    {
        public int schemaVersion;
        public string name;
        public string crs;
        public double originX;
        public double originY;
        public float blockSize;
        public int rows;
        public int cols;
        public BlockArrays blocks;
        public BuildingArrays buildings;
        public ModelCoefficients model;
        public SourceInfo[] sources;     // Satellite scenes the analysis used.
        public float[] previewBbox;      // [min_lon, min_lat, max_lon, max_lat] for archive previews.
        public HyperspectralInfo hyperspectral;
        public EnmapInfo enmap;          // EnMAP material fractions and their heat model (Cairo).
        public FlyInInfo flyIn;          // Sentinel-2 close-up for the globe fly-in.
        public GrowthInfo growth;        // Urban growth summary (Growth view).
        public string city;              // e.g. "Casablanca" (empty in older exports: Cairo)
        public HeightSources heightSources;   // where the buildings' heights come from
        public string populationSource;  // "worldpop", or "ghs_pop" where WorldPop has no file
        public DataQualityInfo dataQuality;  // confidence label shares and thresholds (quality.py)
        public NightHeatInfo nightHeat;      // summer night surface heat, ECOSTRESS (v1.13)
        public HotDaysInfo hotDays;          // per-scene spread and the hottest-days percentile (v1.5)
        public VulnerabilityInfo vulnerability;  // under-5s and 65+ per block (v1.5)
        public OpenSpaceInfo openSpace;          // OSM public open space per block (v1.5)
        public TreeSpotsInfo treeSpots;          // street-tree spots along OSM kerbs (v1.5)
        public HelpPlacesInfo helpPlaces;        // walks to the nearest clinic / cool public place (v1.5)
        // App v1.12 add-on layers (analysis make_<layer>.py; Cairo).
        public ScenePlaybackInfo scenePlayback;  // every clear summer scene per block (make_scene_playback.py)
        public ShadeByHourInfo shadeByHour;      // building shade per block, 07:00-18:00 (make_shade_by_hour.py)
        public LandCoverInfo landCover;          // ESA WorldCover shares (make_context_layers.py)
        public CanopyInfo canopy;                // Meta / WRI tree canopy height
        public GhslContextInfo ghslContext;      // built-up 1975-2020, degree of urbanisation
        public UhiCardInfo uhiCard;              // surface urban heat island, Yale method, our Landsat
        public SensorAgreementInfo sensorAgreement;  // EnMAP vs Sentinel-2 vs Landsat (make_sensor_agreement.py)
        public TanagerInfo tanagerMaterials;     // Planet Tanager materials, for comparison only (make_tanager_layer.py)
        public Climate2050Info climate2050;      // CMIP6 summers around 2045 (make_climate_2050.py)

        public bool HasScenes => scenePlayback != null && scenePlayback.available == 1 && scenePlayback.dates != null &&
                                 scenePlayback.lstC != null && scenePlayback.lstC.Length == scenePlayback.dates.Length * BlockCount;
        public float SceneLst(int scene, int block)
        {
            float v = scenePlayback.lstC[scene * BlockCount + block];
            return v > -100f ? v : float.NaN;
        }
        public bool HasShade => shadeByHour != null && shadeByHour.available == 1 && shadeByHour.hours != null &&
                                shadeByHour.share != null && shadeByHour.share.Length == shadeByHour.hours.Length * BlockCount;
        public float ShadeShare(int hourIndex, int block) => shadeByHour.share[hourIndex * BlockCount + block];
        public bool HasLandCover => landCover != null && landCover.available == 1 && blocks.wcTree != null &&
                                    blocks.wcTree.Length == BlockCount && blocks.wcBuilt != null;
        public bool HasCanopy => canopy != null && canopy.available == 1 && blocks.canopyCover != null &&
                                 blocks.canopyCover.Length == BlockCount;
        public bool HasAgreement => sensorAgreement != null && sensorAgreement.available == 1 &&
                                    blocks.agreeClass != null && blocks.agreeClass.Length == BlockCount;
        public bool HasTanager => tanagerMaterials != null && tanagerMaterials.available == 1 && blocks.tanagerSand != null &&
                                  blocks.tanagerSand.Length == BlockCount && blocks.tanagerShade != null;
        public bool HasClimate => climate2050 != null && climate2050.available == 1;

        public bool HasVulnerability => vulnerability != null && vulnerability.available == 1 &&
                                        blocks.vulnerableShare != null && blocks.vulnerableShare.Length == BlockCount;
        // A 1-5 score only where the vulnerable share really differs between blocks.
        public bool VulnerabilityScored => HasVulnerability && vulnerability.scoreUsable == 1;
        public bool HasTreeSpots => treeSpots != null && treeSpots.available == 1 && treeSpots.xz != null &&
                                    blocks.treeSpotStart != null && blocks.treeSpotStart.Length == BlockCount &&
                                    blocks.treeSpotCount != null && blocks.treeSpotCount.Length == BlockCount;
        public bool HasHelpPlaces => helpPlaces != null && helpPlaces.available == 1 &&
                                     blocks.clinicWalkM != null && blocks.clinicWalkM.Length == BlockCount &&
                                     blocks.coolWalkM != null && blocks.coolWalkM.Length == BlockCount;
        public int TreeSpots(int block) => HasTreeSpots ? blocks.treeSpotCount[block] : 0;
        public bool HasOpenSpace => openSpace != null && openSpace.available == 1 && blocks.openSpaceM2 != null &&
                                    blocks.openSpaceM2.Length == BlockCount && blocks.openSpaceLargeDistM != null &&
                                    blocks.openSpaceLargeDistM.Length == BlockCount;

        public bool HasHotDays => hotDays != null && hotDays.available == 1 && blocks.lstP95C != null &&
                                  blocks.lstP95C.Length == BlockCount && blocks.lstP25C != null && blocks.lstMaxC != null;

        public bool HasNight => nightHeat != null && nightHeat.available == 1 && blocks.nightC != null &&
                                blocks.nightC.Length == BlockCount;

        public string CityName => string.IsNullOrEmpty(city) ? "Cairo" : city;
        public bool HasHeightSources => heightSources != null &&
            heightSources.osmHeight + heightSources.osmLevels + heightSources.openBuildings + heightSources.ghsl +
            heightSources.@default > 0.5f;

        // A data-confidence label for every block (analysis quality.py).
        public bool HasQuality => dataQuality != null && dataQuality.available == 1 &&
                                  blocks.confidence != null && blocks.confidence.Length == BlockCount;

        public bool ResidentsFromGhsl => populationSource == "ghs_pop";

        // How far this city's results are checked (app v1.4 trust badge). Tested: its own
        // materials library checked by eye, the heat model tested on hidden areas and on real
        // change 2016–2023 (Cairo). Checks pending: the pipeline runs and the model is scored on
        // hidden areas, but the materials are not checked by eye in this city.
        public bool Tested => HasEnmap && enmap.LibraryCheckedHere;
        public string TrustLabel => Tested ? L.T("TESTED") : L.T("CHECKS PENDING");
        public string TrustColor => Tested ? "#4CD08A" : "#FFB547";
        public float ModelR2 => HasEnmap ? enmap.r2Enmap : model.r2SpatialCv;
        public string TrustReason => Tested
            ? L.T("materials checked by eye, model tested on hidden areas and on 2016–2023 change")
            : HasEnmap ? L.T("materials library borrowed from Cairo, not yet checked by eye here")
                       : model.IsV3 ? L.T("no EnMAP scene: Sentinel-2 materials, heat model v3")
                       : L.T("no usable EnMAP scene: Sentinel-2 materials only");
        public string TrustLine =>
            L.F($"<color={TrustColor}>{TrustLabel}</color> · {TrustReason} · heat model R² {ModelR2:0.00} on hidden 1 km areas") +
            (string.IsNullOrEmpty(spotCheckNote) ? "" : $" · {spotCheckNote}");

        // The user's own spot check of the materials map (SpotCheck, v1.12); not in district.json.
        [NonSerialized] public string spotCheckNote;

        // EnMAP fractions for every block and the heat model built on them (a confirmed library).
        public bool HasEnmap => enmap != null && enmap.available == 1 && blocks.enmapSand != null
                                && blocks.enmapSand.Length == BlockCount;

        public bool HasGrowth => growth != null && growth.available == 1
                                 && blocks.growthClass != null && blocks.growthClass.Length == BlockCount;

        public int BlockCount => rows * cols;

        public static DistrictData FromJson(string json)
        {
            var data = JsonUtility.FromJson<DistrictData>(json);
            if (data.schemaVersion != 1)
                throw new InvalidOperationException($"Unsupported district schema {data.schemaVersion}");
            return data;
        }

        public int BlockAt(Vector3 world)
        {
            int col = Mathf.FloorToInt(world.x / blockSize);
            int row = Mathf.FloorToInt(world.z / blockSize);
            if (col < 0 || col >= cols || row < 0 || row >= rows) return -1;
            return row * cols + col;
        }

        public Vector3 BlockCentre(int index) =>
            new Vector3((index % cols + 0.5f) * blockSize, 0f, (index / cols + 0.5f) * blockSize);
    }

    [Serializable]
    public class BlockArrays
    {
        public int[] valid;
        public float[] lstC;
        public float[] vegFrac;
        public float[] darkRoofFrac;
        public float[] paleRoofFrac;
        public float[] darkGroundFrac;
        public float[] soilFrac;
        public float[] roofFrac;
        public float[] meanHeightM;
        public float[] population;   // Residents per block (WorldPop 2024).
        // Building cover in the first / last growth year (Open Buildings Temporal) and the
        // Growth-view class: 0 still open, 1 built before, 2 built before and denser, 3 newly built.
        public float[] builtFirst;
        public float[] builtLast;
        public int[] growthClass;
        // EnMAP fractions per block (FCLS unmixing with the confirmed spectral library; they sum
        // to 1 with shade). Absent for cities without a library.
        public float[] enmapSand;
        public float[] enmapPaleRoof;
        public float[] enmapDustyRoof;
        public float[] enmapAsphalt;
        public float[] enmapVegetation;
        public float[] enmapShade;
        // Data confidence per block (quality.py): 0 low, 1 medium, 2 high; the check that set
        // it (0 footprints, 1 heights, 2 residents, -1 all high); footprint area mapped as a
        // share of the built-up area seen from space (-999 where almost nothing is built); and the
        // footprint-area shares with a measured height and with a coarse GHSL height (-999: no buildings).
        public int[] confidence;
        public int[] confidenceReason;
        public float[] footprintCompleteness;
        public float[] heightMeasuredShare;
        public float[] heightGhslShare;
        public float[] footprintFilledShare;  // footprint area from Google / Microsoft outlines (Overture)
        // Per block across the clear summer scenes (make_hot_days.py, app v1.5): the 95th percentile
        // ("hottest days"), quartiles, min / max (°C, -999 invalid) and how many scenes saw it.
        public float[] nightC;           // summer night surface temperature, -999 where not seen (make_night_heat.py)
        public float[] lstP95C;
        public float[] lstP75C;
        public float[] lstP25C;
        public float[] lstMinC;
        public float[] lstMaxC;
        public int[] lstScenes;
        // Heat-vulnerable residents (make_vulnerability.py, app v1.5): children under 5 and people
        // 65+, their share of the block's residents and a 1-5 score (quintiles; 0 = under 10 residents).
        public float[] under5;
        public float[] over65;
        public float[] vulnerableShare;
        public int[] vulnerability;
        public float[] openSpaceM2;          // OSM public open space inside the block (make_open_space.py)
        public float[] openSpaceDistM;       // block centre to the nearest open space, straight line
        public float[] openSpaceLargeDistM;  // ... to the nearest open space of 1 ha or more
        public int[] treeSpotStart;          // first spot of the block in treeSpots.xz (make_tree_spots.py)
        public int[] treeSpotCount;          // street-tree spots in the block
        public float[] clinicWalkM;          // walk to the nearest hospital / clinic / doctor (make_help_places.py)
        public float[] coolWalkM;            // walk to the nearest cool public place (mall, library, ...)
        // App v1.12: ESA WorldCover shares, Meta / WRI canopy (>= 3 m) and the three sensors' shares.
        public float[] wcTree, wcGreen, wcBuilt, wcBare, wcWater;
        public float[] canopyCover, canopyHeightM;
        public float[] landsatVeg, landsatSand, agreeSpread;
        // Planet Tanager shares, as the EnMAP ones above; -999 where not seen. No plan number uses them.
        public float[] tanagerSand, tanagerPaleRoof, tanagerDustyRoof, tanagerAsphalt, tanagerVegetation, tanagerShade;
        public int[] agreeClass;             // 2 agree, 1 partly, 0 disagree, -1 not measured
    }

    [Serializable]
    public class ScenePlaybackInfo
    {
        public int available;
        public int scenes;
        public string[] dates;
        public float[] lstC;                 // scene-major, -999 = cloudy there
        public float[] districtMedianC;
        public string method;
    }

    [Serializable]
    public class ShadeByHourInfo
    {
        public int available;
        public string date;
        public int utcOffset;
        public int[] hours;
        public float[] sunElevation, sunAzimuth;
        public float[] share;                // hour-major
        public string method;
    }

    [Serializable]
    public class LandCoverInfo
    {
        public int available;
        public string source, item;
        public float treeShare, greenShare, builtShare, bareShare, waterShare;
    }

    [Serializable]
    public class CanopyInfo
    {
        public int available;
        public float minHeightM, districtCover, meanHeightM;
        public string tile, source;
    }

    [Serializable]
    public class GhslContextInfo
    {
        public int available;
        public int[] epochs;
        public float[] districtBuiltKm2, eastCairoBuiltKm2;
        public int smodCode;
        public string smodName, source;
    }

    [Serializable]
    public class UhiCardInfo
    {
        public int available;
        public float urbanC, ruralC, suhiC;
        public int urbanPixels, ruralPixels;
        public string method;
    }

    [Serializable]
    public class SensorAgreementInfo
    {
        public int available;
        public float agreeMax, partlyMax;
        public int landsatScenes;
        public float agreeShare, partlyShare, disagreeShare;
        public float[] correlations;
        public string[] correlationNames;
        public string method;
    }

    // Tanager's materials map and its scores beside EnMAP's, on the same points and pixels.
    [Serializable]
    public class TanagerInfo
    {
        public int available;
        public string acquired;
        public int bands, libraryPixels, blocksSeen, blindPoints, roofPixels;
        public float tiltDeg, blindMatch, blindMatchEnmap, blindEither, blindEitherEnmap, roofFound, roofFoundEnmap;
        public float vegetationR, roofShare, roofShareEnmap;
        public string source, method;
    }

    [Serializable]
    public class Climate2050Info
    {
        public int available;
        public int[] baseYears, futureYears;
        public float deltaC, deltaMinC, deltaMaxC, hotDaysBase, hotDaysFuture;
        public string[] models;
        public float[] modelDeltaC;
        public string source, method;
    }

    [Serializable]
    public class VulnerabilityInfo
    {
        public int available;
        public float under5;
        public float over65;
        public float districtShare;
        public float[] breaks;
        public float minResidents;
        public int scoreUsable;      // 0: the share hardly varies between blocks, no score written
        public float shareP10;
        public float shareP90;
        public string source;
    }

    // Help on a hot day (make_help_places.py): OSM clinics and cool public places, walking distances.
    [Serializable]
    public class HelpPlacesInfo
    {
        public int available;
        public float nearM;                 // "near" = this walk or less (800 m, about 10 minutes)
        public float residentsNearClinic;
        public float residentsNearCool;
        public float[] clinicXZ;            // places in or near the district, metres from the SW corner
        public float[] coolXZ;
        public string source;
    }

    // Street-tree spots (make_tree_spots.py): along both kerbs of OSM streets, SPACING apart, not at
    // crossings, on carriageways or on buildings. xz = metres east, north of the grid's SW corner.
    [Serializable]
    public class TreeSpotsInfo
    {
        public int available;
        public int count;
        public float[] xz;
        public float spacingM;
        public float kerbInsetM;
        public float crossingM;
        public float buildingClearM;
        public float minGapM;
        public string source;
    }

    // Public open space from OpenStreetMap (make_open_space.py), for the SDG 11.7.1-style figure.
    [Serializable]
    public class OpenSpaceInfo
    {
        public int available;
        public float areaM2;
        public float share;                 // of the valid blocks' land
        public float residentsWithin;       // within accessM of any open space
        public float accessM;
        public float largeM2;               // "large" open space: at least this (1 ha)
        public float largeAccessM;          // WHO Europe proposal: 300 m
        public int largePieces;
        public float residentsWithinLarge;
        public int polygons;
        public float minAreaM2;
        public string osmTimestamp;
        public string source;
    }

    // Summer night surface heat (make_night_heat.py): what the nights are and how far to trust them.
    [Serializable]
    public class NightHeatInfo
    {
        public int available;
        public int nights;
        public string[] dates;
        public float typicalC, typicalDayC;   // the district's typical block, at night and at ~10:30
        public float spreadC;                 // 5th to 95th percentile of the blocks at night
        public float reliability;
        public float sharedHottest;           // share of the warmest third at night also hottest by day
        public int nightOnlyBlocks;
        public float nightOnlyResidents;
        public string source;
    }

    // The scenes behind the hottest-days arrays (make_hot_days.py).
    [Serializable]
    public class HotDaysInfo
    {
        public int available;
        public int scenes;
        public string[] dates;
        public float[] districtMedianC;
        public int percentile;
        public string method;
    }

    // How far the district's inputs can be trusted (quality.py summary).
    [Serializable]
    public class DataQualityInfo
    {
        public int available;
        public float high;               // shares of measured blocks per label
        public float medium;
        public float low;
        public float footprintHigh;      // mapped share for "high" / "medium" footprints
        public float footprintMedium;
        public float heightShare;        // measured-height share for "high" heights
        public string footprintReference; // what the OSM footprints were checked against
        public float footprintsFilled;   // share of buildings from machine-learned outlines (OSM gaps)
        public float filledMaxHigh;      // above this filled share a block's footprints are at best medium
    }

    // EnMAP material model (analysis enmap_materials.py): what the cooling measures do when the
    // block materials come from EnMAP, and the figures the analysis computed with it.
    [Serializable]
    public class EnmapInfo
    {
        public int available;
        public string sceneId;
        public string acquired;
        public int libraryPixels;
        public string library;
        // 1: the city's own library, checked by eye (Cairo); 0: Cairo's library borrowed.
        public int libraryLocal;
        // Heat model, same blocks and held-out 1 km tiles: Sentinel-2 shares vs EnMAP fractions.
        // Version 2 (app v1.4) adds the SWIR band depths and Landsat's 100 m thermal footprint.
        public int modelVersion;
        public float footprintFwhmM;
        public int modelBlocks;
        public float r2Sentinel2;
        public float maeSentinel2;
        public float r2EnmapV1;
        public float maeEnmapV1;
        public float r2Enmap;
        // Heat model v3 (app v1.9) keeps v2's held-out score here for comparison.
        public float r2EnmapV2;
        // Heat model v4 (v1.13) adds the whole spectrum as principal components: v3's score, and
        // how many components (0: the city stays on v3).
        public float r2EnmapV3;
        public int spectrumComponents;
        public bool UsesSpectrum => modelVersion >= 4 && spectrumComponents > 0;
        public float maeEnmap;
        public float r2Enmap2km;
        public float r2Enmap3km;
        public string[] warnings;
        // Exports before v1.4 had no libraryLocal: their library was Cairo's own.
        public bool LibraryCheckedHere => libraryLocal == 1 || modelVersion < 2;
        // Broadband albedo measured from each library spectrum.
        public float albedoPaleRoof;
        public float albedoDustyRoof;
        public float albedoAsphalt;
        public float albedoSand;
        // Surface temperature change per unit block area treated.
        public float coolRoofPaleDeltaC;
        public float coolRoofDustyDeltaC;
        public float coolPavementDeltaC;
        public float treesDeltaC;
        public float pocketParkDeltaC;
        // Weak and strong end of each effect (app v1.4): cool roofs and pavements over the
        // published -4 to -8 K per unit albedo, trees and parks from a spatial bootstrap.
        public float dtsPerAlbedoWeak;
        public float dtsPerAlbedoStrong;
        public float coolRoofPaleDeltaCWeak, coolRoofPaleDeltaCStrong;
        public float coolRoofDustyDeltaCWeak, coolRoofDustyDeltaCStrong;
        public float coolPavementDeltaCWeak, coolPavementDeltaCStrong;
        public float treesDeltaCWeak, treesDeltaCStrong;
        public float pocketParkDeltaCWeak, pocketParkDeltaCStrong;
        public bool HasRanges => dtsPerAlbedoWeak < 0f;
        // App v1.10: where the tree / park effect comes from ("city", or "cairo" when too few
        // blocks here could be converted), whether it hit the cap, and the published span of
        // cool-roof sensitivities (shown, not used for the plan).
        public string treesSource, pocketParkSource;
        public int treesCapped, pocketParkCapped;
        public float effectCapC;
        public int minEligibleBlocks, treesEligibleBlocks, pocketParkEligibleBlocks;
        public float dtsPerAlbedoLiteratureWeak, dtsPerAlbedoLiteratureStrong;
        // Area of applicability (heat model v3): blocks whose inputs are unlike any block the
        // model learned from, today and in the targeted plan's treated blocks after it.
        public float aoaThreshold;
        public int aoaBlocks, aoaOutsideToday, aoaPlanTreated, aoaPlanOutside, aoaPlanOutsideBefore;
        public bool HasAoa => aoaBlocks > 0;
        public bool TreesFromCairo => treesSource == "cairo";
        public bool ParksFromCairo => pocketParkSource == "cairo";
        // Fitted coefficients vs sand (deg C per unit block fraction).
        public float coefPaleRoof;
        public float coefDustyRoof;
        public float coefAsphalt;
        public float coefVegetation;
        public float coefShade;
        public string attribution;
        // The analysis's own figures with this model (the self-test checks the app matches them).
        public float exposureBefore;
        public float pctCoolRoofs;
        public float pctStreetTrees;
        public float pctCoolPavements;
        public float pctPocketParks;
        public int targetedBlocks;
        public int targetedParks;        // 1: pocket parks are part of the targeted plan (Riyadh)
        public string targetedMeasures;  // "cool roofs + street trees + ..."
        public float targetedExposureAfter;
        public float targetedPct;
        public float targetedPctWeak;    // every effect at its weak end
        public float targetedPctStrong;  // every effect at its strong end
        public float targetedResidentsCooled;
    }

    [Serializable]
    public class GrowthInfo
    {
        public int available;
        public int firstYear;
        public int lastYear;
        public float builtFirstKm2;  // Building footprint area in the district, first year.
        public float builtLastKm2;
        public int newBlocks;
        public int denserBlocks;
        public float denserMin;      // Cover gain that makes a built-up block "denser".
        public string source;
    }

    // Shares of the district's buildings by height source (export.py _height_shares).
    [Serializable]
    public class HeightSources
    {
        public float osmHeight;      // OSM height tag
        public float osmLevels;      // OSM storeys x storey height
        public float openBuildings;  // Google Open Buildings 2.5D estimate
        public float ghsl;           // GHSL GHS-BUILT-H 2018, 100 m average (fallback)
        public float @default;       // the config default (5 storeys): no height data
    }

    [Serializable]
    public class BuildingArrays
    {
        public int count;
        public int[] vertexStart;
        public int[] vertexCount;
        public float[] heightM;
        public int[] blockIndex;
        public float[] xz;
    }

    [Serializable]
    public class SourceInfo
    {
        public string satellite;     // e.g. "Landsat 9"
        public string collection;    // Planetary Computer STAC collection id
        public string use;           // What the analysis used it for
        public string[] sceneIds;
        public string firstDate;
        public string lastDate;
        public string previewQuery;  // Data API rendering parameters for the preview image
        public string itemUrl;       // If set, verify by fetching this STAC item (DLR / EnMAP)
    }

    [Serializable]
    public class FlyInInfo
    {
        public string collection;
        public string item;
        public string date;
        public float[] bbox;         // [min_lon, min_lat, max_lon, max_lat]
        public string query;         // Data API rendering parameters
    }

    // EnMAP result (analysis notebook 05): how much better hyperspectral spectra explain
    // block surface heat than Sentinel-2, with our model features, spatial CV.
    [Serializable]
    public class HyperspectralInfo
    {
        public int available;
        public string sceneId;
        public string acquired;
        public float r2Multispectral;
        public float r2Hyperspectral;
        // Spectra alone, same scene: EnMAP averaged into Sentinel-2's six bands vs the full spectrum.
        public float r2SpectraS2Bands;
        public float r2SpectraFull;
        public string attribution;   // Required by the EnMAP licence on every derived output.
    }

    [Serializable]
    public class ModelCoefficients
    {
        public float intercept;
        public float vegFrac;
        public float darkRoofFrac;
        public float darkGroundFrac;
        public float soilFrac;
        public float roofFrac;
        public float meanHeightM;
        public float r2SpatialCv;
        public float maeSpatialCv;
        public int nBlocks;
        // Surface temperature change per unit block area coated, by starting roof type.
        public float coolRoofDarkDeltaC;
        public float coolRoofPaleDeltaC;
        public string coolRoofMethod;
        // Per unit of block area converted (cool pavement: literature; pocket park: our model).
        public float coolPavementDeltaC;
        public float pocketParkDeltaC;
        // Adoption caps: share of a block's dark ground (trees) / bare sand (parks) convertible.
        public float treeMaxShare;
        public float parkMaxShare;
        // Heat exposure = residents x max(0, LST - heatReferenceC), in person-degrees.
        public float heatReferenceC;
        // App v1.11: "v3-sentinel2" when the scores above and the tree / park effects below come
        // from heat model v3 on Sentinel-2 (analysis heat_model_s2.py; cities analysed in the
        // app); "linear-sentinel2" or empty for the straight-line model (linear* keep its scores).
        public string heatModel;
        public float linearR2SpatialCv, linearMaeSpatialCv, r2SpatialCv2km, r2SpatialCv3km;
        public float treesDeltaC, treesDeltaCWeak, treesDeltaCStrong;
        public float pocketParkDeltaCWeak, pocketParkDeltaCStrong;
        public string treesSource, pocketParkSource;
        public bool IsV3 => heatModel == "v3-sentinel2";
    }
}
