using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private const string k_RelayPath = "Assets/MyAsset/Data/LongExpedition/LongExpeditionRelay.prefab";
        private const string k_CachePath = "Assets/MyAsset/Data/LongExpedition/LongExpeditionCache.prefab";
        private const string k_FinaleFlag = "long-expedition.complete";
        private static ConsumableDefinition s_Flask;

        // 仕掛けの文言と出口で読む記録を行程順に並べる。分岐をどちらから回っても話がつながる。
        private static readonly (string first, string second, string record)[] s_Incidents =
        {
            ("取水門を上げる", "舟溜まりを満たす", "水面に小さな靴が浮く。内側に「鐘守見習い」とある。"),
            ("濁り水を抜く", "沈んだ桟橋を上げる", "泥の下から、裸足の足跡が続いている。"),
            ("船灯をともす", "係留鎖を外す", "無人の舟の舳先に、炭で描いた太陽が残る。"),
            ("水車を回す", "巻き上げ機をつなぐ", "水門の向こうに赤い炉の光。番人が道を塞いでいる。"),

            ("送風弁を開ける", "焚口を開く", "灰の中に、まだ熱いスープの皿が二枚。"),
            ("鉱車の向きを変える", "転轍機を固定する", "鉱車の車輪に新しい包帯が巻かれている。音を消したのか。"),
            ("炉床を冷やす", "鋳型を割る", "鋳型には鐘の舌だけがない。誰かが持ち出したらしい。"),
            ("鎖を張る", "吊り荷を下ろす", "荷札に「水晶庭園へ」とある。行く手に番人の影。"),

            ("光を集める", "天窓を開く", "光の中で、子どもの背丈の影が一瞬だけ重なった。"),
            ("枯れた苗床に水を引く", "根を覆う塩を洗う", "芽吹いた結晶の間に、もう片方の靴がある。"),
            ("反射鏡を傾ける", "石英の幕を上げる", "壁に映る手紙には「お父さんを連れ戻す」とある。"),
            ("低い音叉を鳴らす", "高い音叉を鳴らす", "二つの音が重なる。奥で番人が目を覚ました。"),

            ("北風を通す", "南風を通す", "風に乗って、誰かが数をかぞえる声がする。"),
            ("古い旗を下ろす", "弔いの旗を掲げる", "旗の裏に二十四の印。消えていないのは、最後の一つ。"),
            ("棺の留め金を外す", "石蓋を引く", "空の棺に、鐘守の外套と書庫の貸出票だけが残っている。"),
            ("風琴の栓を抜く", "風袋を膨らませる", "低い唸りとともに扉が開く。番人の先は書庫だ。"),

            ("目録を繰る", "貸出簿を開く", "最後の借り手は鐘守。書名は『夜を越す舟』。"),
            ("禁書棚を動かす", "封蝋を溶かす", "本の余白に走り書き。「鐘を鳴らせば、帰る道がわかる」"),
            ("写本を重ねる", "透かしを読む", "紙越しに見えたのは、鐘守が灯した帰り道の地図だ。"),
            ("しおりを引く", "隠し棚を開く", "聖堂へ続く階段だ。最後の頁を番人が守っている。"),

            ("夜番の燭台をともす", "朝番の燭台をともす", "祭壇の足元に、小さな包みが置いてある。"),
            ("包みの封を解く", "緩んだ鐘綱を張る", "布の中に鐘の舌と手紙。「鳴らして。父はまだ下にいる」"),
            ("鐘の舌を吊るす", "振り子を巻き上げる", "遠くで櫂が水を打つ。あの舟が戻ってくる。"),
            ("銀の鎖を解く", "鉄の鎖を解く", "番人の先に暁鐘がある。二人に帰り道を知らせよう。"),
        };

        private static void PrepareEvents(Scene mock, Scene grotto)
        {
            if (AssetDatabase.LoadAssetAtPath<GameObject>(k_RelayPath) == null)
            {
                GameObject relay = new GameObject("LongExpeditionRelay");
                try
                {
                    GameObject handle = Object.Instantiate(EventSource<Lever3D>(grotto, "Detonator"), relay.transform);
                    handle.name = "Handle";
                    handle.transform.localPosition = Vector3.zero;
                    Lever3D lever = handle.GetComponent<Lever3D>();
                    using SerializedObject data = new SerializedObject(lever);
                    data.FindProperty("linkedExplosives").ClearArray();
                    data.FindProperty("showControl").boolValue = true;
                    // 使用済みかはフラグで切り替える。使用前のセーブを復元したらもう一度引ける。
                    data.FindProperty("singleUse").boolValue = false;
                    data.ApplyModifiedPropertiesWithoutUndo();
                    Set(handle.GetComponent<NpcInteraction3D>(), "interactionRadius", 2.5f);

                    EventBlock(relay, "Plinth", new Vector3(0, .08f, 0), new Vector3(1.6f, .16f, 1.6f), Stone);
                    EventBlock(handle, "Signal", new Vector3(0, 2.25f, 0), Vector3.one * .77f, Gold)
                        .transform.localRotation = Quaternion.Euler(35f, 45f, 0);
                    GameObject lit = new GameObject("Lit");
                    lit.transform.SetParent(relay.transform, false);
                    EventBlock(lit, "Wick", new Vector3(0, .7f, 0), new Vector3(.56f, 1.4f, .56f), Stone);
                    EventBlock(lit, "Flame", new Vector3(0, 1.96f, 0), new Vector3(.65f, 1.35f, .65f), Teal)
                        .transform.localRotation = Quaternion.Euler(0, 45f, 0);
                    lit.SetActive(false);
                    PrefabUtility.SaveAsPrefabAsset(relay, k_RelayPath);
                }
                finally { Object.DestroyImmediate(relay); }
            }

            if (AssetDatabase.LoadAssetAtPath<GameObject>(k_CachePath) == null)
            {
                GameObject chest = Object.Instantiate(EventSource<WorldItemPickup3D>(grotto, "Grotto cache"));
                try
                {
                    chest.name = "LongExpeditionCache";
                    chest.transform.position = Vector3.zero;
                    Set(chest.GetComponent<NpcInteraction3D>(), "interactionRadius", 2.5f);
                    Set(chest.GetComponent<WorldItemPickup3D>(), "placementId", "");
                    EventBlock(chest, "Footing", new Vector3(0, .06f, 0), new Vector3(1.85f, .12f, 1.45f), Stone);
                    EventBlock(chest, "Cloth", new Vector3(0, .14f, 0), new Vector3(1.75f, .05f, 1.35f), Red);
                    PrefabUtility.SaveAsPrefabAsset(chest, k_CachePath);
                }
                finally { Object.DestroyImmediate(chest); }
            }
            using SerializedObject supplies = new SerializedObject(
                EventSource<ConsumablePickup3D>(mock, "Ember flask supplies").GetComponent<ConsumablePickup3D>());
            s_Flask = (ConsumableDefinition)supplies.FindProperty("item").objectReferenceValue;
        }

        private static GameObject EventSource<T>(Scene scene, string name) where T : Component
            => scene.GetRootGameObjects().SelectMany(root => root.GetComponentsInChildren<T>(true))
                .Single(item => item.name == name).gameObject;

        private static GameObject EventBlock(GameObject parent, string name, Vector3 local, Vector3 size, Material material)
        {
            GameObject part = Block(name, local, size, material, false);
            part.transform.SetParent(parent.transform, false);
            return part;
        }

        private static GameObject EventInstance(string path, Vector3 position)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>(path));
            instance.transform.position = position;
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            return instance;
        }

        private static void AddEvents(int index, string title, Vector3 entry, Vector3 first, Vector3 second,
            Vector3 cache, Vector3 exit, GameObject gate)
        {
            string id = $"long-expedition.{index:00}";
            (string a, string b, string record) = s_Incidents[index - 1];
            bool either = index % 4 == 1;
            FlagConditionSet open = new FlagConditionSet(either ? FlagConditionMode.Any : FlagConditionMode.All,
                new FlagCondition(FlagConditionScope.Global, id + ".first"),
                new FlagCondition(FlagConditionScope.Global, id + ".second"));
            string objective = either ? "金の菱形の下でレバーを一つ引く" : "金の菱形の下でレバーを二つ引く";
            EventState("Route", entry, open, 35f, $"{title}　{objective}", $"{title}　開通済み");
            EventState("Seal", exit, open, 21f, $"封印中　{objective}", $"開通　{record}", gate);
            AddRelay(first, id + ".first", a, open, record, b);
            AddRelay(second, id + ".second", b, open, record, a);

            GameObject chest = EventInstance(k_CachePath, cache);
            WorldItemPickup3D pickup = chest.GetComponent<WorldItemPickup3D>();
            Set(pickup, "placementId", id + ".cache");
            bool flask = index % 4 == 3;
            if (flask) { Set(pickup, "items.Array.data[0].consumable", s_Flask); }
            Set(pickup, "items.Array.data[0].count", index % 4 == 0 ? 3 : 2);
            Set(chest.GetComponent<NpcInteraction3D>(), "interactionPrompt", flask ? "火炎瓶の箱を開ける" : "回復薬の箱を開ける");

            GameObject survey = new GameObject("Survey");
            survey.transform.position = cache;
            ExplorationExperience3D discovery = survey.AddComponent<ExplorationExperience3D>();
            Set(discovery, "rewardId", id + ".survey");
            Set(discovery, "experience", 100);
            BoxCollider trigger = survey.GetComponent<BoxCollider>();
            trigger.isTrigger = true;
            trigger.size = new Vector3(6, 3, 6);
            trigger.center = Vector3.up * 1.5f;
            Rigidbody body = survey.GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
        }

        private static void AddRelay(Vector3 point, string flag, string action, FlagConditionSet open, string record, string other)
        {
            GameObject station = EventInstance(k_RelayPath, point);
            Lever3D lever = station.GetComponentInChildren<Lever3D>();
            GameObject lit = station.transform.Find("Lit").gameObject;
            Set(lever.GetComponent<NpcInteraction3D>(), "interactionPrompt", action);
            FlagConditionSet used = new FlagConditionSet(FlagConditionMode.All, new FlagCondition(FlagConditionScope.Global, flag));
            ExpeditionFlagState3D state = EventState("Control", point, used, 15f, action, "", lever.gameObject, lit);
            UnityEventTools.AddStringPersistentListener(lever.OnPulled, state.MarkGlobalFlag, flag);
            PrefabUtility.RecordPrefabInstancePropertyModifications(lever);
            ExpeditionFlagState3D feedback = EventState("Response", Vector3.zero, open, 15f, $"残る仕掛け　{other}", record);
            feedback.transform.SetParent(lit.transform, false);
        }

        private static ExpeditionFlagState3D EventState(string name, Vector3 position, FlagConditionSet conditions,
            float radius, string before, string after, GameObject whenUnmet = null, GameObject whenMet = null)
        {
            GameObject root = new GameObject(name);
            root.transform.position = position;
            ExpeditionFlagState3D state = root.AddComponent<ExpeditionFlagState3D>();
            using SerializedObject data = new SerializedObject(state);
            data.FindProperty("conditions").boxedValue = conditions;
            data.FindProperty("hintRadius").floatValue = radius;
            data.FindProperty("hintWhenUnmet").stringValue = before;
            data.FindProperty("hintWhenMet").stringValue = after;
            if (whenUnmet != null) { SetTarget(data.FindProperty("activeWhenUnmet"), whenUnmet); }
            if (whenMet != null) { SetTarget(data.FindProperty("activeWhenMet"), whenMet); }
            data.ApplyModifiedPropertiesWithoutUndo();
            return state;

            static void SetTarget(SerializedProperty targets, GameObject target)
            {
                targets.arraySize = 1;
                targets.GetArrayElementAtIndex(0).objectReferenceValue = target;
            }
        }

        private static void AddFinale(Vector3 point)
        {
            FlagConditionSet complete = new FlagConditionSet(FlagConditionMode.All,
                new FlagCondition(FlagConditionScope.Global, k_FinaleFlag));
            AddRelay(point, k_FinaleFlag, "暁鐘を鳴らす", complete,
                "全24区画 踏破　朝日が差し、舟から親子が手を振っている。", "");
            GameObject bell = new GameObject("Dawn bell");
            bell.transform.position = point;
            foreach (int side in new[] { -1, 1 })
            {
                EventBlock(bell, "Pillar", new Vector3(side * 2, 3, 0), new Vector3(.52f, 6, .52f), Stone);
                EventBlock(bell, "Collar", new Vector3(side * 2, 5.5f, 0), new Vector3(.72f, .2f, .72f), Gold);
            }
            EventBlock(bell, "Beam", new Vector3(0, 6, 0), new Vector3(5.6f, .55f, .65f), Red);
            EventBlock(bell, "Crown", new Vector3(0, 5.5f, 0), Vector3.one * .65f, Gold);
            EventBlock(bell, "Bell", new Vector3(0, 4.5f, 0), new Vector3(1.6f, 1.5f, 1.6f), Gold);
            EventBlock(bell, "Lip", new Vector3(0, 3.75f, 0), new Vector3(2, .25f, 2), Gold);
            EventBlock(bell, "Clapper", new Vector3(0, 3.5f, 0), Vector3.one * .5f, Stone);
            GameObject glow = new GameObject("Dawn");
            glow.transform.SetParent(bell.transform, false);
            for (int i = 0; i < 12; i++)
            {
                Quaternion angle = Quaternion.Euler(0, 0, i * 30f);
                Vector3 origin = new Vector3(0, 4.5f, 0) + angle * (Vector3.up * 3);
                EventBlock(glow, "Ray", origin, new Vector3(.16f, 1.65f, .16f), Gold).transform.localRotation = angle;
            }
            glow.SetActive(false);
            EventState("Finale", point, complete, 34f, "鐘の下の金の菱形へ", "", null, glow);
        }
    }
}
