#if UNITY_EDITOR && !SEABREEZE_DISABLE_QUICK_VERIFY
using Seabreeze.QuickVerify;
using UnityEditor;
using UnityEngine;

namespace Seabreeze.Editor
{
    public static class QuickVerifyMenu
    {
        const string Root = "Seabreeze/Quick Verify (测试外挂)/";

        [MenuItem(Root + "启用测试外挂悬浮窗 (Enable Plugin)", priority = 1)]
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

        [MenuItem(Root + "展开或收起面板 (F9)", priority = 2)]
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

        [MenuItem(Root + "Play 启动预设：正常进标题页", priority = 20)]
        public static void SetBootNone() => QuickVerifySettings.BootPreset = QuickVerifyBootPreset.None;

        [MenuItem(Root + "Play 启动预设：正常进标题页", true)]
        public static bool ValidateBootNone()
        {
            Menu.SetChecked(Root + "Play 启动预设：正常进标题页", QuickVerifySettings.BootPreset == QuickVerifyBootPreset.None);
            return true;
        }

        [MenuItem(Root + "Play 启动预设：自动直达 Day 2 上午（跳过首日）", priority = 21)]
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

        [MenuItem(Root + "Play 启动预设：自动直达 Day 2 夜晚（测直播+跨天）", priority = 22)]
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

        [MenuItem(Root + "运行中立即直达 Day 2 上午", priority = 40)]
        public static void ImmediateJumpDay2()
        {
            if (!EditorApplication.isPlaying || QuickVerifyController.Instance == null)
            {
                QuickVerifySettings.Enabled = true;
                QuickVerifySettings.BootPreset = QuickVerifyBootPreset.Day2Morning;
                EditorApplication.isPlaying = true;
                return;
            }
            QuickVerifyController.Instance.JumpToDailyDay(2, TimePeriod.Morning, PlaceId.Street, true);
        }
    }
}
#endif
