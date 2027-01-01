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
        // see-through cut-out material (photo trees and grass) and the sky picture material
        var cut = new Material(Shader.Find("Standard")) { enableInstancing = true };
        cut.SetFloat("_Mode", 1);
        cut.SetFloat("_Cutoff", 0.4f);
        cut.SetFloat("_Glossiness", 0f);
        cut.EnableKeyword("_ALPHATEST_ON");
        cut.renderQueue = 2450;
        AssetDatabase.CreateAsset(cut, "Assets/Resources/Cutout.mat");
        AssetDatabase.CreateAsset(new Material(Shader.Find("Skybox/Panoramic")), "Assets/Resources/Sky.mat");
        AssetDatabase.SaveAssets();

        PlayerSettings.productName = "WX Railways Game";
        PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "com.wxrailways.game");
        // app icon
        AssetDatabase.ImportAsset("Assets/Icon/appicon.png");
        var icon = AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Icon/appicon.png");
        PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);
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
