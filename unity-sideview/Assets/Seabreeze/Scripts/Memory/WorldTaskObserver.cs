using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Seabreeze
{
    public sealed class WorldTaskObserver : MonoBehaviour
    {
        MemoryGameController memory;
        GameSession session;
        WorldDirector world;
        readonly Dictionary<string, string> completedTalks = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly HashSet<string> inspectedSpots = new HashSet<string>(StringComparer.Ordinal);
        readonly HashSet<string> visitedPlaces = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, HashSet<string>> taskBaselinePhotos = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        readonly HashSet<string> pendingReceipts = new HashSet<string>(StringComparer.Ordinal);
        readonly Dictionary<string, JObject> staticCatalog = new Dictionary<string, JObject>(StringComparer.Ordinal);
        bool catalogLoaded, submitting;
        float nextCheck;
        int generation;
        PlaceId lastStagePlace = (PlaceId)(-1);

        public void Initialize(MemoryGameController m, GameSession s, WorldDirector w)
        {
            memory = m;
            session = s;
            world = w;
            ResetTimeline();
        }

        public void ResetTimeline()
        {
            generation++;
            submitting = false;
            completedTalks.Clear();
            inspectedSpots.Clear();
            visitedPlaces.Clear();
            taskBaselinePhotos.Clear();
            pendingReceipts.Clear();
            lastStagePlace = (PlaceId)(-1);
            nextCheck = Time.unscaledTime + 1f;
        }

        public void RecordTalkCompleted(string actorId, string evidenceId)
        {
            if (string.IsNullOrEmpty(actorId)) return;
            completedTalks[actorId] = string.IsNullOrEmpty(evidenceId) ? ("talk_" + Guid.NewGuid().ToString("N")) : evidenceId;
            nextCheck = 0f;
        }

        public void RecordSpotInspected(string spotId)
        {
            if (string.IsNullOrEmpty(spotId)) return;
            inspectedSpots.Add(spotId);
            nextCheck = 0f;
        }

        void EnsureCatalog()
        {
            if (catalogLoaded) return;
            catalogLoaded = true;
            var asset = Resources.Load<TextAsset>("Memory/task-catalog");
            if (asset == null) return;
            try
            {
                foreach (var item in (JObject.Parse(asset.text)["tasks"] as JArray ?? new JArray()).OfType<JObject>())
                {
                    string id = (string)item["id"];
                    if (!string.IsNullOrEmpty(id)) staticCatalog[id] = item;
                }
            }
            catch { }
        }

        void Update()
        {
            if (session == null || !session.IsReady || session.IsAtTitle || session.State == null || memory?.Client == null) return;
            if (world?.Stage != null && !world.IsTransitioning && world.Stage.place != lastStagePlace)
            {
                lastStagePlace = world.Stage.place;
                visitedPlaces.Add(lastStagePlace.ToString());
                nextCheck = 0f;
            }
            if (session.FirstDay?.Active ?? false) return;
            if (submitting || Time.unscaledTime < nextCheck || !memory.Client.CanGenerate) return;
            nextCheck = Time.unscaledTime + .75f;
            EvaluateTasks();
        }

        void EvaluateTasks()
        {
            string cpText = session.State.memory?.checkpoint;
            if (string.IsNullOrEmpty(cpText)) return;
            JObject cp;
            try { cp = JObject.Parse(cpText); } catch { return; }
            EnsureCatalog();

            var defs = new Dictionary<string, JObject>(staticCatalog, StringComparer.Ordinal);
            foreach (var dyn in (cp["tasks"]?["definitions"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string dynId = (string)dyn["id"];
                if (!string.IsNullOrEmpty(dynId)) defs[dynId] = dyn;
            }

            var stateRows = (cp["tasks"]?["state"] as JArray ?? new JArray()).OfType<JObject>().ToArray();
            var collabRows = (cp["tasks"]?["collaboration"] as JArray ?? new JArray()).OfType<JObject>().ToArray();

            foreach (var row in stateRows)
            {
                string taskId = (string)row["task"];
                string status = (string)row["status"];
                if (string.IsNullOrEmpty(taskId) || taskId.StartsWith("welcome_", StringComparison.Ordinal)) continue;
                if (!defs.TryGetValue(taskId, out var def)) continue;

                if (status == "completed")
                {
                    string settledFlag = "task_settled_" + taskId;
                    if (!session.HasFlag(settledFlag) && taskBaselinePhotos.ContainsKey(taskId))
                    {
                        session.SetFlag(settledFlag);
                        string ownerId = (string)def["owner"] ?? "z";
                        string title = (string)def["title"] ?? taskId;
                        memory.PublishStoryEvent("daily_task_complete_" + taskId,
                            PlayerIdentity.DisplayName + "实际完成了" + SevenCharacterCatalog.Name(ownerId) + "的委托「" + title + "」。",
                            new[] { ownerId, "player" }, true);
                        session.Clock.AdvanceForActivity("完成了委托「" + title + "」");
                    }
                    continue;
                }

                if (status != "active") continue;
                if (!taskBaselinePhotos.ContainsKey(taskId))
                {
                    taskBaselinePhotos[taskId] = new HashSet<string>(
                        session.State.phone?.photos?.Select(p => p.id) ?? Enumerable.Empty<string>(),
                        StringComparer.Ordinal);
                    if ((bool?)def["dynamic"] == true)
                    {
                        completedTalks.Clear();
                        inspectedSpots.Clear();
                        visitedPlaces.Clear();
                        if (world?.Stage != null && !world.IsTransitioning) visitedPlaces.Add(world.Stage.place.ToString());
                    }
                }

                JObject progress;
                try
                {
                    progress = row["progress"] is JObject obj ? obj : JObject.Parse((string)row["progress"] ?? "{}");
                }
                catch { continue; }

                bool isDynamic = (bool?)def["dynamic"] == true;
                if (isDynamic)
                {
                    if (TrySubmitDynamicStep(taskId, def, progress)) return;
                }
                else
                {
                    if (TrySubmitStaticStep(cp, taskId, def, progress, collabRows)) return;
                }
            }
        }

        static bool StepSucceeded(JObject progress, string stepId) =>
            !string.IsNullOrEmpty(stepId) && (bool?)progress?[stepId]?["succeeded"] == true;

        bool TrySubmitDynamicStep(string taskId, JObject def, JObject progress)
        {
            var baseline = taskBaselinePhotos[taskId];
            foreach (var step in (def["steps"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string stepId = (string)step["id"];
                if (StepSucceeded(progress, stepId)) continue;
                var deps = step["depends_on"] as JArray ?? new JArray();
                if (deps.Any(d => !StepSucceeded(progress, (string)d))) break;

                string action = (string)step["action"];
                string target = (string)step["target"];
                string evidence = null;
                if (action == "talk_to") completedTalks.TryGetValue(target ?? "", out evidence);
                else if (action == "inspect_spot" && inspectedSpots.Contains(target ?? "")) evidence = "spot_" + target;
                else if (action == "visit_place" && visitedPlaces.Contains(target ?? "")) evidence = "visit_" + target;
                else if (action == "take_photo")
                    evidence = session.State.phone?.photos?.FirstOrDefault(p => p.place == target && !baseline.Contains(p.id))?.id;

                if (!string.IsNullOrEmpty(evidence) && !pendingReceipts.Contains(taskId + ":" + stepId))
                {
                    var details = new JObject { ["action"] = action, ["target"] = target, ["evidence_id"] = evidence };
                    SubmitReceipt(taskId, stepId, "player", details);
                    return true;
                }
                break;
            }
            return false;
        }

        bool TrySubmitStaticStep(JObject cp, string taskId, JObject def, JObject progress, JObject[] collabRows)
        {
            if (taskId == "two_friends_photo")
                return TrySubmitTwoFriendsPhoto(cp, progress, collabRows);

            foreach (var step in (def["steps"] as JArray ?? new JArray()).OfType<JObject>())
            {
                string stepId = (string)step["id"];
                if (StepSucceeded(progress, stepId) || pendingReceipts.Contains(taskId + ":" + stepId)) continue;
                var deps = step["depends_on"] as JArray ?? new JArray();
                if (deps.Any(d => !StepSucceeded(progress, (string)d))) continue;

                bool matched =
                    (taskId == "generator" && stepId == "repair" && inspectedSpots.Contains("spot_research_generator")) ||
                    (taskId == "tools" && stepId == "wrench" && inspectedSpots.Contains("spot_harbor_crates")) ||
                    (taskId == "tools" && stepId == "manual" && inspectedSpots.Contains("spot_research_rack")) ||
                    (taskId == "letter" && stepId == "deliver" && inspectedSpots.Contains("spot_store_postbox")) ||
                    (taskId == "dock_sort" && stepId == "sort" && inspectedSpots.Contains("spot_harbor_crates")) ||
                    (taskId == "dock_sort" && stepId == "count" && inspectedSpots.Contains("spot_harbor_mooring")) ||
                    (taskId == "bar_box" && stepId == "storage" && inspectedSpots.Contains("spot_cafe_storage")) ||
                    (taskId == "bar_box" && stepId == "parts" && inspectedSpots.Contains("spot_research_generator")) ||
                    (taskId == "bar_box" && stepId == "key" && completedTalks.ContainsKey("linxu"));

                if (matched)
                {
                    SubmitReceipt(taskId, stepId, "player", new JObject());
                    return true;
                }
            }
            return false;
        }

        bool TrySubmitTwoFriendsPhoto(JObject cp, JObject progress, JObject[] collabRows)
        {
            const string taskId = "two_friends_photo";
            var rows = collabRows.Where(r => (string)r["task"] == taskId)
                .Select(r => new { actor = (string)r["actor"], status = (string)r["status"], decision = ParseJson((string)r["decision"]) })
                .Where(r => !string.IsNullOrEmpty(r.actor) && r.actor != "z" && r.actor != "zhou_bobo")
                .ToArray();

            var willing = rows.Where(r => r.status == "willing" &&
                    (r.decision?["step_ids"] as JArray ?? new JArray()).Any(s => (string)s == "consent"))
                .Select(r => r.actor).Distinct().Take(2).ToArray();
            var invited = (willing.Length == 2 ? willing : rows.Select(r => r.actor).Distinct().Take(2).ToArray());

            if (!StepSucceeded(progress, "invite") && invited.Length == 2 && !pendingReceipts.Contains(taskId + ":invite"))
            {
                SubmitReceipt(taskId, "invite", "player", new JObject { ["participants"] = new JArray(invited) });
                return true;
            }
            if (StepSucceeded(progress, "invite") && !StepSucceeded(progress, "consent") && willing.Length == 2 && !pendingReceipts.Contains(taskId + ":consent"))
            {
                SubmitReceipt(taskId, "consent", "player", new JObject
                {
                    ["participants"] = new JArray(willing),
                    ["voluntary_consents"] = new JArray(willing)
                });
                return true;
            }
            if (StepSucceeded(progress, "consent"))
            {
                var peers = (progress["consent"]?["details"]?["participants"] as JArray)?.Select(x => (string)x).ToArray() ?? willing;
                if (peers.Length == 2)
                {
                    bool bothAtStudio = peers.All(id => ActorAtPhotoStudio(cp, id));
                    if (!StepSucceeded(progress, "arrive") && bothAtStudio && !pendingReceipts.Contains(taskId + ":arrive"))
                    {
                        SubmitReceipt(taskId, "arrive", "player", new JObject { ["participants"] = new JArray(peers) });
                        return true;
                    }
                    var baseline = taskBaselinePhotos[taskId];
                    bool hasStudioPhoto = session.State.phone?.photos?.Any(p => p.place == "PhotoStudio" && !baseline.Contains(p.id)) == true;
                    if (StepSucceeded(progress, "arrive") && !StepSucceeded(progress, "photo") && bothAtStudio &&
                        ActorAtPhotoStudio(cp, "zhou_bobo") && hasStudioPhoto && !pendingReceipts.Contains(taskId + ":photo"))
                    {
                        SubmitReceipt(taskId, "photo", "zhou_bobo", new JObject { ["participants"] = new JArray(peers) });
                        return true;
                    }
                }
            }
            return false;
        }

        bool ActorAtPhotoStudio(JObject cp, string actorId)
        {
            if (session.CurrentPlace == PlaceId.PhotoStudio && memory.Spawner?.Find(actorId) != null) return true;
            return (string)cp["world"]?["actors"]?[actorId]?["scene"] == "photo_studio";
        }

        static JObject ParseJson(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return null;
            try { return JObject.Parse(raw); } catch { return null; }
        }

        void SubmitReceipt(string taskId, string stepId, string performer, JObject details)
        {
            string key = taskId + ":" + stepId;
            pendingReceipts.Add(key);
            submitting = true;
            var owner = session.State;
            int stamp = generation;
            var request = memory.Client.RequestBase();
            request.taskId = taskId;
            request.stepId = stepId;
            request.succeeded = true;
            request.performerId = performer;
            request.receiptId = "daily_receipt_" + taskId + "_" + stepId;
            foreach (var prop in details.Properties()) request.details[prop.Name] = prop.Value;
            memory.Client.PostDaily("/api/game/task/receipt", request, _ =>
            {
                if (owner != session.State || stamp != generation) return;
                submitting = false;
                nextCheck = 0f;
                session.NotifyChanged();
            }, error =>
            {
                if (owner != session.State || stamp != generation) return;
                submitting = false;
                pendingReceipts.Remove(key);
                nextCheck = Time.unscaledTime + 3f;
            });
        }
    }
}
