using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Seabreeze
{
    public sealed class EvidenceDefinition
    {
        public string Id, Title, Summary, SpotId, Hint;
        public PlaceId Place;
        public string[] RelevantActors = Array.Empty<string>();
        public bool HighImpact;
    }

    public sealed class VisibleEvidenceTarget
    {
        public string Id, Label, SpotId;
        public Vector3 WorldPosition;
        public Vector2 ViewportPoint;
        public bool IsActor;
        public bool AlreadyCollected;
        public bool HighImpact;
        public EvidenceDefinition Definition;
        public string ActorId;
    }

    public sealed class FrameCaptureEvidence
    {
        public bool IsEvidence;
        public string EvidenceId = "";
        public string EvidenceTitle = "";
        public string EvidenceSummary = "";
        public string SpotId = "";
        public string[] CapturedActorIds = Array.Empty<string>();
        public string SuggestedPhotoTitle = "";
    }

    /// <summary>
    /// Ground-truth physical evidence catalog for Moon Island (Pillar 2).
    /// Binds photographs ONLY to real objects/spots/NPCs actually visible in the player's
    /// camera frame at shutter time — never fabricating off-screen secrets.
    /// </summary>
    public static class EvidenceCatalog
    {
        public static readonly EvidenceDefinition[] Entries =
        {
            new EvidenceDefinition
            {
                Id = "ev_procurement_order",
                Title = "公司退回的采购单",
                Summary = "花店工作台一角压着一份公司批复过的采购单：下月花园养护耗材与下一季育苗用土、花盆均标为取消；本周岛外花展用花交期提前，下方新增「新主播项目首播用花（优先制作）」。",
                SpotId = "spot_flower_bench",
                Place = PlaceId.FlowerShop,
                Hint = "花材台 · 可疑采购单",
                RelevantActors = new[] { "xiaoxiaoqing", "z", "zhou_bobo" },
                HighImpact = true
            },
            new EvidenceDefinition
            {
                Id = "ev_biscuit_box_list",
                Title = "铁皮饼干盒与旧出海清单",
                Summary = "咖啡馆旧储物柜最里面收着一只旧铁皮饼干盒，里面放着拆散的旧收音机零件、一把旧钥匙，以及一张泛黄但从未兑现的双人出海清单。",
                SpotId = "spot_cafe_storage",
                Place = PlaceId.Cafe,
                Hint = "旧储物柜 · 饼干盒与清单",
                RelevantActors = new[] { "liting", "z", "zhou_bobo" },
                HighImpact = true
            },
            new EvidenceDefinition
            {
                Id = "ev_surveillance_console",
                Title = "研究所供电与监控日志台",
                Summary = "山顶研究所室内的备用电源与维护终端旁记录着全岛设备巡检与多路监控日志，部分线路标记着非常规调度时段。",
                SpotId = "spot_research_generator",
                Place = PlaceId.ResearchInterior,
                Hint = "研究所设备 · 监控与供电日志",
                RelevantActors = new[] { "axing", "zhou_bobo", "z", "liyuan" },
                HighImpact = true
            },
            new EvidenceDefinition
            {
                Id = "ev_maintenance_manual",
                Title = "阿星批注的设备维护手册",
                Summary = "山顶研究所外防潮箱里的设备维护手册上留着密密麻麻的手写批注，标注着备用电源回路与设备检修记录。",
                SpotId = "spot_research_rack",
                Place = PlaceId.Research,
                Hint = "工具架 · 批注维护手册",
                RelevantActors = new[] { "axing", "liting" },
                HighImpact = false
            },
            new EvidenceDefinition
            {
                Id = "ev_liyuan_island_map",
                Title = "森林小屋手绘旧海岛草图",
                Summary = "森林木屋桌上用小石子压着几张反复勾画的旧海岛海岸线草图，边角标注着如今地图上已经删去或未公开的小路与测绘记号。",
                SpotId = "spot_cabin_maptable",
                Place = PlaceId.CabinInterior,
                Hint = "旧地图桌 · 手绘海岛草图",
                RelevantActors = new[] { "liyuan", "z", "zhou_bobo" },
                HighImpact = true
            },
            new EvidenceDefinition
            {
                Id = "ev_visitor_ledger",
                Title = "游客中心值班备忘簿",
                Summary = "游客中心值班台摊开的巡查备忘簿上记着近期岛上访客登记与夜巡记录，字迹工整，角落夹着零星巡逻随记。",
                SpotId = "spot_visitor_ledger",
                Place = PlaceId.VisitorCenter,
                Hint = "值班台 · 巡查备忘簿",
                RelevantActors = new[] { "zhengyi", "zhou_bobo", "liyuan" },
                HighImpact = false
            },
            new EvidenceDefinition
            {
                Id = "ev_photo_wall_frames",
                Title = "照相馆历季老合影墙",
                Summary = "照相馆墙上按季节整齐排布着 Z 与岛民不同时期的照片，装框细致得像一份长期归档记录。",
                SpotId = "spot_photo_backdrop",
                Place = PlaceId.PhotoStudio,
                Hint = "照相馆墙面 · 历季归档相框",
                RelevantActors = new[] { "zhou_bobo", "z", "liyuan" },
                HighImpact = false
            },
            new EvidenceDefinition
            {
                Id = "ev_harbor_manifest",
                Title = "码头补给箱与船务记录",
                Summary = "码头栈桥旁堆着贴有编号标记的补给木箱与清点过的缆绳、淡水桶，记录着离岛与靠岸船只的常规物资配额。",
                SpotId = "spot_harbor_crates",
                Place = PlaceId.Harbor,
                Hint = "码头物资 · 船务补给箱",
                RelevantActors = new[] { "linxu", "axing", "z" },
                HighImpact = false
            },
            new EvidenceDefinition
            {
                Id = "ev_harbor_mooring",
                Title = "泊位缆绳与淡水补给状态",
                Summary = "码头泊位边的船只缆绳、淡水桶与常备用品摆放整齐，看得出船长一直维持着随时可检船出航的状态。",
                SpotId = "spot_harbor_mooring",
                Place = PlaceId.Harbor,
                Hint = "码头泊位 · 船况与补给",
                RelevantActors = new[] { "linxu", "z" },
                HighImpact = false
            },
            new EvidenceDefinition
            {
                Id = "ev_postbox_parcel",
                Title = "杂货铺岛外代收信箱",
                Summary = "海岛杂货铺柜台旁的木质代收箱里留着寄往岛外的包裹与花材周转单据痕迹。",
                SpotId = "spot_store_postbox",
                Place = PlaceId.GeneralStore,
                Hint = "代收信箱 · 岛外流转单据",
                RelevantActors = new[] { "xiaoxiaoqing", "zhou_bobo" },
                HighImpact = false
            }
        };

        static readonly Dictionary<string, EvidenceDefinition> ById = Entries.ToDictionary(e => e.Id, StringComparer.Ordinal);
        static readonly Dictionary<string, EvidenceDefinition> BySpot = Entries.ToDictionary(e => e.SpotId, StringComparer.Ordinal);

        public static EvidenceDefinition FindById(string id) => !string.IsNullOrEmpty(id) && ById.TryGetValue(id, out var def) ? def : null;
        public static EvidenceDefinition FindBySpot(string spotId) => !string.IsNullOrEmpty(spotId) && BySpot.TryGetValue(spotId, out var def) ? def : null;

        public static bool HasCollected(PhoneSaveState phone, string evidenceId)
        {
            if (phone?.photos == null || string.IsNullOrEmpty(evidenceId)) return false;
            return phone.photos.Any(p => p != null && p.isEvidence && p.evidenceId == evidenceId);
        }

        public static List<VisibleEvidenceTarget> ScanVisibleTargets(GameSession session, WorldDirector world)
        {
            var result = new List<VisibleEvidenceTarget>();
            var cam = Camera.main;
            if (session == null || world == null || world.Stage == null || cam == null) return result;
            var phone = session.State?.phone;
            var playerPos = world.Player != null ? world.Player.position : Vector3.zero;

            // 1. Scan real physical venue spots currently inside the camera viewport
            foreach (var interact in world.Interactables)
            {
                if (interact == null || !interact.gameObject.activeInHierarchy || interact.isDoor || interact.npc) continue;
                var def = FindBySpot(interact.id);
                if (def == null) continue;
                var worldPos = interact.transform.position + Vector3.up * 1.35f;
                var vp = cam.WorldToViewportPoint(worldPos);
                if (vp.z <= 0f || vp.x < 0.06f || vp.x > 0.94f || vp.y < 0.06f || vp.y > 0.94f) continue;
                float dist = Vector2.Distance(playerPos, interact.transform.position);
                if (dist > 7.5f) continue;

                result.Add(new VisibleEvidenceTarget
                {
                    Id = def.Id,
                    SpotId = def.SpotId,
                    Label = def.Hint,
                    WorldPosition = worldPos,
                    ViewportPoint = new Vector2(vp.x, vp.y),
                    IsActor = false,
                    AlreadyCollected = HasCollected(phone, def.Id),
                    HighImpact = def.HighImpact,
                    Definition = def
                });
            }

            // 2. Scan real NPCs currently inside the camera viewport (with line-of-sight)
            var spawner = session.Memory?.Spawner;
            if (spawner != null)
            {
                foreach (var npc in spawner.Actors)
                {
                    if (npc == null || !npc.IsPresent || !npc.gameObject.activeInHierarchy) continue;
                    var worldPos = npc.transform.position + Vector3.up * 1.45f;
                    var vp = cam.WorldToViewportPoint(worldPos);
                    if (vp.z <= 0f || vp.x < 0.05f || vp.x > 0.95f || vp.y < 0.05f || vp.y > 0.95f) continue;
                    float dist = Vector2.Distance(playerPos, npc.transform.position);
                    if (dist > 11f) continue;
                    if (!MemoryGameController.CanHear(playerPos, npc.transform.position)) continue;

                    result.Add(new VisibleEvidenceTarget
                    {
                        Id = "actor_" + npc.npcId,
                        ActorId = npc.npcId,
                        Label = SevenCharacterCatalog.Name(npc.npcId),
                        WorldPosition = worldPos,
                        ViewportPoint = new Vector2(vp.x, vp.y),
                        IsActor = true,
                        AlreadyCollected = false,
                        HighImpact = false
                    });
                }
            }

            return result;
        }

        public static FrameCaptureEvidence EvaluateShutter(GameSession session, WorldDirector world)
        {
            var output = new FrameCaptureEvidence();
            if (session == null || world == null || world.Stage == null) return output;

            var place = session.CurrentPlace;
            string placeName = GameUI.PlaceName(place);
            var targets = ScanVisibleTargets(session, world);
            var visibleActors = targets.Where(t => t.IsActor && !string.IsNullOrEmpty(t.ActorId))
                .Select(t => t.ActorId).Distinct(StringComparer.Ordinal).ToArray();
            output.CapturedActorIds = visibleActors;

            // Choose the closest spot to frame center (and player) if any physical clue spot is visible
            var spotTarget = targets
                .Where(t => !t.IsActor && t.Definition != null)
                .OrderByDescending(t => t.HighImpact)
                .ThenBy(t => Vector2.Distance(t.ViewportPoint, new Vector2(0.5f, 0.5f)))
                .FirstOrDefault();

            if (spotTarget != null)
            {
                var def = spotTarget.Definition;
                output.IsEvidence = true;
                output.EvidenceId = def.Id;
                output.EvidenceTitle = def.Title;
                output.EvidenceSummary = def.Summary;
                output.SpotId = def.SpotId;
                output.SuggestedPhotoTitle = "★ " + def.Title;
                return output;
            }

            // Dynamic real-scene capture: two or more islanders photographed together in the same room/scene
            if (visibleActors.Length >= 2)
            {
                string names = string.Join("与", visibleActors.Take(3).Select(SevenCharacterCatalog.Name));
                output.IsEvidence = true;
                output.EvidenceId = "ev_meeting_" + place.ToString().ToLowerInvariant() + "_" + string.Join("_", visibleActors.OrderBy(a => a, StringComparer.Ordinal));
                output.EvidenceTitle = names + "在" + placeName + "同框";
                output.EvidenceSummary = $"第 {session.State.day} 天{GameClock.PeriodName(session.Clock.Period)}，在{placeName}实际拍到{names}正在同一处碰面交流。";
                output.SuggestedPhotoTitle = "★ " + output.EvidenceTitle;
                return output;
            }

            // Special real-scene capture: Liyuan photographed outdoors near forest/garden/flower areas
            if (visibleActors.Contains("liyuan") && (place == PlaceId.Street || place == PlaceId.ForestCabin || place == PlaceId.Forest || place == PlaceId.Summit))
            {
                output.IsEvidence = true;
                output.EvidenceId = "ev_liyuan_outdoors_" + place.ToString().ToLowerInvariant();
                output.EvidenceTitle = "梨园在" + placeName + "现身";
                output.EvidenceSummary = $"第 {session.State.day} 天{GameClock.PeriodName(session.Clock.Period)}，在{placeName}实际拍到平日深居简出的梨园出现在户外。";
                output.SuggestedPhotoTitle = "★ " + output.EvidenceTitle;
                return output;
            }

            // Single visible actor portrait photo
            if (visibleActors.Length == 1)
            {
                string who = SevenCharacterCatalog.Name(visibleActors[0]);
                output.SuggestedPhotoTitle = placeName + " · " + who;
                output.EvidenceSummary = $"在{placeName}拍下了{who}当时的画面。";
                return output;
            }

            output.SuggestedPhotoTitle = placeName + " · 留住这一刻";
            output.EvidenceSummary = $"在{placeName}拍下的实景照片。";
            return output;
        }
    }
}
