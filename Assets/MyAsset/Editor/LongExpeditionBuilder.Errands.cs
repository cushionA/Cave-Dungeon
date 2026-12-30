using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static void AddErrand(int index, Vector3 entrance, Vector3 cache)
        {
            if (index is not (29 or 31 or 32 or 61 or 62 or 64)) { return; }
            bool island = index < 49;
            int start = island ? 29 : 61;
            int pickup = island ? 31 : 62;
            int end = island ? 32 : 64;
            string parcel = island ? "光藻の種" : "救難笛";
            string destination = island ? "32 網干し砦" : "64 霜の砦";
            string requester = island ? "藻守" : "峠の番人";
            string task = $"任意　{pickup}の赤い矢印の先で{parcel}を探す";
            string next = $"{parcel}を{destination}の入口の封筒へ";
            string done = island ? "光藻が育てば、夜の網にも魚が戻る。ありがとう！"
                : "谷から笛が二度返った。救助隊が向かってるよ！";
            string id = $"long-expedition.{start}.errand";
            string accepted = id + ".accepted";
            string found = id + ".found";
            string delivered = id + ".delivered";
            Vector3 point = index == pickup ? cache + Vector3.forward * 4 : entrance + Vector3.right * 5;
            Place(Module("ErrandPost", BuildErrandPost), point, Vector3.forward);

            FlagCondition Has(string flag, bool value = true) => new(FlagConditionScope.Global, flag, value);
            FlagConditionSet When(params FlagCondition[] flags) => new(FlagConditionMode.All, flags);
            void Hint(string text, params FlagCondition[] flags) =>
                EventState("Errand note", point, When(flags), 12f, "", text);

            // 荷物の発見は依頼を読む前でも記録し、持ち物が一杯でも報告できる。
            if (index == start)
            {
                ErrandAction("Errand request", point, When(Has(found, false), Has(accepted, false)),
                    $"任意　{requester}の頼みを読む", $"{requester}「{parcel}を届けてほしい」", accepted);
                Hint(task, Has(accepted), Has(found, false));
            }
            else if (index == pickup)
            {
                ErrandAction("Errand parcel", point, When(Has(found, false)), $"{parcel}を預かる",
                    $"任意　{destination}宛ての小包", found);
            }
            else
            {
                Hint(task, Has(found, false));
                ErrandAction("Errand report", point, When(Has(found), Has(delivered, false)),
                    $"{parcel}を届ける", $"任意　{requester}からの届け物", delivered);
                AddErrandReward(island, point + Vector3.forward * 3.5f, id, When(Has(delivered)));
            }
            if (index != end) { Hint(next, Has(found), Has(delivered, false)); }
            Hint(done, Has(delivered));
        }

        private static void ErrandAction(string name, Vector3 point, FlagConditionSet available, string prompt,
            string hint, string flag)
        {
            GameObject action = new GameObject(name);
            action.transform.position = point;
            NpcInteraction3D npc = action.AddComponent<NpcInteraction3D>();
            Set(npc, "interactionPrompt", prompt);
            Set(npc, "interactionRadius", 2.5f);
            ExpeditionFlagState3D state = EventState("Errand", point, available, 12f, "", hint, null, action);
            UnityEvent interacted = new UnityEvent();
            UnityEventTools.AddStringPersistentListener(interacted, state.MarkGlobalFlag, flag);
            using SerializedObject data = new(npc);
            data.FindProperty("onInteracted").boxedValue = interacted;
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AddErrandReward(bool island, Vector3 point, string id, FlagConditionSet delivered)
        {
            GameObject chest = EventInstance(k_CachePath, point);
            chest.name = "Errand reward";
            chest.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(chest);
            WorldItemPickup3D pickup = chest.GetComponent<WorldItemPickup3D>();
            Set(pickup, "placementId", id + ".reward");
            ConsumableDefinition reward = island
                ? AssetDatabase.LoadAssetAtPath<ConsumableDefinition>("Assets/MyAsset/Data/PLACEHOLDER_SisterMpDraught3D.asset")
                : s_Flask;
            Set(pickup, "items.Array.data[0].consumable", reward);
            Set(pickup, "items.Array.data[0].count", 2);
            Set(chest.GetComponent<NpcInteraction3D>(), "interactionPrompt",
                island ? "お礼のシスターのMP薬を2本受け取る" : "お礼の火炎瓶を2本受け取る");
            EventState("Errand supplies", point, delivered, 0, "", "", null, chest);
        }

        private static void BuildErrandPost(GameObject root)
        {
            Part(root, "Base", new Vector3(0, .1f, 0), new Vector3(1.3f, .2f, 1), Stone);
            Part(root, "Post", new Vector3(0, 1.3f, 0), new Vector3(.28f, 2.4f, .28f), s_Timber);
            Part(root, "Envelope", new Vector3(0, 2.25f, 0), new Vector3(2.1f, 1.24f, .26f), Teal);
            for (int side = -1; side <= 1; side += 2)
            {
                Part(root, "Fold", new Vector3(side * .5f, 2.44f, 0), new Vector3(1.22f, .11f, .3f), s_Slate, side * 36);
            }
            Part(root, "Wax seal", new Vector3(0, 2.07f, 0), new Vector3(.33f, .33f, .36f), Red, 45);
            Part(root, "Parcel", new Vector3(0, .94f, -.25f), new Vector3(1.1f, .67f, .7f), s_Timber);
            Part(root, "Ribbon", new Vector3(0, .94f, -.25f), new Vector3(.16f, .7f, .73f), Gold);
        }
    }
}
