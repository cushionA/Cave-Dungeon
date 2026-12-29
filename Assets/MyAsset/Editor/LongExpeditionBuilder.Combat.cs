using System;
using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEditor.Events;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.SceneManagement;
using CharacterInfo = Game.Core.CharacterInfo;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private const string k_CombatAssets = "Assets/MyAsset/Data/";
        private const string k_CaptainId = "captain";
        private const string k_SentinelFlag = "long-expedition.boss.defeated";
        private static readonly Vector3 s_FeetOffset = Vector3.up * .04f;
        private static readonly Quaternion s_FacingSouth = Quaternion.Euler(0f, 180f, 0f);

        private static GameObject s_Bolt, s_Burst, s_Captain, s_Sentinel;
        private static ChallengeDefinition s_SentinelChallenge;
        private static Material s_Figure;
        private static Mesh[] s_Figures;
        private static MotionDefinition s_CastMotion;

        private static void PrepareCombat(Scene mock, Scene grotto)
        {
            CharacterActor3D guard = grotto.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<CharacterActor3D>(true))
                .Single(actor => actor.name == "Grotto guard");
            BossEncounter3D battle = mock.GetRootGameObjects()
                .SelectMany(root => root.GetComponentsInChildren<BossEncounter3D>(true)).Single();
            CharacterActor3D sentinel = ReadCombatReference<CharacterActor3D>(battle, "boss");
            s_SentinelChallenge = ReadCombatReference<ChallengeDefinition>(battle, "challenge");
            CharacterInfo casterInfo = ReadCombatReference<CharacterInfo>(guard, "characterInfo");
            const string sentinelPath = k_Kit + "LongSentinelInfo.asset";
            CharacterInfo sentinelInfo = AssetDatabase.LoadAssetAtPath<CharacterInfo>(sentinelPath);
            if (sentinelInfo == null)
            {
                // 坑道の固定砲台を、闘技場で騎士を追い続ける隊長にする。
                sentinelInfo = UnityEngine.Object.Instantiate(ReadCombatReference<CharacterInfo>(sentinel, "characterInfo"));
                sentinelInfo.perception = new PerceptionProfile(38f, 360f, 4f);
                sentinelInfo.maxHp = 180;
                AssetDatabase.CreateAsset(sentinelInfo, sentinelPath);
            }
            AttackInfo bolt = ReadCombatReference<AttackInfo>(guard.GetComponent<ProximityAttack3D>(), "attack");
            AttackInfo burst = ReadCombatReference<AttackInfo>(sentinel.GetComponent<ProximityAttack3D>(), "attack");
            AttackInfo captainBolt = AssetDatabase.LoadAssetAtPath<AttackInfo>(k_CombatAssets + "PLACEHOLDER_ExpeditionCaptainBolt3D.asset");
            UnityEngine.Object[] kit = AssetDatabase.LoadAllAssetsAtPath(k_CombatAssets + "FieldRoute/Galleries.minekit");
            s_Figures = kit.OfType<Mesh>().ToArray();
            s_Figure = kit.OfType<Material>().Single(m => m.name == "Figure");
            s_CastMotion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(
                "Assets/Animations/ExpeditionMock3D/PLACEHOLDER_ExpeditionBody3D_BoltMotion.asset");

            // 元のシーンからは定義だけを借りる。Variant を取り出す間も騎士や遭遇への参照は作らない。
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                s_Bolt = CreateEnemyVariant(preview, "Bolt", casterInfo, bolt, "Seer", 7.5f, 4.5f, 5);
                s_Burst = CreateEnemyVariant(preview, "Burst", casterInfo, burst, "Invoker", 1.4f, 2.5f, 5);
                s_Captain = CreateEnemyVariant(preview, "Captain", casterInfo, captainBolt, "Captain", 9f, 2.8f, 35);
                s_Sentinel = CreateEnemyVariant(preview, "Sentinel", sentinelInfo, burst, "Colossus", burst.attack3D.radius, 0f, 150);
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
        }

        private static T ReadCombatReference<T>(Component source, string property) where T : UnityEngine.Object
        {
            using SerializedObject data = new SerializedObject(source);
            T value = data.FindProperty(property).objectReferenceValue as T;
            if (value == null) { throw new InvalidOperationException($"{source.name} の {property} が未設定です。"); }
            return value;
        }

        private static void SetEnemyAppearance(GameObject enemy, string figure)
        {
            MeshFilter body = enemy.GetComponentInChildren<MeshFilter>(true);
            Set(body, "m_Mesh", s_Figures.Single(m => m.name == figure));
            Set(body.GetComponent<Renderer>(), "m_Materials.Array.data[0]", s_Figure);
        }

        private static GameObject CreateEnemyVariant(Scene preview, string role, CharacterInfo info, AttackInfo attack,
            string figure, float range, float cooldown, int experience)
        {
            string path = $"{k_Kit}PLACEHOLDER_Long{role}.prefab";
            // マップだけを再生成した場合も、差し替えたモデルと調整済みの攻撃設定を残す。
            GameObject existing = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (existing != null) { return existing; }
            if (attack == null) { throw new InvalidOperationException($"攻撃が未設定です。{role}"); }
            GameObject enemy = AssetDatabase.LoadAssetAtPath<GameObject>(k_CombatAssets + "PLACEHOLDER_Enemy3D.prefab");
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(enemy, preview);
            instance.name = $"PLACEHOLDER_Long{role}";
            CharacterActor3D actor = instance.GetComponent<CharacterActor3D>();
            Set(actor, "characterInfo", info);
            Set(actor, "attackMotions.Array.data[0].attack", attack);
            Set(actor, "attackMotions.Array.data[0].motion", s_CastMotion);
            SetEnemyAppearance(instance, figure);
            DefeatExperience3D reward = instance.AddComponent<DefeatExperience3D>();
            Set(reward, "experience", experience);
            Set(reward, "currencyMin", experience / 5);
            Set(reward, "currencyMax", experience / 3);
            if (cooldown > 0f)
            {
                ProximityAttack3D caster = instance.AddComponent<ProximityAttack3D>();
                Set(caster, "attack", attack);
                Set(caster, "activationDistance", range);
                Set(caster, "cooldown", cooldown);
                instance.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(instance);
            }
            else
            {
                EncounterCombatant3D leader = instance.GetComponent<EncounterCombatant3D>();
                Set(leader, "attack", attack);
                Set(leader, "attackRange", range);
                Transform visual = instance.transform.Find("Visual");
                visual.localScale = Vector3.one * 1.25f;
                PrefabUtility.RecordPrefabInstancePropertyModifications(visual);
            }
            GameObject variant = PrefabUtility.SaveAsPrefabAsset(instance, path, out bool saved);
            if (!saved || variant == null) { throw new InvalidOperationException($"敵の保存に失敗しました。{path}"); }
            return variant;
        }

        private static void AddCombat(int index, Vector3[] packs, Vector3 bossPosition, Collider arena, GameObject seal)
        {
            OrdinaryEnemySpawner3D spawner = new GameObject("Patrols").AddComponent<OrdinaryEnemySpawner3D>();
            using SerializedObject data = new SerializedObject(spawner);
            SerializedProperty points = data.FindProperty("spawnPoints");
            data.FindProperty("scanInterval").floatValue = .15f;

            void Place(string id, Vector3 position, GameObject enemy, bool permanent = false)
            {
                Transform pose = new GameObject(id).transform;
                pose.SetParent(spawner.transform, false);
                pose.SetPositionAndRotation(position + s_FeetOffset, s_FacingSouth);
                int offset = points.arraySize;
                points.arraySize = offset + 1;
                SerializedProperty point = points.GetArrayElementAtIndex(offset);
                point.FindPropertyRelative("id").stringValue = id;
                point.FindPropertyRelative("pose").objectReferenceValue = pose;
                point.FindPropertyRelative("prefab").objectReferenceValue = enemy.GetComponent<CharacterActor3D>();
                point.FindPropertyRelative("activateRange").floatValue = 19f;
                point.FindPropertyRelative("respawn").intValue = (int)(permanent ? EnemyRespawnPolicy.Never : EnemyRespawnPolicy.OnRest);
            }

            for (int i = 0; i < packs.Length; i++)
            {
                Vector3 center = packs[i];
                if (arena == null && i == packs.Length - 1)
                {
                    Place(k_CaptainId, center, s_Captain, permanent: true);
                    Place("escort", center + new Vector3(index % 2 == 0 ? 2f : -2f, 0f, -3f), s_Burst);
                    continue;
                }
                string group = $"patrol-{i + 1:00}";
                switch ((index + i * 3) % 5)
                {
                    case 0:
                        Place(group, center, s_Bolt);
                        break;
                    case 1:
                        Place(group, center + Vector3.left, s_Burst);
                        Place(group + "-flank", center + Vector3.right, s_Burst);
                        break;
                    case 2:
                        Place(group, center, s_Burst);
                        Place(group + "-rear", center + new Vector3(-2f, 0, 3f), s_Bolt);
                        break;
                    case 3:
                        Place(group, center + new Vector3(2f, 0, -2f), s_Bolt);
                        Place(group + "-flank", center + new Vector3(-2f, 0, 2f), s_Bolt);
                        break;
                    default:
                        Place(group, center + Vector3.forward * 3f, s_Bolt);
                        Place(group + "-left", center + Vector3.left * 1.5f, s_Burst);
                        Place(group + "-right", center + Vector3.right * 1.5f, s_Burst);
                        break;
                }
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            if (arena == null)
            {
                AddBattleGate("expedition.enemy.defeated." + k_CaptainId, "金の角の隊長を倒して柵を開く", seal);
            }
            else { AddSentinel(index, bossPosition, arena, seal); }
        }

        private static ExpeditionFlagState3D AddBattleGate(string flag, string hint, GameObject seal, GameObject encounter = null)
        {
            FlagConditionSet cleared = new FlagConditionSet(FlagConditionMode.All,
                new FlagCondition(FlagConditionScope.MapLocal, flag));
            ExpeditionFlagState3D gate = EventState("Victory gate", seal.transform.position, cleared, 14f, hint, "", seal);
            if (encounter != null)
            {
                Set(gate, "activeWhenUnmet.Array.size", 2);
                Set(gate, "activeWhenUnmet.Array.data[1]", encounter);
            }
            return gate;
        }

        private static void AddSentinel(int index, Vector3 center, Collider floor, GameObject seal)
        {
            int region = index / 4;
            GameObject formation = new GameObject($"第{region}封印の番人");
            formation.transform.position = center;
            ExpeditionFlagState3D gate = AddBattleGate(k_SentinelFlag, "封印の番人を倒す", seal, formation);
            // 入口から重弩の最大飛距離より奥に配置し、開戦前の狙撃を防ぐ。
            GameObject body = (GameObject)PrefabUtility.InstantiatePrefab(s_Sentinel, formation.transform);
            body.transform.SetPositionAndRotation(center + Vector3.forward * 12f + s_FeetOffset, s_FacingSouth);
            PrefabUtility.RecordPrefabInstancePropertyModifications(body.transform);
            CharacterActor3D boss = body.GetComponent<CharacterActor3D>();
            EncounterCombatant3D leader = body.GetComponent<EncounterCombatant3D>();
            if (region % 2 == 0)
            {
                AttackInfo bolt = ReadCombatReference<AttackInfo>(s_Captain.GetComponent<ProximityAttack3D>(), "attack");
                Set(leader, "attack", bolt);
                Set(boss, "attackMotions.Array.data[0].attack", bolt);
                Set(leader, "attackRange", 7f);
            }
            BossEncounter3D battle = formation.AddComponent<BossEncounter3D>();
            using SerializedObject settings = new SerializedObject(battle);
            settings.FindProperty("boss").objectReferenceValue = boss;
            settings.FindProperty("bossId").stringValue = $"long-sentinel-{region:00}";
            settings.FindProperty("challenge").objectReferenceValue = s_SentinelChallenge;
            settings.FindProperty("startGround").objectReferenceValue = floor;
            settings.FindProperty("traits").intValue = (int)(EncounterTraits.Boss | EncounterTraits.GroupBattle);
            SerializedProperty phases = settings.FindProperty("phases");
            phases.arraySize = 2;
            phases.GetArrayElementAtIndex(0).boxedValue = new BossPhaseData
            {
                phaseName = region % 2 == 0 ? "狙撃" : "追撃",
                exitCondition = new PhaseCondition { type = PhaseConditionType.HpThreshold, threshold = .5f },
            };
            phases.GetArrayElementAtIndex(1).boxedValue = new BossPhaseData
            {
                phaseName = "増援",
                transitionInvincibleTime = .6f,
            };
            UnityEvent completed = new UnityEvent();
            UnityEventTools.AddStringPersistentListener(completed, gate.MarkLocalFlag, k_SentinelFlag);
            settings.FindProperty("onCompleted").boxedValue = completed;
            settings.ApplyModifiedPropertiesWithoutUndo();

            EncounterCombat3D combat = formation.AddComponent<EncounterCombat3D>();
            Set(combat, "objective", battle);
            Set(combat, "enemyCommander", boss);
            Set(combat, "sightRange", 38f);
            Set(combat, "obstructionLayers", 1 << 6);
            EncounterCues3D cues = formation.AddComponent<EncounterCues3D>();
            using SerializedObject members = new SerializedObject(combat);
            SerializedProperty team = members.FindProperty("initialCombatants");
            int guards = (region + 1) / 2;
            team.arraySize = 1 + guards;
            team.GetArrayElementAtIndex(0).objectReferenceValue = leader;
            EncounterCues3D.Cue reinforcement = new EncounterCues3D.Cue
            {
                label = "番人の増援", trigger = EncounterCueTrigger.BossPhase, phase = 1,
                actions = new EncounterCues3D.CueAction[guards],
            };
            GameObject soldier = AssetDatabase.LoadAssetAtPath<GameObject>(k_CombatAssets + "PLACEHOLDER_Enemy3D.prefab");
            for (int i = 0; i < guards; i++)
            {
                GameObject guard = (GameObject)PrefabUtility.InstantiatePrefab(soldier, formation.transform);
                SetEnemyAppearance(guard, "Warden");
                guard.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(guard);
                Vector3 post = new Vector3(i == 2 ? 0 : i == 0 ? -6 : 6, 0, i == 2 ? -8 : 3);
                guard.transform.SetPositionAndRotation(center + post + s_FeetOffset, s_FacingSouth);
                PrefabUtility.RecordPrefabInstancePropertyModifications(guard.transform);
                team.GetArrayElementAtIndex(i + 1).objectReferenceValue = guard.GetComponent<EncounterCombatant3D>();
                reinforcement.actions[i] = new EncounterCues3D.CueAction
                {
                    type = EncounterCueActionType.Arrival, arrival = guard, markerSeconds = 1.5f,
                };
            }
            members.ApplyModifiedPropertiesWithoutUndo();
            using SerializedObject presentation = new SerializedObject(cues);
            SerializedProperty events = presentation.FindProperty("cues");
            events.arraySize = 1;
            events.GetArrayElementAtIndex(0).boxedValue = reinforcement;
            presentation.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
