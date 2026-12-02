using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

namespace Seabreeze.Editor
{
    public static class WebGLBuilder
    {
        [MenuItem("Seabreeze/WebGL/Build Public WebGL Release")]
        public static void BuildRelease()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode)
                throw new InvalidOperationException("请先退出 Play 模式再构建 WebGL。");

            string output = Path.GetFullPath(
                Environment.GetEnvironmentVariable("WEBGL_BUILD_OUTPUT")
                ?? Arg("-webglOutput", "Builds/WebGL"));
            string cdnBase = (Environment.GetEnvironmentVariable("WEBGL_CDN_BASE_URL") ?? "").Trim().TrimEnd('/');

            Directory.CreateDirectory(output);

            if (Environment.GetEnvironmentVariable("WEBGL_OPTIMIZE_TEXTURES") == "1")
            {
                ApplyWebGLTextureOverrides();
            }

            // Production WebGL optimization settings (without mutating macOS standalone settings).
            string compression = (Environment.GetEnvironmentVariable("WEBGL_COMPRESSION") ?? "brotli").Trim().ToLowerInvariant();
            PlayerSettings.WebGL.compressionFormat = compression == "gzip"
                ? WebGLCompressionFormat.Gzip
                : compression == "disabled"
                    ? WebGLCompressionFormat.Disabled
                    : WebGLCompressionFormat.Brotli;
            PlayerSettings.WebGL.decompressionFallback = false;
            PlayerSettings.WebGL.nameFilesAsHashes = true;
            PlayerSettings.WebGL.dataCaching = true;
            string symbols = (Environment.GetEnvironmentVariable("WEBGL_DEBUG_SYMBOLS") ?? "off").Trim().ToLowerInvariant();
            PlayerSettings.WebGL.debugSymbolMode = symbols == "embedded"
                ? WebGLDebugSymbolMode.Embedded
                : symbols == "external"
                    ? WebGLDebugSymbolMode.External
                    : WebGLDebugSymbolMode.Off;
            PlayerSettings.WebGL.exceptionSupport = WebGLExceptionSupport.ExplicitlyThrownExceptionsOnly;
            PlayerSettings.WebGL.initialMemorySize = 64;
            PlayerSettings.WebGL.maximumMemorySize = 2048;
            PlayerSettings.WebGL.memoryGrowthMode = WebGLMemoryGrowthMode.Geometric;
            PlayerSettings.WebGL.template = "PROJECT:Seabreeze";
            PlayerSettings.SetManagedStrippingLevel(NamedBuildTarget.WebGL, ManagedStrippingLevel.Medium);

            // Enable WASM 2023 when exposed by the active Unity 6 editor version.
            var wasm2023 = typeof(PlayerSettings.WebGL).GetProperty("wasm2023");
            if (wasm2023 != null && wasm2023.CanWrite) wasm2023.SetValue(null, true);

            string[] scenes = EditorBuildSettings.scenes
                .Where(s => s.enabled)
                .Select(s => s.path)
                .ToArray();
            if (scenes.Length == 0)
                throw new InvalidOperationException("EditorBuildSettings 中没有启用的场景。");

            var options = new BuildPlayerOptions
            {
                scenes = scenes,
                locationPathName = output,
                target = BuildTarget.WebGL,
                options = BuildOptions.None
            };

            BuildReport report = BuildPipeline.BuildPlayer(options);
            string summary = $"Result: {report.summary.result}\nUnity: {Application.unityVersion}\nScenes: {scenes.Length}\nErrors: {report.summary.totalErrors}\nWarnings: {report.summary.totalWarnings}\nTotalBytes: {report.summary.totalSize}\nDurationSec: {report.summary.totalTime.TotalSeconds:F1}\n";
            File.WriteAllText(Path.Combine(output, "webgl-build-report.txt"), summary);
            Debug.Log("[WebGLBuilder]\n" + summary);

            if (report.summary.result != BuildResult.Succeeded)
                throw new InvalidOperationException("WebGL 构建失败，请查看 Logs/webgl-build.log。");

            string indexPath = Path.Combine(output, "index.html");
            if (File.Exists(indexPath))
            {
                string html = File.ReadAllText(indexPath);
                html = html.Replace("__PROJECT_Z_CDN_BASE__", cdnBase);
                File.WriteAllText(indexPath, html);
            }
        }

        [MenuItem("Seabreeze/WebGL/Optimize WebGL Texture Overrides")]
        public static void ApplyWebGLTextureOverrides()
        {
            int updated = 0;
            updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/CastMotion", 512, 65, true);
            updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/PlayerMotion", 512, 65, true);
            updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/ZhengyiMotion", 512, 65, true);
            updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/IslandMorning", 1024, 75, true);
            updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/IslandEvening", 1024, 75, true);
            updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art", 1024, 75, true, false);
            updated += OverrideFolderTextures("Assets/Seabreeze/Art/Island", 1024, 75, true);
            updated += OverrideFolderTextures("Assets/Seabreeze/UI/ZLive/Art", 1024, 75, false);
            updated += OverrideFolderTextures("Assets/Seabreeze/Live2D/Models", 1024, 75, false);
            AssetDatabase.SaveAssets();
            Debug.Log($"[WebGLBuilder] 已更新 {updated} 张贴图的 WebGL 平台压缩覆写（不影响 macOS 桌面画质）。");
        }

        static int OverrideFolderTextures(string folder, int maxSize, int quality, bool crunched, bool includeSubfolders = true)
        {
            if (!AssetDatabase.IsValidFolder(folder)) return 0;
            string[] guids = AssetDatabase.FindAssets("t:Texture2D", new[] { folder });
            int count = 0;
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (string guid in guids)
                {
                    string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                    if (!includeSubfolders)
                    {
                        string dir = Path.GetDirectoryName(assetPath)?.Replace('\\', '/');
                        if (!string.Equals(dir, folder, StringComparison.Ordinal)) continue;
                    }
                    var importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
                    if (importer == null) continue;
                    var settings = importer.GetPlatformTextureSettings("WebGL");
                    bool changed = !settings.overridden ||
                                   settings.maxTextureSize != maxSize ||
                                   settings.compressionQuality != quality ||
                                   settings.crunchedCompression != crunched;
                    if (!changed) continue;
                    settings.name = "WebGL";
                    settings.overridden = true;
                    settings.maxTextureSize = maxSize;
                    settings.format = TextureImporterFormat.Automatic;
                    settings.textureCompression = TextureImporterCompression.Compressed;
                    settings.crunchedCompression = crunched;
                    settings.compressionQuality = quality;
                    importer.SetPlatformTextureSettings(settings);
                    importer.SaveAndReimport();
                    count++;
                }
            }
            finally
            {
                AssetDatabase.StopAssetEditing();
            }
            return count;
        }

        static string Arg(string name, string fallback)
        {
            var args = Environment.GetCommandLineArgs();
            int idx = Array.IndexOf(args, name);
            return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : fallback;
        }
    }
}
