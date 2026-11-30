#if UNITY_EDITOR
using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;

namespace Seabreeze.Editor
{
    public static class FirstDayRuntimeVerification
    {
        [MenuItem("Seabreeze/First Day/Verify onboarding and daily cycle")]
        public static void Run()
        {
            if (EditorApplication.isPlaying) throw new InvalidOperationException("Run verification outside the user's live game.");
            string previous = SaveRepository.VerificationDirectory;
            string directory = Path.Combine(Path.GetTempPath(), "z-day01-verification-" + Guid.NewGuid().ToString("N"));
            GameObject root = null; int checks = 0;
            void Require(bool condition, string name) { if (!condition) throw new InvalidOperationException(name); checks++; }
            try
            {
                SaveRepository.VerificationDirectory = directory;
                root = new GameObject("Isolated first-day verification");
                var session = root.AddComponent<GameSession>(); session.Initialize(); session.Dialogue.Cancel();
                var firstDay = root.AddComponent<FirstDayDirector>(); firstDay.Initialize(session, null);
                typeof(GameSession).GetProperty(nameof(GameSession.FirstDay)).SetValue(session, firstDay);
                session.State = new SaveData { day = 1, playerName = "小海", firstDay = FirstDayState.NewJourney() };
                session.Clock.Refresh();
                string opening = Guid.NewGuid().ToString();
                Require(!session.Clock.CompleteLiveSession(opening) && session.State.day == 1, "Opening room must not change the day");
                session.Clock.Advance();
                Require(session.State.restActions == 0, "Onboarding must not spend ordinary rest slots");
                session.State.firstDay.phase = FirstDayPhase.EveningLive;
                string firstEvening = Guid.NewGuid().ToString();
                Require(session.Clock.CompleteLiveSession(firstEvening), "First evening completion must be accepted");
                Require(session.Clock.PendingNightRest && session.State.firstDay.phase == FirstDayPhase.Complete, "First evening unlocks bed rest");
                session.State.place = nameof(PlaceId.PlayerHome);
                Require(session.Clock.CompleteNightRest(), "Sleeping at home enters Day 2 Morning");
                Require(session.State.day == 2 && session.Clock.Period == TimePeriod.Morning && !session.Clock.LiveReady, "First evening hands off to day 2 morning");
                Require(!session.Clock.CompleteLiveSession(firstEvening) && session.State.day == 2, "Duplicate room completion must not advance twice");
                Require(!session.Clock.CompleteLiveSession(Guid.NewGuid().ToString()), "A daily room cannot finish before Night");
                Require(session.Clock.AdvanceForActivity("完成了码头物资整理") && session.Clock.Period == TimePeriod.Afternoon && !session.Clock.LiveReady, "Activity advances Morning to Afternoon");
                session.Clock.Advance();
                Require(session.Clock.Period == TimePeriod.Evening && !session.Clock.LiveReady, "Optional rest advances Afternoon to Evening");
                session.Clock.Advance();
                Require(session.Clock.Period == TimePeriod.Night && session.Clock.LiveReady, "Reaching Night unlocks daily broadcast");
                session.Clock.Advance(); Require(session.Clock.Period == TimePeriod.Night && session.State.day == 2, "Additional rest at Night does not bypass the room");
                Require(session.Save(), "Save completed night state");
                var loaded = SaveRepository.Load();
                Require(loaded.day == 2 && loaded.period == (int)TimePeriod.Night && loaded.playerName == "小海" && loaded.firstDay.phase == FirstDayPhase.Complete, "Reload preserves identity and daily handoff");
                session.State = loaded;
                Require(session.Clock.CompleteLiveSession(Guid.NewGuid().ToString()) && session.Clock.PendingNightRest, "Daily broadcast unlocks sleep");
                session.State.place = nameof(PlaceId.PlayerHome);
                Require(session.Clock.CompleteNightRest() && session.State.day == 3 && session.Clock.Period == TimePeriod.Morning, "Sleeping enters Day 3 Morning");
                session.State.day = 8; session.State.period = (int)TimePeriod.Night; session.Clock.Refresh();
                Require(session.Clock.LiveReady && session.Clock.CompleteLiveSession(Guid.NewGuid().ToString()), "Unlimited multi-day supports Day 8+ broadcast");
                session.State.place = nameof(PlaceId.PlayerHome);
                Require(session.Clock.CompleteNightRest() && session.State.day == 9, "Unlimited multi-day advances cleanly to Day 9");
                session.State.firstDay = FirstDayState.NewJourney(); session.State.firstDay.phase = FirstDayPhase.MeetIslanders;
                session.State.place = nameof(PlaceId.Square);
                Require(!firstDay.CanTravel(PlaceId.Street), "Incomplete introductions keep the square boundary");
                session.State.firstDay.greeted.Add("z");
                session.State.firstDay.greeted.Add("z"); session.State.firstDay.Sanitize();
                Require(!firstDay.CanTravel(PlaceId.Street), "Duplicate greeting cannot advance progress");
                session.State.firstDay.greeted.Add("linxu");
                Require(!firstDay.CanTravel(PlaceId.Street), "Two different greetings are insufficient");
                session.State.firstDay.greeted.Add("liting");
                Require(firstDay.CanTravel(PlaceId.Street), "Three different introductions release the boundary");
                Require(PlayerIdentity.Normalize(" <小海>\n") == "小海", "Player name does not inject rich text");
                File.WriteAllText(Path.Combine(directory, "result.json"), "{\"passed\":true,\"checks\":" + checks + "}");
                Debug.Log("FIRST_DAY_RUNTIME_VERIFICATION_PASSED checks=" + checks + " evidence=" + directory);
            }
            finally
            {
                if (root != null) UnityEngine.Object.DestroyImmediate(root);
                SaveRepository.VerificationDirectory = previous;
            }
        }
    }
}
#endif
