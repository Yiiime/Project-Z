using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Seabreeze
{
    public sealed class DailyLifeCoordinator : MonoBehaviour
    {
        MemoryGameController memory;
        GameSession session;
        WorldDirector world;
        string lastPulsedKey = "";
        string cachedCheckpoint = "";
        JObject cachedDaily;
        bool pulsing;
        float nextPoll;
        SaveData trackedState;
        readonly HashSet<string> notifiedOutreachIds = new HashSet<string>();
        readonly HashSet<string> consumedLocalApproaches = new HashSet<string>();

        public void Initialize(MemoryGameController m, GameSession s, WorldDirector w)
        {
            memory = m;
            session = s;
            world = w;
            ResetTimeline();
        }

        public void ResetTimeline()
        {
            lastPulsedKey = "";
            cachedCheckpoint = "";
            cachedDaily = null;
            pulsing = false;
            nextPoll = Time.unscaledTime + 1.5f;
            trackedState = session?.State;
            notifiedOutreachIds.Clear();
            consumedLocalApproaches.Clear();
            SeedExistingReadState();
        }

        void SeedExistingReadState()
        {
            var daily = CurrentDaily();
            if (daily?["outreach"] is JArray existing)
            {
                foreach (var item in existing.OfType<JObject>())
                {
                    string id = (string)item["id"];
                    if (!string.IsNullOrEmpty(id)) notifiedOutreachIds.Add(id);
                }
            }
        }

        JObject CurrentDaily()
        {
            string text = session?.State?.memory?.checkpoint ?? "";
            if (text != cachedCheckpoint)
            {
                cachedCheckpoint = text;
                cachedDaily = null;
                if (!string.IsNullOrEmpty(text))
                {
                    try
                    {
                        var cp = JObject.Parse(text);
                        cachedDaily = (cp["daily"] as JObject) ?? ((cp["world"] as JObject)?["daily"] as JObject);
                    }
                    catch { cachedDaily = null; }
                }
            }
            return cachedDaily;
        }

        public string[] GatherMetActors()
        {
            if (session?.State == null) return Array.Empty<string>();
            var set = new HashSet<string>(StringComparer.Ordinal);
            if (session.State.phone?.metPeople != null)
                foreach (var p in session.State.phone.metPeople)
                    if (!string.IsNullOrEmpty(p?.actorId)) set.Add(p.actorId);
            if (session.State.firstDay?.greeted != null)
                foreach (var id in session.State.firstDay.greeted)
                    if (!string.IsNullOrEmpty(id)) set.Add(id);
            if (session.State.firstDay != null && session.State.firstDay.phase >= FirstDayPhase.WalkToSquare)
                set.Add("z");
            return set.ToArray();
        }

        void Update()
        {
            if (session == null || !session.IsReady || session.IsAtTitle || session.State == null || memory?.Client == null) return;
            if (trackedState != session.State) ResetTimeline();
            ObserveIncomingOutreach();
            if (Time.unscaledTime < nextPoll) return;
            nextPoll = Time.unscaledTime + 2f;
            if (pulsing || (session.FirstDay?.Active ?? false)) return;
            if (session.State.day < 2 && session.State.firstDay == null) return;
            if (!memory.Client.CanGenerate || memory.PlayerChatOpen || (world != null && world.IsTransitioning)) return;

            string targetKey = session.State.day + ":" + session.State.period;
            var daily = CurrentDaily();
            if (lastPulsedKey == targetKey || (string)daily?["pulsedKey"] == targetKey)
            {
                lastPulsedKey = targetKey;
                return;
            }

            pulsing = true;
            var owner = session.State;
            var request = memory.Client.RequestBase();
            request.metActors = GatherMetActors();
            memory.Client.PostDaily("/api/game/daily/pulse", request, reply =>
            {
                pulsing = false;
                if (session.State != owner) return;
                lastPulsedKey = targetKey;
                cachedCheckpoint = "";
                ObserveIncomingOutreach();
                var refreshedDaily = CurrentDaily();
                if (refreshedDaily?["overrides"] is JObject overrides && overrides.Properties().Any() &&
                    !memory.PlayerChatOpen && world?.Stage != null && !world.IsTransitioning)
                {
                    memory.Spawner?.Reload();
                    memory.Spawner?.PrepareStage(world.Stage);
                }
                session.NotifyChanged();
            }, _ =>
            {
                pulsing = false;
                nextPoll = Time.unscaledTime + 8f;
            });
        }

        public void SyncAfterExternalPulse()
        {
            if (session?.State == null) return;
            lastPulsedKey = session.State.day + ":" + session.State.period;
            cachedCheckpoint = "";
            ObserveIncomingOutreach();
            var refreshedDaily = CurrentDaily();
            if (refreshedDaily?["overrides"] is JObject overrides && overrides.Properties().Any() &&
                !(memory?.PlayerChatOpen ?? false) && world?.Stage != null && !world.IsTransitioning)
            {
                memory?.Spawner?.Reload();
                memory?.Spawner?.PrepareStage(world.Stage);
            }
            session.NotifyChanged();
        }

        void ObserveIncomingOutreach()
        {
            var daily = CurrentDaily();
            if (!(daily?["outreach"] is JArray outreach) || session?.State?.phone == null) return;
            bool anyNew = false;
            string latestSender = null;
            foreach (var item in outreach.OfType<JObject>())
            {
                string id = (string)item["id"];
                string actorId = (string)item["actorId"];
                if (string.IsNullOrEmpty(id) || notifiedOutreachIds.Contains(id)) continue;
                notifiedOutreachIds.Add(id);
                if (!session.State.phone.readMessageIds.Contains(id))
                {
                    anyNew = true;
                    latestSender = actorId;
                }
            }
            if (anyNew)
            {
                session.Story?.Notify("收到来自" + SevenCharacterCatalog.Name(latestSender) + "的手机消息 · 按 Tab 查看");
                session.NotifyChanged();
            }
        }

        public bool TryGetPendingApproach(string actorId, out string approachId, out string openingLine)
        {
            approachId = null;
            openingLine = null;
            if (string.IsNullOrEmpty(actorId) || session?.State == null || (session.FirstDay?.Active ?? false)) return false;
            var entry = CurrentDaily()?["approaches"]?[actorId] as JObject;
            if (entry == null) return false;
            string id = (string)entry["id"];
            string text = (string)entry["text"];
            int day = (int?)entry["day"] ?? 0;
            int period = (int?)entry["period"] ?? -1;
            bool consumed = (bool?)entry["consumed"] ?? false;
            if (consumed || string.IsNullOrWhiteSpace(id) || string.IsNullOrWhiteSpace(text) ||
                day != session.State.day || period != session.State.period || consumedLocalApproaches.Contains(id))
                return false;
            approachId = id;
            openingLine = text;
            return true;
        }

        public void ConsumeApproach(string actorId, string approachId)
        {
            if (string.IsNullOrEmpty(actorId) || string.IsNullOrEmpty(approachId)) return;
            consumedLocalApproaches.Add(approachId);
            if (memory?.Client == null) return;
            var request = memory.Client.RequestBase();
            request.actorId = actorId;
            memory.Client.PostDaily("/api/game/daily/approach-consumed", request, _ => { cachedCheckpoint = ""; }, null, 8);
        }
    }
}
