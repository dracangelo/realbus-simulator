#if UNITY_EDITOR
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class TrafficStressTestSceneBuilder
{
    const string GameplayScenePath = "Assets/_Game/Scenes/GameScene.unity";
    const string ScenePath = "Assets/_Game/Scenes/TrafficStressTest_A54.unity";

    [MenuItem("Tools/RealBus/Build Traffic Stress Test Scene (A54)")]
    public static void Build()
    {
        // Benchmark the real scene so the device sees the shipped road graph,
        // imported traffic models, world streaming and quality settings.
        var scene = EditorSceneManager.OpenScene(GameplayScenePath, OpenSceneMode.Single);

        var testRoot = new GameObject("A54 Traffic Stress Benchmark");
        var benchmark = testRoot.AddComponent<TrafficStressTest>();
        benchmark.autoStart = true;
        benchmark.poolWarmupTimeoutSeconds = 240f;
        benchmark.startVehicles = 10;
        benchmark.stepVehicles = 10;
        benchmark.maxVehicles = TrafficPerformancePolicy.ImportedPoolSize;
        benchmark.settleSecondsPerStep = 12f;
        benchmark.sampleFrames = 300;
        benchmark.cliffThresholdPercentDrop = 20f;

        var hud = testRoot.AddComponent<TrafficDebugHUD>();
        hud.visible = true;

        if (!EditorSceneManager.SaveScene(scene, ScenePath, true))
        {
            Debug.LogError("Could not save the A54 traffic stress scene.");
            return;
        }

        AssetDatabase.Refresh();
        Debug.Log("A54 traffic stress scene created at " + ScenePath +
            ". It profiles the real gameplay scene in 10-vehicle steps and writes a CSV report to persistentDataPath.");
    }
}
#endif
