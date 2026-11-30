#if UNITY_EDITOR && !SEABREEZE_DISABLE_QUICK_VERIFY
using Seabreeze.QuickVerify;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace Seabreeze.Editor
{
    [InitializeOnLoad]
    public static class QuickVerifyMenu
    {
        const string Root = "Seabreeze/Quick Verify (测试外挂)/";
        const string EntryScenePath = "Assets/Seabreeze/Scenes/Street.unity";

        static QuickVerifyMenu()
        {
            EditorApplication.update += EnsureEntrySceneTick;
            EditorSceneManager.activeSceneChangedInEditMode += (_, __) => SyncPlayModeStartScene();
            EditorApplication.playModeStateChanged += state =>
            {
                if (state == PlayModeStateChange.ExitingEditMode)
                    SyncPlayModeStartScene();
            };
        }

        static void SyncPlayModeStartScene()
        {
            if (Application.isBatchMode) return;
            var active = EditorSceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(active.path))
            {
                var entry = AssetDatabase.LoadAssetAtPath<SceneAsset>(EntryScenePath);
                if (entry != null) EditorSceneManager.playModeStartScene = entry;
            }
            else if (EditorSceneManager.playModeStartScene != null)
            {
                EditorSceneManager.playModeStartScene = null;
            }
        }

        static void EnsureEntrySceneTick()
        {
            if (Application.isBatchMode || EditorApplication.isCompiling || EditorApplication.isUpdating || EditorApplication.isPlayingOrWillChangePlaymode)
                return;
            EditorApplication.update -= EnsureEntrySceneTick;
            SyncPlayModeStartScene();
            var active = EditorSceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(active.path) && active.rootCount <= 2 && AssetDatabase.LoadAssetAtPath<SceneAsset>(EntryScenePath) != null)
            {
                EditorSceneManager.OpenScene(EntryScenePath);
                EditorSceneManager.playModeStartScene = null;
            }
        }

        [MenuItem(Root + "★ 一键启动 Day 2 上午测试（自动切本地服务 + Play）", priority = 0)]
        public static void OneClickLaunchDay2Local()
        {
            QuickVerifySettings.Enabled = true;
            QuickVerifySettings.Expanded = true;
            QuickVerifySettings.BootPreset = QuickVerifyBootPreset.Day2Morning;
#if UNITY_EDITOR_OSX
            if (!EditorApplication.isPlaying)
                CloudGameSession.EditorPrefersLocal = true;
#endif
            if (!EditorApplication.isPlaying)
            {
                if (string.IsNullOrEmpty(EditorSceneManager.GetActiveScene().path))
                    EditorSceneManager.OpenScene(EntryScenePath);
                EditorApplication.isPlaying = true;
                return;
            }
            QuickVerifyController.Instance?.JumpToDailyDay(2, TimePeriod.Morning, PlaceId.Street, true);
        }

        [MenuItem(Root + "启用测试外挂悬浮窗 (Enable Plugin)", priority = 10)]
        public static void ToggleEnabled()
        {
            QuickVerifySettings.Enabled = !QuickVerifySettings.Enabled;
            Debug.Log("[QuickVerify] 测试外挂已" + (QuickVerifySettings.Enabled ? "启用" : "停用"));
        }

        [MenuItem(Root + "启用测试外挂悬浮窗 (Enable Plugin)", true)]
        public static bool ValidateToggleEnabled()
        {
            Menu.SetChecked(Root + "启用测试外挂悬浮窗 (Enable Plugin)", QuickVerifySettings.Enabled);
            return true;
        }

        [MenuItem(Root + "展开或收起面板 (Ctrl+K / F9)", priority = 11)]
        public static void ToggleDrawer()
        {
            QuickVerifySettings.Enabled = true;
            if (EditorApplication.isPlaying && QuickVerifyController.Instance != null)
            {
                var overlay = QuickVerifyController.Instance.GetComponent<QuickVerifyOverlay>();
                if (overlay != null) { overlay.ToggleExpanded(); return; }
            }
            QuickVerifySettings.Expanded = !QuickVerifySettings.Expanded;
        }

        [MenuItem(Root + "Play 启动预设：正常进标题页", priority = 30)]
        public static void SetBootNone() => QuickVerifySettings.BootPreset = QuickVerifyBootPreset.None;

        [MenuItem(Root + "Play 启动预设：正常进标题页", true)]
        public static bool ValidateBootNone()
        {
            Menu.SetChecked(Root + "Play 启动预设：正常进标题页", QuickVerifySettings.BootPreset == QuickVerifyBootPreset.None);
            return true;
        }

        [MenuItem(Root + "Play 启动预设：自动直达 Day 2 上午（跳过首日）", priority = 31)]
        public static void SetBootDay2Morning()
        {
            QuickVerifySettings.Enabled = true;
            QuickVerifySettings.BootPreset = QuickVerifyBootPreset.Day2Morning;
            Debug.Log("[QuickVerify] 已设置：点击 Play 后自动跳过首日剧情，直达 Day 2 上午。");
        }

        [MenuItem(Root + "Play 启动预设：自动直达 Day 2 上午（跳过首日）", true)]
        public static bool ValidateBootDay2Morning()
        {
            Menu.SetChecked(Root + "Play 启动预设：自动直达 Day 2 上午（跳过首日）", QuickVerifySettings.BootPreset == QuickVerifyBootPreset.Day2Morning);
            return true;
        }

        [MenuItem(Root + "Play 启动预设：自动直达 Day 2 夜晚（测直播+跨天）", priority = 32)]
        public static void SetBootDay2Night()
        {
            QuickVerifySettings.Enabled = true;
            QuickVerifySettings.BootPreset = QuickVerifyBootPreset.Day2NightLive;
            Debug.Log("[QuickVerify] 已设置：点击 Play 后自动直达 Day 2 夜晚（直播就绪）。");
        }

        [MenuItem(Root + "Play 启动预设：自动直达 Day 2 夜晚（测直播+跨天）", true)]
        public static bool ValidateBootDay2Night()
        {
            Menu.SetChecked(Root + "Play 启动预设：自动直达 Day 2 夜晚（测直播+跨天）", QuickVerifySettings.BootPreset == QuickVerifyBootPreset.Day2NightLive);
            return true;
        }
    }
}
#endif
