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
            string mode = (Environment.GetEnvironmentVariable("WEBGL_TEXTURE_QUALITY") ?? "lossless").Trim().ToLowerInvariant();
            int updated = 0;
            if (mode == "compact")
            {
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/CastMotion", 512, 65, true, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/PlayerMotion", 512, 65, true, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/ZhengyiMotion", 512, 65, true, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/IslandMorning", 1024, 75, true, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/IslandEvening", 1024, 75, true, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art", 1024, 75, true, TextureImporterCompression.Compressed, false);
                updated += OverrideFolderTextures("Assets/Seabreeze/Art/Island", 1024, 75, true, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/UI/ZLive/Art", 1024, 75, false, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Live2D/Models", 1024, 75, false, TextureImporterCompression.Compressed);
            }
            else
            {
                // Lossless WebGL preset: keep all island maps (day/morning/evening) and primary Live2D models
                // at full native resolution with zero crunch, while staying safely below WebGL's 2 GiB .data ceiling.
                updated += OverrideFolderTextures("Assets/Seabreeze/Art/Island", 8192, 100, false, TextureImporterCompression.Uncompressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/IslandMorning", 8192, 100, false, TextureImporterCompression.Uncompressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/IslandEvening", 8192, 100, false, TextureImporterCompression.Uncompressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art", 4096, 100, false, TextureImporterCompression.Uncompressed, false);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/PlayerMotion", 2048, 100, false, TextureImporterCompression.Uncompressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/ZhengyiMotion", 2048, 100, false, TextureImporterCompression.Uncompressed);
                // 961 street-walk frames (~260-480px tall on Retina); 512px non-crunched stays pixel-crisp without exceeding 2 GiB.
                updated += OverrideFolderTextures("Assets/Seabreeze/Resources/Art/CastMotion", 512, 100, false, TextureImporterCompression.CompressedHQ);
                // Active Live2D models at full 4096x4096 native resolution, zero crunch.
                updated += OverrideFolderTextures("Assets/Seabreeze/Live2D/Models", 4096, 100, false, TextureImporterCompression.CompressedHQ);
                updated += OverrideFolderTextures("Assets/Seabreeze/Live2D/Models/ZFinal-v03", 4096, 100, false, TextureImporterCompression.Uncompressed);
                // Legacy fallback Live2D assets unused when ZFinal-v03 is present.
                updated += OverrideFolderTextures("Assets/Seabreeze/Live2D/Models/Z", 2048, 85, false, TextureImporterCompression.Compressed);
                updated += OverrideFolderTextures("Assets/Seabreeze/UI/ZLive/Art", 2048, 85, false, TextureImporterCompression.Compressed);
            }
            AssetDatabase.SaveAssets();
            Debug.Log($"[WebGLBuilder] 已更新 {updated} 张贴图的 WebGL 平台画质覆写 (mode={mode}，不影响 macOS 桌面画质)。");
        }

        static int OverrideFolderTextures(
            string folder,
            int maxSize,
            int quality,
            bool crunched,
            TextureImporterCompression compression,
            bool includeSubfolders = true)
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
                                   settings.crunchedCompression != crunched ||
                                   settings.textureCompression != compression;
                    if (!changed) continue;
                    settings.name = "WebGL";
                    settings.overridden = true;
                    settings.maxTextureSize = maxSize;
                    settings.format = TextureImporterFormat.Automatic;
                    settings.textureCompression = compression;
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
