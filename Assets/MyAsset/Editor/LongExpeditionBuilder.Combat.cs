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

        private enum Patrol { Seer, Twins, Mixed, Crossfire, Wedge, Volley, Net, Rest }
        private enum Guard { Blade, Flank, Archer }

        // 潮灯諸島は前列の隙間を抜けて術者に届く配置、星渡り高原は左右の射線を切る配置が中心。
        // 4区画ごとに通常の隊列、仕掛けの護衛、集中戦の隊列を選ぶ。
        private static readonly (Patrol line, Patrol relay, Patrol clash)[] s_PatrolPlans =
        {
            (Patrol.Twins,     Patrol.Mixed,     Patrol.Wedge),
            (Patrol.Mixed,     Patrol.Twins,     Patrol.Net),
            (Patrol.Twins,     Patrol.Crossfire, Patrol.Net),
            (Patrol.Mixed,     Patrol.Mixed,     Patrol.Volley),
            (Patrol.Crossfire, Patrol.Twins,     Patrol.Wedge),
            (Patrol.Mixed,     Patrol.Wedge,     Patrol.Net),

            (Patrol.Crossfire, Patrol.Mixed,     Patrol.Wedge),
            (Patrol.Mixed,     Patrol.Crossfire, Patrol.Volley),
            (Patrol.Crossfire, Patrol.Twins,     Patrol.Volley),
            (Patrol.Twins,     Patrol.Mixed,     Patrol.Volley),
            (Patrol.Crossfire, Patrol.Mixed,     Patrol.Net),
            (Patrol.Mixed,     Patrol.Crossfire, Patrol.Net),
        };

        // split は最初の援軍の人数。0 なら全員が半分で到着し、正なら残りは終盤まで待つ。
        private static readonly (string name, bool sniper, int split, Guard[] guards)[] s_SentinelPlans =
        {
            ("干潟の網守",   false, 0, new[] { Guard.Blade, Guard.Flank }),
            ("藻棚の番兵",   true,  1, new[] { Guard.Blade, Guard.Flank }),
            ("水底の衛士",   false, 0, new[] { Guard.Archer, Guard.Blade }),
            ("幽帆の船長",   true,  0, new[] { Guard.Flank, Guard.Flank, Guard.Blade }),
            ("塩田の鏡守",   false, 1, new[] { Guard.Archer, Guard.Flank, Guard.Flank }),
            ("岬の灯守",     true,  2, new[] { Guard.Blade, Guard.Blade, Guard.Flank }),

            ("雲野の角笛",   true,  0, new[] { Guard.Flank, Guard.Flank }),
            ("水路の橋守",   false, 1, new[] { Guard.Flank, Guard.Archer }),
            ("風車の鉄騎",   false, 0, new[] { Guard.Flank, Guard.Archer, Guard.Flank }),
            ("凍嶺の槍兵",   true,  1, new[] { Guard.Flank, Guard.Blade, Guard.Blade }),
            ("外輪の門番",   true,  2, new[] { Guard.Blade, Guard.Flank, Guard.Flank }),
            ("星図の守護者", false, 1, new[] { Guard.Archer, Guard.Flank, Guard.Blade }),
        };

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
            UnityEngine.Object[] kit = AssetDatabase.LoadAllAssetsAtPath(k_Galleries);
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

        private static Patrol[] RoutePatrols(int index)
        {
            if (index <= LongExpeditionRoute.ChapterLength)
            {
                Patrol[] original = { Patrol.Seer, Patrol.Twins, Patrol.Mixed, Patrol.Crossfire, Patrol.Wedge };
                return Enumerable.Range(0, index % 4 == 0 ? 8 : 7)
                    .Select(i => original[(index + i * 3) % original.Length]).ToArray();
            }

            (Patrol line, Patrol relay, Patrol clash) = s_PatrolPlans[(index - LongExpeditionRoute.ChapterLength - 1) / 4];
            // 選択区画では護衛の薄い方のレバーを入れ替える。番人戦の前は宝箱と門前を空ける。
            // 入口、第一レバー、折返し、宝箱、中央、第二レバー、出口の順。8か所目は隊長か空き地。
            return (index % 4) switch
            {
                1 => new[] { Patrol.Seer, Patrol.Rest, line, Patrol.Mixed, clash, relay, line },
                2 => new[] { line, relay, Patrol.Rest, line, relay, clash, Patrol.Wedge },
                3 => new[] { line, clash, relay, Patrol.Wedge, Patrol.Mixed, Patrol.Rest, Patrol.Seer },
                _ => new[] { line, relay, clash, Patrol.Rest, relay, Patrol.Wedge, Patrol.Mixed },
            };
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
                point.FindPropertyRelative("isStrongEnemy").boolValue = id == k_CaptainId && index is 3 or 5;
                point.FindPropertyRelative("pose").objectReferenceValue = pose;
                point.FindPropertyRelative("prefab").objectReferenceValue = enemy.GetComponent<CharacterActor3D>();
                point.FindPropertyRelative("activateRange").floatValue = 19f;
                point.FindPropertyRelative("respawn").intValue = (int)(permanent ? EnemyRespawnPolicy.Never : EnemyRespawnPolicy.OnRest);
            }

            Patrol[] patrols = RoutePatrols(index);
            if (HasLookout(index))
            {
                // 護衛の代わりに金角の見張りを一人。赤い枝道で倒すと広場を素通りできる。
                patrols[3] = Patrol.Rest;
                Place("lookout", packs[3] + Vector3.forward * 2, s_Captain, permanent: true);
                FlagConditionSet spotted = new(FlagConditionMode.All,
                    new FlagCondition(FlagConditionScope.MapLocal, "expedition.enemy.defeated.lookout"));
                EventState("Outpost", packs[3], spotted, 16f, "金の角の見張りを倒せば出口の柵が開く", "見張りを倒した　出口の柵は開いている");
            }
            for (int i = 0; i < patrols.Length; i++)
            {
                Vector3 center = packs[i] + PatrolOffset(index, i + 1);
                string group = $"patrol-{i + 1:00}";
                switch (patrols[i])
                {
                    case Patrol.Rest:
                        break;
                    case Patrol.Seer:
                        Place(group, center, s_Bolt);
                        break;
                    case Patrol.Twins:
                        Place(group, center + Vector3.left, s_Burst);
                        Place(group + "-flank", center + Vector3.right, s_Burst);
                        break;
                    case Patrol.Mixed:
                        Place(group, center, s_Burst);
                        Place(group + "-rear", center + new Vector3(-2f, 0, 3f), s_Bolt);
                        break;
                    case Patrol.Crossfire:
                        Place(group, center + new Vector3(2f, 0, -2f), s_Bolt);
                        Place(group + "-flank", center + new Vector3(-2f, 0, 2f), s_Bolt);
                        break;
                    case Patrol.Wedge:
                        Place(group, center + Vector3.forward * 3f, s_Bolt);
                        Place(group + "-left", center + Vector3.left * 1.5f, s_Burst);
                        Place(group + "-right", center + Vector3.right * 1.5f, s_Burst);
                        break;
                    case Patrol.Volley:
                        Place(group, center + Vector3.back * 2f, s_Burst);
                        Place(group + "-left", center + new Vector3(-3f, 0, 3f), s_Bolt);
                        Place(group + "-right", center + new Vector3(3f, 0, 1f), s_Bolt);
                        break;
                    case Patrol.Net:
                        Place(group, center + Vector3.forward * 4f, s_Bolt);
                        Place(group + "-left", center + new Vector3(-3f, 0, -1f), s_Burst);
                        Place(group + "-right", center + new Vector3(3f, 0, 1f), s_Burst);
                        Place(group + "-front", center + Vector3.back * 4f, s_Burst);
                        break;
                }
            }
            if (arena == null)
            {
                Vector3 court = packs[^1];
                if (HasPassphrase(index) || HasLookout(index)) { court += Vector3.right * 5; }
                Place(k_CaptainId, court, s_Captain, permanent: true);
                bool original = index <= LongExpeditionRoute.ChapterLength;
                if (original || index % 4 != 3)
                {
                    Place("escort", court + new Vector3(index % 2 == 0 ? 2f : -2f, 0f, -3f), s_Burst);
                }
                if (!original && index % 4 != 1 && !HasLookout(index))
                {
                    Place("lookout", court + new Vector3(-5f, 0, index % 4 == 2 ? 3f : -5f), s_Bolt);
                }
            }
            data.ApplyModifiedPropertiesWithoutUndo();
            if (arena == null)
            {
                AddCaptainCourt(index, packs[^1], seal);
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
            bool original = index <= LongExpeditionRoute.ChapterLength;
            (string name, bool sniper, int split, Guard[] guards) = original
                ? ($"第{region}封印の番人", region % 2 == 0, 0, new Guard[(region + 1) / 2])
                : s_SentinelPlans[region - LongExpeditionRoute.ChapterLength / 4 - 1];
            GameObject formation = new GameObject(name);
            formation.transform.position = center;
            ExpeditionFlagState3D gate = AddBattleGate(k_SentinelFlag, original ? "封印の番人を倒す" : $"{name}を倒す", seal, formation);
            if (!original)
            {
                FlagConditionSet cleared = new FlagConditionSet(FlagConditionMode.All,
                    new FlagCondition(FlagConditionScope.MapLocal, k_SentinelFlag));
                AddBattleSupplies(index, center, sniper);
                string tactic = sniper ? "左右の石壁で射線を切れ" : "詠唱中に距離を取れ";
                string warning = split > 0 ? "増援は二波" : "残りHP半分で増援";
                EventState("Scouting report", center + Vector3.back * 26f, cleared, 12f, $"{name}　{tactic}　{warning}", "");
            }
            // 入口から重弩の最大飛距離より奥に配置し、開戦前の狙撃を防ぐ。
            GameObject body = (GameObject)PrefabUtility.InstantiatePrefab(s_Sentinel, formation.transform);
            body.transform.SetPositionAndRotation(center + Vector3.forward * 12f + s_FeetOffset, s_FacingSouth);
            PrefabUtility.RecordPrefabInstancePropertyModifications(body.transform);
            CharacterActor3D boss = body.GetComponent<CharacterActor3D>();
            EncounterCombatant3D leader = body.GetComponent<EncounterCombatant3D>();
            if (sniper)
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
            phases.arraySize = split > 0 ? 3 : 2;
            phases.GetArrayElementAtIndex(0).boxedValue = new BossPhaseData
            {
                phaseName = sniper ? "狙撃" : "追撃",
                exitCondition = new PhaseCondition { type = PhaseConditionType.HpThreshold, threshold = split > 0 ? .7f : .5f },
            };
            if (split > 0)
            {
                phases.GetArrayElementAtIndex(1).boxedValue = new BossPhaseData
                {
                    phaseName = "先陣",
                    transitionInvincibleTime = .6f,
                    exitCondition = new PhaseCondition { type = PhaseConditionType.HpThreshold, threshold = .3f },
                };
            }
            phases.GetArrayElementAtIndex(phases.arraySize - 1).boxedValue = new BossPhaseData
            {
                phaseName = split > 0 ? "総攻撃" : "増援",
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
            AddReinforcements(combat, leader, guards, split);
        }

        private static void AddReinforcements(EncounterCombat3D combat, EncounterCombatant3D leader,
            Guard[] guards, int split)
        {
            GameObject formation = combat.gameObject;
            if (guards.Length is < 1 or > 3 || split < 0 || split >= guards.Length)
            {
                throw new InvalidOperationException($"{formation.name}の増援は最大3人で、各波に最低1人が必要です。");
            }
            EncounterCues3D cues = formation.AddComponent<EncounterCues3D>();
            using SerializedObject members = new SerializedObject(combat);
            SerializedProperty team = members.FindProperty("initialCombatants");
            team.arraySize = 1 + guards.Length;
            team.GetArrayElementAtIndex(0).objectReferenceValue = leader;
            EncounterCues3D.CueAction[] arrivals = new EncounterCues3D.CueAction[guards.Length];
            GameObject soldier = AssetDatabase.LoadAssetAtPath<GameObject>(k_CombatAssets + "PLACEHOLDER_Enemy3D.prefab");
            for (int i = 0; i < guards.Length; i++)
            {
                GameObject guard = (GameObject)PrefabUtility.InstantiatePrefab(soldier, formation.transform);
                EncounterCombatant3D member = guard.GetComponent<EncounterCombatant3D>();
                SetEnemyAppearance(guard, guards[i] == Guard.Archer ? "Seer" : "Warden");
                if (guards[i] == Guard.Flank) { Set(member, "flankSeconds", 1.5f); }
                if (guards[i] == Guard.Archer)
                {
                    // 道中の射手から攻撃と動作だけを借りる。増援の移動と射撃は集団戦が担当する。
                    AttackInfo bolt = ReadCombatReference<AttackInfo>(s_Bolt.GetComponent<ProximityAttack3D>(), "attack");
                    Set(member, "attack", bolt);
                    Set(member, "attackRange", 7.5f);
                    CharacterActor3D archer = guard.GetComponent<CharacterActor3D>();
                    Set(archer, "attackMotions.Array.data[0].attack", bolt);
                    Set(archer, "attackMotions.Array.data[0].motion", s_CastMotion);
                }
                guard.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(guard);
                // 射手は奥から、回り込み役は門側から合流する。3人目は中央の退路を狙う。
                float depth = guards[i] switch { Guard.Archer => 9f, Guard.Flank => -4f, _ => 3f };
                Vector3 post = i == 2 ? Vector3.back * 8f : new Vector3(i == 0 ? -6f : 6f, 0, depth);
                guard.transform.SetPositionAndRotation(formation.transform.position + post + s_FeetOffset, s_FacingSouth);
                PrefabUtility.RecordPrefabInstancePropertyModifications(guard.transform);
                team.GetArrayElementAtIndex(i + 1).objectReferenceValue = member;
                arrivals[i] = new EncounterCues3D.CueAction
                {
                    type = EncounterCueActionType.Arrival, arrival = guard, markerSeconds = 1.5f,
                };
            }
            members.ApplyModifiedPropertiesWithoutUndo();
            using SerializedObject presentation = new SerializedObject(cues);
            SerializedProperty events = presentation.FindProperty("cues");
            events.arraySize = split > 0 ? 2 : 1;
            events.GetArrayElementAtIndex(0).boxedValue = new EncounterCues3D.Cue
            {
                label = "番人の増援", trigger = EncounterCueTrigger.BossPhase, phase = 1,
                actions = split > 0 ? arrivals.Take(split).ToArray() : arrivals,
            };
            if (split > 0)
            {
                events.GetArrayElementAtIndex(1).boxedValue = new EncounterCues3D.Cue
                {
                    label = "番人の増援・第二波", trigger = EncounterCueTrigger.BossPhase, phase = 2,
                    actions = arrivals.Skip(split).ToArray(),
                };
            }
            presentation.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
