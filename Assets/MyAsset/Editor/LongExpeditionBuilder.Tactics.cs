using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.Events;
using UnityEngine;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static GameObject s_Powder;

        private static bool HasPassphrase(int index) => index is 25 or 33 or 41 or 49 or 53 or 65;
        private static bool HasLookout(int index) => index is 26 or 34 or 42 or 50 or 62 or 66;
        private static bool HasPowderReserve(int index) => index is 28 or 40 or 56 or 60 or 72;

        private static FlagCondition ReadJournal(int index) =>
            new(FlagConditionScope.Global, $"expedition.experience.discovery.long-expedition.{index:00}.record");

        private static void AddCaptainCourt(int index, Vector3 center, GameObject seal)
        {
            const string defeated = "expedition.enemy.defeated." + k_CaptainId;
            if (HasPassphrase(index) || HasLookout(index))
            {
                bool scout = HasLookout(index);
                FlagConditionSet passage = new(FlagConditionMode.Any,
                    new FlagCondition(FlagConditionScope.MapLocal, defeated),
                    scout ? new FlagCondition(FlagConditionScope.MapLocal, "expedition.enemy.defeated.lookout") : ReadJournal(index));
                string order = scout ? "赤の見張りか金角の隊長を倒せ" : "金角の隊長を倒すか、二つの仕掛けで日誌を探せ";
                EventState("Victory gate", seal.transform.position, passage, 14, order, "", seal);
                EventState("West passage", center + Vector3.back * 23, passage, 13, order, "出口は開いた　西の壁沿いなら戦わずに抜けられる");
                return;
            }

            if (LongExpeditionRoute.CaptainChoice(index))
            {
                EventState("Victory gate", seal.transform.position, CaptainPassage(index), 14, CaptainObjective(index), "", seal);
            }
            else { AddBattleGate(defeated, "金の角の隊長を倒して柵を開く", seal); }
            if (index is not (37 or 38 or 39 or 46 or 57 or 58 or 59 or 70)) { return; }
            ExplosiveProp3D front = Charge(center + new Vector3(-2, 0, -4));
            ExplosiveProp3D rear = Charge(center + new Vector3(2, 0, 2));
            void Link(ExplosiveProp3D a, ExplosiveProp3D b)
            {
                Set(a, "linkedProps.Array.size", 1);
                Set(a, "linkedProps.Array.data[0]", b);
            }
            Link(front, rear);
            Link(rear, front);

            bool remote = index is 38 or 46 or 58 or 70;
            if (remote)
            {
                GameObject handle = EventInstance(k_RelayPath, center + new Vector3(-5, 0, -12));
                Lever3D fuse = handle.GetComponentInChildren<Lever3D>();
                fuse.gameObject.name = "Fuse";
                PrefabUtility.RecordPrefabInstancePropertyModifications(fuse.gameObject);
                Set(fuse, "linkedExplosives.Array.size", 1);
                Set(fuse, "linkedExplosives.Array.data[0]", front);
                Set(fuse, "allowAllyAI", false);
                Set(fuse, "singleUse", true);
                Set(fuse.GetComponent<NpcInteraction3D>(), "interactionPrompt", "隊長の足元の火薬を起爆");
                UnityEventTools.AddBoolPersistentListener(front.OnDetonated, handle.SetActive, false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(front);
            }
            FlagConditionSet cleared = new(FlagConditionMode.All, new FlagCondition(FlagConditionScope.MapLocal, defeated));
            EventState("Powder warning", center + Vector3.back * 23, cleared, 14,
                remote ? "隊長が現れたら左の起爆レバーへ　火薬を直接狙ってもよい" : "赤い火薬を弩か剣で狙え　二つが連鎖する", "");
        }

        private static void PreparePowder()
        {
            s_Powder = Module("PowderKeg", root =>
            {
                root.layer = LayerMask.NameToLayer("Enemy");
                BoxCollider contact = root.AddComponent<BoxCollider>();
                contact.center = Vector3.up * .75f;
                contact.size = new Vector3(1.2f, 1.5f, 1.2f);
                ExplosiveProp3D powder = root.AddComponent<ExplosiveProp3D>();
                Set(powder, "hitCollider", contact);
                Set(powder, "blastRadius", 5f);
                Set(powder, "blastDamage", 95);
                UnityEventTools.AddBoolPersistentListener(powder.OnDetonated, root.SetActive, false);
                Part(root, "Powder", contact.center, contact.size, Red);
                foreach (float height in new[] { .2f, 1.3f })
                {
                    Part(root, "Hoop", Vector3.up * height, new Vector3(1.28f, .13f, 1.28f), s_Brass);
                }
                Part(root, "Fuse", Vector3.up * 1.64f, new Vector3(.16f, .36f, .16f), Gold, 20);
                Part(root, "Flash", contact.center + Vector3.back * .61f, new Vector3(.42f, .42f, .06f), Gold, 45);
            });
        }

        private static ExplosiveProp3D Charge(Vector3 position) =>
            Place(s_Powder, position, Vector3.forward).GetComponent<ExplosiveProp3D>();

        private static void AddBattleSupplies(int index, Vector3 center, bool sniper)
        {
            if (sniper)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    Vector3 offset = new Vector3(4.5f * side, 1.35f, -8 + side * 2);
                    Block("Battlement", center + offset, new Vector3(3f, 2.7f, 1.3f), Stone);
                }
            }
            // 旗の有効状態と起爆済み・回収済み状態を分け、別のフラグが立っても消費した物は復元しない。
            GameObject stock = new GameObject("Towa's reserve");
            stock.transform.position = center;
            bool powder = HasPowderReserve(index);
            if (powder)
            {
                foreach (int side in new[] { -1, 1 })
                {
                    ExplosiveProp3D barrel = Charge(center + new Vector3(3.5f * side, 0, 1 + side * 3));
                    Set(barrel, "blastDamage", 45);
                    barrel.transform.SetParent(stock.transform, true);
                    PrefabUtility.RecordPrefabInstancePropertyModifications(barrel.transform);
                }
            }
            else
            {
                GameObject supply = EventInstance(k_CachePath, center + new Vector3(5, 0, -25));
                supply.transform.SetParent(stock.transform, true);
                PrefabUtility.RecordPrefabInstancePropertyModifications(supply.transform);
                WorldItemPickup3D pickup = supply.GetComponent<WorldItemPickup3D>();
                Set(pickup, "placementId", $"long-expedition.{index:00}.reserve");
                Set(pickup, "items.Array.data[0].count", 2);
                Set(pickup, "items.Array.data[0].consumable", AssetDatabase.LoadAssetAtPath<ConsumableDefinition>(
                    k_CombatAssets + "PLACEHOLDER_SisterMpDraught3D.asset"));
                Set(supply.GetComponent<NpcInteraction3D>(), "interactionPrompt", "トワの備蓄からシスターのMP薬を取る");
            }
            stock.SetActive(false);
            FlagConditionSet prepared = new(FlagConditionMode.All, ReadJournal(index - 1));
            EventState("Advance preparation", center + Vector3.back * 34, prepared, 7, "",
                powder ? "日誌の通りだ　広場の赤い火薬に敵を引き寄せて狙え" : "日誌の備蓄箱だ　門の先、右の壁際へ", null, stock);
        }
    }
}
