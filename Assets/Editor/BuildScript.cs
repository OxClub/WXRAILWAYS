using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class BuildScript
{
    public static void Build()
    {
        Directory.CreateDirectory("Assets/Scenes");
        var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
        RenderSettings.fog = true;
        RenderSettings.fogMode = FogMode.Linear;
        EditorSceneManager.SaveScene(scene, "Assets/Scenes/Main.unity");
        // material asset so the shader is included in the APK
        AssetDatabase.CreateAsset(new Material(Shader.Find("Standard")) { enableInstancing = true }, "Assets/Resources/Base.mat");
        AssetDatabase.SaveAssets();

        PlayerSettings.productName = "WX Railways Game";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.wxrailways.game");
        PlayerSettings.defaultInterfaceOrientation = UIOrientation.LandscapeLeft;

        string path = "build/Android/WXRailways.apk";
        var args = Environment.GetCommandLineArgs();
        int i = Array.IndexOf(args, "-customBuildPath");
        if (i >= 0) path = args[i + 1];
        if (!path.EndsWith(".apk")) path += ".apk";

        var report = BuildPipeline.BuildPlayer(new[] { "Assets/Scenes/Main.unity" },
            path, BuildTarget.Android, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded) EditorApplication.Exit(1);
    }
}
