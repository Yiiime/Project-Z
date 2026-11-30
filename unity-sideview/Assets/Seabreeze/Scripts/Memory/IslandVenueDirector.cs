using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace Seabreeze
{
    public sealed class IslandVenueDirector : MonoBehaviour
    {
        public sealed class VenueSpot
        {
            public string Id, Prompt, Feedback, Journal;
            public PlaceId Place;
            public float X;
            public bool IsRestSpot;
        }

        public static readonly VenueSpot[] Spots =
        {
            new VenueSpot { Id = "spot_flower_bench", Place = PlaceId.FlowerShop, X = 2.2f, Prompt = "查看今日花材台", Feedback = "工作台上整齐摆着刚修剪好的海风蓝绣球与洋甘菊，带着湿润的草木清香。", Journal = "在花店工作台前看了看今天养护的花材。" },
            new VenueSpot { Id = "spot_cafe_storage", Place = PlaceId.Cafe, X = 3.4f, Prompt = "整理咖啡馆旧储物柜", Feedback = "你在旧储物柜最里面理出了铁皮饼干盒、泛黄的出行清单与一把旧钥匙。", Journal = "帮咖啡馆整理了旧储物柜，翻出饼干盒与旧清单。" },
            new VenueSpot { Id = "spot_cafe_counter", Place = PlaceId.Cafe, X = -0.2f, Prompt = "坐下喝杯手冲咖啡 · 推进时段", Feedback = "温热的手冲咖啡香气慢慢散开。", IsRestSpot = true },
            new VenueSpot { Id = "spot_photo_backdrop", Place = PlaceId.PhotoStudio, X = -2.4f, Prompt = "查看照相馆布景与相框", Feedback = "墙上的相框留着岛民们不同季节的合影，反光伞与旧相机已经调好了角度。", Journal = "在照相馆端详了墙上的老相框与布景灯。" },
            new VenueSpot { Id = "spot_harbor_crates", Place = PlaceId.Harbor, X = -4.2f, Prompt = "整理码头物资箱", Feedback = "你把堆在栈桥边的补给箱按标记归拢整齐，还在箱底摸到一把顺手的旧扳手。", Journal = "在码头帮忙归整了散落的物资木箱。" },
            new VenueSpot { Id = "spot_harbor_mooring", Place = PlaceId.Harbor, X = -8.6f, Prompt = "清点船边绳缆与补给", Feedback = "你逐一核对了系船缆绳、淡水桶与船上常备用品的数量。", Journal = "沿着泊位清点了船边的缆绳与日常补给。" },
            new VenueSpot { Id = "spot_visitor_ledger", Place = PlaceId.VisitorCenter, X = 1.8f, Prompt = "翻看游客中心登记簿", Feedback = "值班台上摊着岛上近期的访客登记与巡查备忘，字迹工整。", Journal = "在游客中心翻看了公开的值班备忘簿。" },
            new VenueSpot { Id = "spot_research_generator", Place = PlaceId.ResearchInterior, X = 2.4f, Prompt = "检修研究所备用设备", Feedback = "你按规程紧固接线并检查了备用发电机与桌上的收音机零件，指示灯恢复平稳。", Journal = "在研究所室内协助检查了备用发电设备与待取零件。" },
            new VenueSpot { Id = "spot_research_rack", Place = PlaceId.Research, X = -2.2f, Prompt = "查看户外工具与维护手册架", Feedback = "防潮箱里放着写满批注的设备维护手册与常用校准件。", Journal = "在山顶研究所外核对了工具箱里的维护手册。" },
            new VenueSpot { Id = "spot_store_postbox", Place = PlaceId.GeneralStore, X = 1.6f, Prompt = "查看杂货铺代收信箱", Feedback = "柜台旁的木质代收箱专门替岛民暂存信件与日用包裹，你把带过来的东西妥善放好。", Journal = "去海岛杂货铺查看并投递了代收信箱。" },
            new VenueSpot { Id = "spot_cabin_maptable", Place = PlaceId.CabinInterior, X = 1.8f, Prompt = "细看木屋海岛旧地图桌", Feedback = "木桌上铺着几张手绘海岸线草图，边角用小石子压着。", Journal = "在森林小屋里细看了手绘的海岛地形草图。" },
            new VenueSpot { Id = "spot_bar_counter", Place = PlaceId.BarInterior, X = 0.2f, Prompt = "在海风酒吧吧台歇脚 · 推进时段", Feedback = "吧台边的旧唱片轻轻转着，窗外传来夜海潮声。", IsRestSpot = true },
            new VenueSpot { Id = "spot_boardwalk_bench", Place = PlaceId.Boardwalk, X = -11.2f, Prompt = "在栈道长椅吹风 · 推进时段", Feedback = "木栈道尽头的海风迎面吹来，海湾波光安静起伏。", IsRestSpot = true },
            new VenueSpot { Id = "spot_square_tree", Place = PlaceId.Square, X = 0.4f, Prompt = "在古树长椅小坐 · 推进时段", Feedback = "老榕树的枝叶在风里沙沙作响。", IsRestSpot = true },
            new VenueSpot { Id = "spot_summit_railing", Place = PlaceId.Summit, X = 1.2f, Prompt = "凭栏远眺月亮岛海岸", Feedback = "从山顶平台望下去，三条街巷、森林与东南海湾尽收眼底。", Journal = "登上山顶观景台，远眺整座月亮岛与海湾。" },
            new VenueSpot { Id = "spot_beach_tide", Place = PlaceId.Beach, X = 2.0f, Prompt = "在潮线边听浪停留", Feedback = "细浪一层层漫过东南沙滩，留下几枚干净的小海螺。", Journal = "在东南沙滩潮线边听了一会儿海浪。" }
        };

        static readonly Dictionary<string, VenueSpot> Lookup = Spots.ToDictionary(s => s.Id, StringComparer.Ordinal);
        readonly List<GameObject> spawned = new List<GameObject>();
        MemoryGameController memory;
        GameSession session;
        WorldDirector world;

        public void Initialize(MemoryGameController m, GameSession s, WorldDirector w)
        {
            memory = m;
            session = s;
            world = w;
        }

        public static bool IsVenueSpot(string id) => !string.IsNullOrEmpty(id) && Lookup.ContainsKey(id);
        public static string PromptFor(string id) => !string.IsNullOrEmpty(id) && Lookup.TryGetValue(id, out var spot) ? spot.Prompt : null;

        public void PopulateStage(WorldScene stage)
        {
            ClearSpawned();
            if (stage == null || world == null) return;
            var doors = stage.GetComponentsInChildren<Interactable>(true).Where(i => i != null && i.isDoor).ToArray();
            float limit = Mathf.Max(1.2f, stage.width / 2f - 2.0f);
            foreach (var def in Spots.Where(s => s.Place == stage.place))
            {
                if (world.Interactables.Any(i => i != null && i.id == def.Id)) continue;
                float x = Mathf.Clamp(def.X, -limit, limit);
                for (int attempt = 0; attempt < 6 && doors.Any(d => Mathf.Abs(d.transform.position.x - x) < 1.25f); attempt++)
                    x = Mathf.Clamp(x + (x >= 0 ? -1.4f : 1.4f), -limit, limit);
                var go = new GameObject("场所交互 " + def.Id);
                go.transform.SetParent(stage.transform, false);
                go.transform.position = new Vector3(x, 0f, 0f);
                var interact = go.AddComponent<Interactable>();
                interact.id = def.Id;
                interact.label = def.Prompt;
                interact.radius = 1.85f;
                interact.promptOffset = new Vector3(0f, 2.5f, 0f);
                spawned.Add(go);
                world.Interactables.Add(interact);
            }
        }

        public bool Interact(string id)
        {
            if (string.IsNullOrEmpty(id) || !Lookup.TryGetValue(id, out var spot) || session == null) return false;
            if (session.FirstDay != null && session.FirstDay.Active)
            {
                session.Story?.Notify("先和大家完成今天的初次相遇吧。");
                return true;
            }
            memory?.TaskObserver?.RecordSpotInspected(spot.Id);
            if (memory != null && world?.Player != null)
            {
                var listeners = memory.Listeners(world.Player.position, "player", "player");
                if (listeners.Any(a => a != "player"))
                {
                    memory.Append(new MemoryEvent
                    {
                        kind = "observation",
                        title = "岛上行动",
                        text = PlayerIdentity.DisplayName + "在" + GameUI.PlaceName(session.CurrentPlace) + "进行了动作：" + spot.Prompt.Split('·')[0].Trim() + "。",
                        gist = "目睹玩家在场所内查看或整理物品。",
                        verified = true,
                        observers = listeners,
                        location = session.CurrentPlace.ToString(),
                        locationId = memory.Location(null)
                    });
                }
            }
            if (spot.IsRestSpot)
            {
                session.Clock.Advance();
                return true;
            }
            if (!string.IsNullOrEmpty(spot.Journal)) session.Story?.AddJournal(spot.Journal);
            session.Story?.Notify(spot.Feedback);
            session.Save();
            return true;
        }

        public void ClearSpawned()
        {
            foreach (var go in spawned)
            {
                if (go == null) continue;
                if (world != null) world.Interactables.Remove(go.GetComponent<Interactable>());
                go.SetActive(false);
                Destroy(go);
            }
            spawned.Clear();
        }

        void OnDestroy() => ClearSpawned();
    }
}
