using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

/// <summary>Run by tools/build-shaders.sh: compiles the shaders into a bundle, and the test player.</summary>
public static class Build
{
    public static void All()
    {
        try { Bundle(); Player(); BundleWindows(); }
        catch (Exception e) { Debug.LogException(e); EditorApplication.Exit(1); }
    }

    public static void Bundle()
    {
        BundleFor(BuildTarget.StandaloneLinux64, "shaders.linux", new[] { GraphicsDeviceType.Vulkan, GraphicsDeviceType.OpenGLCore });
    }

    /// <summary>The same shaders for the Windows game, which draws with Direct3D 11 unless the player picks Vulkan.
    /// Needs the editor's Windows Build Support module. Last in All(), because it switches the project to Windows.</summary>
    public static void BundleWindows()
    {
        BundleFor(BuildTarget.StandaloneWindows64, "shaders.windows", new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Vulkan });
    }

    private static void BundleFor(BuildTarget target, string name, GraphicsDeviceType[] apis)
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Standalone, target))
            throw new Exception($"this editor cannot build for {target}: add its build support module in Unity Hub");
        PlayerSettings.colorSpace = ColorSpace.Linear;
        PlayerSettings.SetUseDefaultGraphicsAPIs(target, false);
        PlayerSettings.SetGraphicsAPIs(target, apis);
        var shaders = Directory.GetFiles("Assets/Shaders", "*.shader").Select(p => p.Replace('\\', '/')).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        foreach (var path in shaders)
        {
            var problems = ShaderUtil.GetShaderMessages(AssetDatabase.LoadAssetAtPath<Shader>(path));
            foreach (var m in problems) Debug.LogError($"{path}:{m.line}: {m.severity}: {m.message}");
            if (problems.Length > 0) throw new Exception(path + " has problems");
        }
        Directory.CreateDirectory("Build/bundles");
        var made = BuildPipeline.BuildAssetBundles("Build/bundles",
            new[] { new AssetBundleBuild { assetBundleName = name, assetNames = shaders } },
            BuildAssetBundleOptions.ForceRebuildAssetBundle | BuildAssetBundleOptions.StrictMode, target);
        if (made == null) throw new Exception($"{name} was not built");
        Debug.Log($"built {name} for {target} with {string.Join(", ", apis)}");
    }

    public static void Player() => PlayerFor(BuildTarget.StandaloneLinux64, "Build/player/test.x86_64");

    /// <summary>The same test player as a Windows program, for tools/test-world.sh with WINE set.</summary>
    public static void PlayerWindows()
    {
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11, GraphicsDeviceType.Vulkan });
        PlayerFor(BuildTarget.StandaloneWindows64, "Build/player-windows/test.exe");
    }

    private static void PlayerFor(BuildTarget target, string path)
    {
        PlayerSettings.companyName = "CustomWorlds";
        PlayerSettings.productName = "CustomWorldsTest";
        PlayerSettings.runInBackground = true;
        PlayerSettings.SetManagedStrippingLevel(UnityEditor.Build.NamedBuildTarget.Standalone, ManagedStrippingLevel.Disabled);
        PlayerSettings.enableFrameTimingStats = true;  // For the "speed" shots.
        PlayerSettings.graphicsJobs = false;  // As the game is built.
        QualitySettings.vSyncCount = 0;
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new GameObject("Test").AddComponent<Bootstrap>();
        EditorSceneManager.SaveScene(scene, "Assets/Test.unity");
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/Test.unity" }, path, target, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded) throw new Exception($"the test player for {target} was not built");
    }
}
