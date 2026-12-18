#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using UnityEditor;
using UnityEngine;
using Debug = UnityEngine.Debug;

/// <summary>
/// Runs every content builder in the project, in the order they depend on each
/// other, so new downloads in <c>Assets/unity models</c> become game content in
/// one step:
///
/// <code>
/// Tools > RealBus > Build Everything
/// tools/build_everything.sh            (headless, editor closed)
/// </code>
///
/// One failing builder is reported and the rest still run. The summary lists
/// each step with its time and result, and in batch mode the exit code is 1 when
/// any step failed.
/// </summary>
public static class BuildEverything
{
    struct Step
    {
        public string name;
        public Action run;
        public Step(string name, Action run) { this.name = name; this.run = run; }
    }

    /// <summary>The builders, in dependency order.</summary>
    static IEnumerable<Step> Steps()
    {
        // The new city/sign/light/road packs append their own catalog entries, so
        // they go before the generator that wires buses, stops and stations.
        // Textures first, so every material and prefab built below binds maps that
        // are already at their native resolution.
        yield return new Step("Model textures at native resolution", ImportedTextureSharpener.Sharpen);
        yield return new Step("New model packs (signs, lights, roads, city props)", NewModelPackImporter.Build);
        yield return new Step("Buses, bus stops, fuel stations, roads and depots", () => ImportedModelWiringGenerator.GenerateAll(false));
        yield return new Step("Live city models (trees, plants, benches, billboards)", LiveCityModelImporter.Build);
        yield return new Step("Traffic vehicles", TrafficModelImporter.Build);
        yield return new Step("Street furniture", StreetFurnitureImporter.Build);
        yield return new Step("Building models", BuildingModelImporter.Build);
        yield return new Step("Road barrier material", RoadBarrierImporter.EnsureMaterial);
        yield return new Step("Pedestrians and footway paving", PedestrianModelImporter.Build);
        yield return new Step("Route links", () => RouteAssetRegistry.RepairImportedRoutes(true));
        yield return new Step("Cinematic look (post-processing)", CinematicLookBuilder.Build);
    }

    [MenuItem("Tools/RealBus/Build Everything", priority = 0)]
    public static void RunFromMenu()
    {
        bool ok = Run(out string summary);
        EditorUtility.DisplayDialog(ok ? "RealBus: everything built" : "RealBus: some builders failed", summary, "OK");
    }

    /// <summary>Batch entry point: <c>-executeMethod BuildEverything.RunBatch</c>.</summary>
    public static void RunBatch()
    {
        bool ok = false;
        try { ok = Run(out _); }
        catch (Exception exception) { Debug.LogException(exception); }
        EditorApplication.Exit(ok ? 0 : 1);
    }

    public static bool Run(out string summary)
    {
        var report = new StringBuilder();
        var total = Stopwatch.StartNew();
        int failed = 0, index = 0;
        var steps = new List<Step>(Steps());
        AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        foreach (Step step in steps)
        {
            index++;
            EditorUtility.DisplayProgressBar("RealBus: Build Everything", $"{index}/{steps.Count}  {step.name}", (index - 1f) / steps.Count);
            var watch = Stopwatch.StartNew();
            string result;
            try
            {
                step.run();
                result = "done";
            }
            catch (Exception exception)
            {
                failed++;
                result = "FAILED: " + exception.Message;
                Debug.LogException(exception);
            }
            string line = $"{index}. {step.name}: {result} ({watch.Elapsed.TotalSeconds:F0} s)";
            report.AppendLine(line);
            Debug.Log("[BuildEverything] " + line);
        }
        EditorUtility.ClearProgressBar();
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();
        report.AppendLine($"\n{steps.Count - failed}/{steps.Count} builders succeeded in {total.Elapsed.TotalMinutes:F1} min.");
        summary = report.ToString();
        Debug.Log("[BuildEverything] " + summary.Replace('\n', ' '));
        return failed == 0;
    }
}
#endif
