using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static FlagConditionSet CaptainPassage(int index) =>
            new(FlagConditionMode.Any,
                new FlagCondition(FlagConditionScope.MapLocal, "expedition.enemy.defeated." + k_CaptainId),
                new FlagCondition(FlagConditionScope.Global, $"long-expedition.{index:00}.second"));

        private static string CaptainObjective(int index)
        {
            const string hint = "隊長を倒すか、後半のレバーで出口を開く";
            if (index <= LongExpeditionRoute.ChapterLength) { return hint; }
            return hint + (HasPowderReserve(index + 1) ? "　二つで日誌と火薬" : "　二つで日誌とMP薬");
        }

        // 元の遭遇ごとのID、編成、隊列内の間隔を残し、新しい経路のどこで戦うかだけを変える。
        private static Vector3 PatrolOffset(int index, int group)
        {
            LongExpeditionRoute r = LongExpeditionRoute.Get(index);
            const int step = LongExpeditionRoute.Step;
            return (index % 4, group) switch
            {
                (1, 3) => new Vector3((r.ProvisionBank - r.B) * step, 0, (4 - LongExpeditionRoute.Bend(index)) * step),
                (2, 5) => new Vector3((r.Second - r.C) * step, 0, -9),
                (3, 3) => new Vector3(-r.B * step, 0, 114 - LongExpeditionRoute.Bend(index) * step),
                (3, 5) => new Vector3(-r.C * step, 0, 14),
                (0, 5) => new Vector3((r.Cache - r.C) * step, 0, -6),
                _ => Vector3.zero
            };
        }

        private static GameObject Sign(Object[] kit, string name, Vector3 position, string surface = "Waymark")
        {
            GameObject root = new(name);
            root.transform.position = position;
            root.AddComponent<MeshFilter>().sharedMesh = kit.OfType<Mesh>().Single(mesh => mesh.name == name);
            root.AddComponent<MeshRenderer>().sharedMaterial = kit.OfType<Material>().Single(mat => mat.name == surface);
            return root;
        }

        private static void Supports(GameObject frame, float x, float height)
        {
            for (int side = -1; side <= 1; side += 2)
            {
                BoxCollider post = frame.AddComponent<BoxCollider>();
                post.center = new Vector3(side * x, height * .5f, 0);
                post.size = new Vector3(1.75f, height, 1.75f);
            }
            frame.layer = 6;
        }

        private static void CampEntrance(Scene scene)
        {
            Set(Find<ExpeditionHud3D>(scene), "landmarks.Array.data[0].hint", "暁鐘遠征　鐘の下を抜けて北へ　金は仕掛け、赤は補給");
            Set(Find<ExpeditionWorldMap3D>(scene), "optionalMinimap", true);
            Object[] kit = AssetDatabase.LoadAllAssetsAtPath(k_Galleries);
            GameObject market = Sign(kit, "Market tents", Vector3.zero, "Galleries");
            market.layer = 6;
            for (int side = -1; side <= 1; side += 2)
            {
                BoxCollider stock = market.AddComponent<BoxCollider>();
                stock.center = new Vector3(6.92f * side, .6f, -9.85f);
                stock.size = new Vector3(2.88f, 1.2f, .95f);
            }
            Supports(Sign(kit, "Dawn arch", Vector3.back * 1.48f), 5.62f, 4.5f);
        }

        private static void RaiseSignal(GameObject station)
        {
            Transform marker = station.transform.Find("Handle/Signal");
            marker.localPosition = Vector3.up * 3.75f;
            marker.localScale = Vector3.one * .58f;
            PrefabUtility.RecordPrefabInstancePropertyModifications(marker);
        }

        private static void PassageLandmarks(int index, LongExpeditionRoute route, float z)
        {
            Object[] kit = AssetDatabase.LoadAllAssetsAtPath(k_Galleries);
            Vector3 At(float x, float depth) => new(x, 0, z + depth);
            const int step = LongExpeditionRoute.Step;
            string flag = $"long-expedition.{index:00}";
            void Passage(bool first, Vector3 at)
            {
                GameObject frame = Sign(kit, first ? "Single arch" : "Twin arch", at);
                Supports(frame, 8.1f, 6);
                GameObject gate = Sign(kit, "Relay grille", at);
                gate.name = first ? "Sluice" : "Drawgate";
                gate.layer = 6;
                BoxCollider bars = gate.AddComponent<BoxCollider>();
                bars.center = Vector3.up * 3;
                bars.size = new Vector3(20, 6, .8f);
                string key = flag + (first ? ".first" : ".second");
                EventState("Passage", at, new FlagConditionSet(FlagConditionMode.All,
                    new FlagCondition(FlagConditionScope.Global, key)), 7, "柵の南にあるレバーで開く", "", gate);
            }
            Passage(true, At(route.First * step, 4.5f * step));
            Passage(false, At(route.Second * step, 11.5f * step));
            Vector3 summit = At(route.Second * step, 254);
            GameObject walk = Sign(kit, "High walk", summit);
            walk.layer = 6;
            walk.AddComponent<MeshCollider>().sharedMesh = walk.GetComponent<MeshFilter>().sharedMesh;
            Sign(kit, "Walk trim", summit);
            Supports(Sign(kit, "Summit bell", At(0, 346)), 6.8f, 7.7f);

            int turn = route.Second > 0 ? -1 : 1;
            Vector3 beacon = At(route.Second * step + 6 * turn, 306);
            GameObject tower = Sign(kit, "Road light", beacon);
            tower.layer = 6;
            BoxCollider pier = tower.AddComponent<BoxCollider>();
            pier.center = Vector3.up * 3;
            pier.size = new Vector3(1.84f, 6, 1.84f);

            void Cover(float x, float depth)
            {
                GameObject ruin = Sign(kit, "Broken parapet", At(x, depth));
                ruin.layer = 6;
                BoxCollider stone = ruin.AddComponent<BoxCollider>();
                stone.center = Vector3.up;
                stone.size = new Vector3(5.06f, 2, 1.4f);
            }
            // 交差点を塞がず、分岐で選んだ隊列に対して身を隠す位置を変える。
            switch (index % 4)
            {
                case 1:
                    Cover(route.ProvisionBank * step + 4, 68);
                    Cover(route.A * step - 4, 51);
                    break;
                case 2:
                    Cover(route.Second * step - 4, 158);
                    Cover(route.Second * step + 4, 184);
                    break;
                case 3:
                    Cover(4, 105);
                    Cover(-4, 177);
                    Cover(4, 205);
                    break;
                default:
                    Cover(route.Cache * step + 4, 160);
                    Cover(-4, 328);
                    break;
            }
            // 入口の行き止まりを地区ごとの方角の基準にする。中央を直進できる所は脇に寄せる。
            int chapter = (index - 1) / LongExpeditionRoute.ChapterLength;
            Vector3 at = At(route.A == 0 ? 5.5f : 0, 47);
            GameObject landmark = chapter switch
            {
                0 => Sign(kit, "Intake wheel", at + Vector3.up * 3.6f, "Turning wheel"),
                1 => Sign(kit, "Tide mast", at),
                _ => Sign(kit, "Pole star", at + Vector3.up * 4.27f, "Turning wheel")
            };
            landmark.layer = 6;
            BoxCollider anchor = landmark.AddComponent<BoxCollider>();
            anchor.center = at + Vector3.up * 3.55f - landmark.transform.position;
            anchor.size = new Vector3(chapter == 1 ? 2.4f : 7, 7.1f, 2.25f);

            void Standard(string name, Vector3 point)
            {
                GameObject post = Sign(kit, name, point);
                post.layer = 6;
                BoxCollider box = post.AddComponent<BoxCollider>();
                box.center = Vector3.up * 2;
                box.size = new Vector3(1.82f, 4, 1.82f);
            }
            Standard("Provision standard", At(route.Cache * step + 4, 146));
            if (index % 4 == 1 && route.A != 0)
            {
                int side = route.A > 0 ? 1 : -1;
                Standard("Provision standard", At(-side * 6, 45));
                Standard("Lever standard", At(side * 6, 45));
            }
        }
    }
}
