using System;
using UnityEngine;

namespace Seabreeze
{
    public sealed class GameClock : MonoBehaviour
    {
        GameSession session;
        public event Action Changed;
        public TimePeriod Period => session != null ? (TimePeriod)session.State.period : TimePeriod.Morning;
        public int Day => session != null ? session.State.day : 1;
        public int RestActions => session == null ? 0 : session.State.restActionDay == Day ? session.State.restActions : 0;
        string NightRestFlag => session?.State?.flags.Find(f=>f.StartsWith("night_rest_pending_"+Day+"_",StringComparison.Ordinal));
        public bool PendingNightRest => NightRestFlag != null;
        public bool LiveReady => !PendingNightRest && !(session?.FirstDay?.Active ?? false) && Period == TimePeriod.Night;
        public string TimeLabel => new[] { "上午  09:20", "午后  14:10", "傍晚  18:15", "夜晚  20:40" }[(int)Period];
        public string WeatherLabel => session != null ? session.State.weather : "晴";
        public void Initialize(GameSession owner) { session = owner; Refresh(); }
        public void Advance()
        {
            if (!session || session.Dialogue.IsOpen) return;
            AdvanceFromStory();
        }
        public bool AdvanceForActivity(string activityNote = null)
        {
            if (!session || session.State == null || PendingNightRest || (session.FirstDay?.Active ?? false)) return false;
            if (Period >= TimePeriod.Night)
            {
                if (!string.IsNullOrEmpty(activityNote)) session.Story?.Notify(activityNote);
                return false;
            }
            session.State.period = Math.Min(3, session.State.period + 1);
            session.State.restActionDay = Day;
            session.State.restActions = session.State.period == 3 ? 4 : session.State.period;
            Refresh();
            session.Story?.Evaluate();
            string timeNotice = "已是" + PeriodName(Period) + (Period == TimePeriod.Night ? " · 今晚直播已就绪" : "");
            session.Story?.Notify(string.IsNullOrEmpty(activityNote) ? ("忙完一阵，" + timeNotice + "。") : (activityNote + " · " + timeNotice));
            session.NotifyChanged();
            session.Save();
            return true;
        }
        internal void AdvanceFromStory()
        {
            if (!session) return;
            if (PendingNightRest) { session.Story?.Notify("回到床边按 E，休息一夜。"); return; }
            if (session.FirstDay != null && session.FirstDay.Active)
            { session.Story?.Notify("先完成今天的相遇，休息后可以继续。 "); return; }
            if (Period >= TimePeriod.Night) { session.Story?.Notify("夜色已深，打开手机即可进入今晚的直播。"); return; }
            session.State.period = Math.Min(3, session.State.period + 1);
            session.State.restActionDay = Day;
            session.State.restActions = session.State.period == 3 ? 4 : session.State.period;
            Refresh();
            session.Story?.Evaluate();
            session.Story?.Notify(Period == TimePeriod.Morning ? "新的一天，海风又从窗边吹了进来。" : "不知不觉，已经是" + PeriodName(Period) + "了。" + (Period == TimePeriod.Night ? " 打开手机即可进入今晚直播。" : ""));
            session.NotifyChanged();
            session.Save();
        }
        public bool CompleteLiveSession(string sessionId)
        {
            if (!session || session.State == null || PendingNightRest || !Guid.TryParse(sessionId, out var id)) return false;
            if (session.FirstDay != null && session.FirstDay.Active && session.FirstDay.Phase != FirstDayPhase.EveningLive) return false;
            if (!(session.FirstDay?.Active ?? false) && !LiveReady) return false;
            string marker = "live_day_completed_" + id.ToString("N");
            if (session.HasFlag(marker) || session.State.day == int.MaxValue) return false;
            // Record the completed broadcast, but remain on this night until the player sleeps.
            session.SetFlag(marker);
            session.SetFlag("night_rest_pending_"+Day+"_"+id.ToString("N"));
            if (session.State.firstDay?.phase == FirstDayPhase.EveningLive) session.State.firstDay.phase = FirstDayPhase.Complete;
            session.State.period = (int)TimePeriod.Night;
            Refresh(); session.NotifyChanged(); session.Save();
            return true;
        }
        public bool CompleteNightRest()
        {
            if (!session || !PendingNightRest || session.CurrentPlace != PlaceId.PlayerHome || Day == int.MaxValue) return false;
            // Remove the pending night and commit the new morning in the same save.
            session.State.flags.Remove(NightRestFlag);
            session.State.day++;
            session.State.period = (int)TimePeriod.Morning;
            session.State.restActionDay = session.State.day;
            session.State.restActions = 0;
            Refresh();
            session.Story?.Evaluate();
            session.Story?.Notify("休息了一夜。新的一天，海风又从窗边吹了进来。");
            session.NotifyChanged();
            session.Save();
            return true;
        }
        public void Refresh()
        {
            if (!session) return;
            session.State.weather = session.State.day % 3 == 0 ? "薄雾 · 微风" : Period == TimePeriod.Morning ? "晴 · 海风轻柔" : Period == TimePeriod.Afternoon ? "晴 · 云影缓行" : Period == TimePeriod.Evening ? "晴 · 晚风渐凉" : "晴 · 月色清朗";
            Changed?.Invoke();
        }
        public static string PeriodName(TimePeriod period) => new[] { "上午", "午后", "傍晚", "夜晚" }[(int)period];
    }
}
