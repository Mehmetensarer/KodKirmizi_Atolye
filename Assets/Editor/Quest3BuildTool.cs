using System;
using System.IO;
using System.Text;
using UnityEditor;
using UnityEditor.Build.Reporting;
using UnityEditor.XR.Management;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.XR.Management;

/// <summary>
/// Meta Quest 3 kablosuz (Android APK) derlemesi için proje ayarlarını kontrol eden ve
/// tek tıkla APK üreten Editör yardımcı aracı.
/// </summary>
public static class Quest3BuildTool
{
    private const string ScenePath = "Assets/Scenes/SampleScene.unity";
    private const string ApkOutputPath = "Builds/KodKirmizi_Quest3.apk";

    [MenuItem("Tools/Kod Kirmizi/Quest 3 Kablosuz Hazirlik Kontrolu")]
    public static void ValidateQuest3ReadinessMenu()
    {
        bool allOk = EvaluateReadiness(out string report);
        Debug.Log(report);
        EditorUtility.DisplayDialog(
            allOk ? "Quest 3 Hazırlık Kontrolü: HAZIR" : "Quest 3 Hazırlık Kontrolü: Eksikler Var",
            report,
            "Tamam");
    }

    [MenuItem("Tools/Kod Kirmizi/Quest 3 APK Olustur (Builds)")]
    public static void BuildQuest3Apk()
    {
        if (!BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android))
        {
            EditorUtility.DisplayDialog(
                "Android Build Support Eksik",
                "Unity Editor içinde Android Build Support yüklü değil. Unity Hub'dan Android modülünü kurun.",
                "Tamam");
            return;
        }

        if (!EvaluateReadiness(out string report))
        {
            bool proceed = EditorUtility.DisplayDialog(
                "Quest 3 Hazırlık Uyarısı",
                report + "\n\nYine de APK derlemesine devam edilsin mi?",
                "Devam Et",
                "İptal");
            if (!proceed) return;
        }

        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android)
        {
            bool switched = EditorUserBuildSettings.SwitchActiveBuildTarget(BuildTargetGroup.Android, BuildTarget.Android);
            if (!switched)
            {
                EditorUtility.DisplayDialog("Platform Geçişi Başarısız", "Android platformuna geçiş yapılamadı.", "Tamam");
                return;
            }
        }

        EditorUserBuildSettings.androidBuildSubtarget = MobileTextureSubtarget.ASTC;

        string buildDir = Path.GetDirectoryName(ApkOutputPath);
        if (!string.IsNullOrEmpty(buildDir) && !Directory.Exists(buildDir))
        {
            Directory.CreateDirectory(buildDir);
        }

        string[] scenes = new string[] { ScenePath };
        BuildPlayerOptions options = new BuildPlayerOptions
        {
            scenes = scenes,
            locationPathName = ApkOutputPath,
            target = BuildTarget.Android,
            options = BuildOptions.None
        };

        BuildReport buildReport = BuildPipeline.BuildPlayer(options);
        if (buildReport.summary.result == BuildResult.Succeeded)
        {
            float mb = buildReport.summary.totalSize / (1024f * 1024f);
            string msg = $"Quest 3 APK başarıyla oluşturuldu!\n\nDosya: {Path.GetFullPath(ApkOutputPath)}\nBoyut: {mb:0.1f} MB";
            Debug.Log("[Quest3BuildTool] " + msg);
            EditorUtility.DisplayDialog("Quest 3 APK Hazır", msg, "Tamam");
        }
        else
        {
            string err = $"APK derlemesi başarısız: {buildReport.summary.result} (Hata sayısı: {buildReport.summary.totalErrors})";
            Debug.LogError("[Quest3BuildTool] " + err);
            EditorUtility.DisplayDialog("Derleme Hatası", err, "Tamam");
        }
    }

    private static bool EvaluateReadiness(out string summary)
    {
        bool ok = true;
        StringBuilder sb = new StringBuilder();

        bool androidSupported = BuildPipeline.IsBuildTargetSupported(BuildTargetGroup.Android, BuildTarget.Android);
        AppendCheck(sb, androidSupported, "Android Build Support kurulu", ref ok);

        bool sceneEnabled = false;
        foreach (EditorBuildSettingsScene s in EditorBuildSettings.scenes)
        {
            if (s != null && s.enabled && string.Equals(s.path, ScenePath, StringComparison.OrdinalIgnoreCase))
            {
                sceneEnabled = true;
                break;
            }
        }
        AppendCheck(sb, sceneEnabled, "SampleScene Build Settings'te aktif", ref ok);

        string pkg = PlayerSettings.GetApplicationIdentifier(BuildTargetGroup.Android);
        bool pkgValid = !string.IsNullOrEmpty(pkg) && pkg != "com.unity.template.vr";
        AppendCheck(sb, pkgValid, $"Android Paket Adı: {pkg}", ref ok);

        bool il2cpp = PlayerSettings.GetScriptingBackend(BuildTargetGroup.Android) == ScriptingImplementation.IL2CPP;
        AppendCheck(sb, il2cpp, "Scripting Backend: IL2CPP", ref ok);

        bool arm64 = (PlayerSettings.Android.targetArchitectures & AndroidArchitecture.ARM64) != 0;
        AppendCheck(sb, arm64, "Mimari: ARM64 aktif", ref ok);

        bool minSdkOk = (int)PlayerSettings.Android.minSdkVersion >= 29;
        AppendCheck(sb, minSdkOk, $"Min SDK: {(int)PlayerSettings.Android.minSdkVersion}", ref ok);

        GraphicsDeviceType[] apis = PlayerSettings.GetGraphicsAPIs(BuildTarget.Android);
        bool vulkan = apis != null && apis.Length > 0 && apis[0] == GraphicsDeviceType.Vulkan;
        AppendCheck(sb, vulkan, "Android Grafik API: Vulkan", ref ok);

        bool templatesOk =
            Resources.Load<Material>("RuntimeShaders/URP_Lit_Template") != null &&
            Resources.Load<Material>("RuntimeShaders/URP_Unlit_Opaque_Template") != null &&
            Resources.Load<Material>("RuntimeShaders/URP_Unlit_Transparent_Template") != null &&
            Resources.Load<Material>("RuntimeShaders/URP_Particles_Alpha_Template") != null &&
            Resources.Load<Material>("RuntimeShaders/URP_Particles_Additive_Template") != null;
        AppendCheck(sb, templatesOk, "Resources/RuntimeShaders şablonları mevcut", ref ok);

        UniversalRenderPipelineAsset androidUrp = AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(
            "Assets/Settings/Project Configuration/Performance URP Config.asset");
        bool urpLightsOk = androidUrp != null && androidUrp.additionalLightsRenderingMode == LightRenderingMode.PerPixel;
        AppendCheck(sb, urpLightsOk, "Android URP Additional Lights (PerPixel) açık", ref ok);

        XRGeneralSettingsPerBuildTarget perTarget = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(
            "Assets/XR/XRGeneralSettingsPerBuildTarget.asset");
        XRGeneralSettings androidXr = perTarget != null ? perTarget.SettingsForBuildTarget(BuildTargetGroup.Android) : null;
        bool openXrActive = androidXr != null && androidXr.AssignedSettings != null && androidXr.AssignedSettings.activeLoaders.Count > 0;
        AppendCheck(sb, openXrActive, "Android XR Plug-in Loader (OpenXR) aktif", ref ok);

        bool isAndroidTarget = EditorUserBuildSettings.activeBuildTarget == BuildTarget.Android;
        sb.AppendLine(isAndroidTarget
            ? "[BİLGİ] Aktif Build Target zaten Android."
            : "[BİLGİ] Aktif Build Target şu an PC; APK alırken Android'e geçilecek (Switch Platform).");

        summary = sb.ToString();
        return ok;
    }

    private static void AppendCheck(StringBuilder sb, bool pass, string label, ref bool allOk)
    {
        if (!pass) allOk = false;
        sb.AppendLine((pass ? "[OK] " : "[EKSİK] ") + label);
    }
}
