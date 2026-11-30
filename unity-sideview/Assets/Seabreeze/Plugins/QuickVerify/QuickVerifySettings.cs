#if (UNITY_EDITOR || DEVELOPMENT_BUILD || SEABREEZE_QUICK_VERIFY) && !SEABREEZE_DISABLE_QUICK_VERIFY
using System;
using UnityEngine;

namespace Seabreeze.QuickVerify
{
    public enum QuickVerifyBootPreset
    {
        None = 0,
        Day2Morning = 1,
        Day2NightLive = 2
    }

    /// <summary>
    /// Persistent local preferences for the pluggable QuickVerify QA add-on.
    /// Stored in PlayerPrefs so zero project assets or user saves are polluted when disabled.
    /// </summary>
    public static class QuickVerifySettings
    {
        const string EnabledKey = "Seabreeze.QuickVerify.Enabled";
        const string BootPresetKey = "Seabreeze.QuickVerify.BootPreset";
        const string ExpandedKey = "Seabreeze.QuickVerify.Expanded";
        const string DefaultNameKey = "Seabreeze.QuickVerify.PlayerName";

        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Changed = null;
        }

        public static bool IsBlockedByCommandLine
        {
            get
            {
                var args = Environment.GetCommandLineArgs();
                for (int i = 0; i < args.Length; i++)
                {
                    if (args[i] == "-forceQuickVerify") return false;
                }
                if (Application.isBatchMode) return true;
                for (int i = 0; i < args.Length; i++)
                {
                    string a = args[i];
                    if (a == "-noQuickVerify" || a == "-memorySmokeOutput" || a == "-multiPortraitMapQA")
                        return true;
                }
                return false;
            }
        }

        public static bool Enabled
        {
            get => !IsBlockedByCommandLine && PlayerPrefs.GetInt(EnabledKey, 1) != 0;
            set
            {
                PlayerPrefs.SetInt(EnabledKey, value ? 1 : 0);
                PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        public static QuickVerifyBootPreset BootPreset
        {
            get => (QuickVerifyBootPreset)Mathf.Clamp(PlayerPrefs.GetInt(BootPresetKey, 0), 0, 2);
            set
            {
                PlayerPrefs.SetInt(BootPresetKey, (int)value);
                PlayerPrefs.Save();
                Changed?.Invoke();
            }
        }

        public static bool Expanded
        {
            get => PlayerPrefs.GetInt(ExpandedKey, 0) != 0;
            set
            {
                PlayerPrefs.SetInt(ExpandedKey, value ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        public static string DefaultPlayerName
        {
            get
            {
                string val = PlayerPrefs.GetString(DefaultNameKey, "小海");
                return string.IsNullOrWhiteSpace(val) ? "小海" : PlayerIdentity.Normalize(val);
            }
            set
            {
                string normalized = PlayerIdentity.Normalize(value);
                PlayerPrefs.SetString(DefaultNameKey, string.IsNullOrWhiteSpace(normalized) ? "小海" : normalized);
                PlayerPrefs.Save();
            }
        }
    }
}
#endif
