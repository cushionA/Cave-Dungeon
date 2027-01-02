using System.Linq;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        // 南門の開戦ラインから7 m。陣の北端と開戦ラインの間に3 mの指示スペースを残す。
        private const float k_DawnSealZ = -32f;

        private const int k_DawnMusterCount = 40;

        private static Vector3 DawnMusterPosition(int index)
        {
            // 中央4列、左右の順。既存20地点の順番と位置を保ち、野営地の施設と門の間に展開する。
            if (index < 16) { return new Vector3(index % 4 * 2 - 3, .04f, -15 - index / 4 * 2); }
            // 両脇の水路を避け、最後の8体は南門の手前に一列で並べる。
            if (index >= 32) { return new Vector3((index - 32) * 2 - 7, .04f, -22.5f); }
            int pair = (index - 16) / 2;
            float x = pair < 4 ? 5f : 7f;
            return new Vector3(index % 2 == 0 ? -x : x, .04f, -15 - pair % 4 * 2);
        }

        private static void AddPurificationCourt(Scene scene)
        {
            CharacterActor3D knight = Find<PlayerCharacterInput3D>(scene).GetComponent<CharacterActor3D>();
            CompanionController3D sister = Find<CompanionController3D>(scene);
            ExpeditionSummonDeployment3D deployment = Find<ExpeditionSummonDeployment3D>(scene);
            Set(Find<ExpeditionSquadManager>(scene), "rules", AssetDatabase.LoadAssetAtPath<ExpeditionSquadRules>(
                k_Kit + "DawnSquadRules.asset"));
            Transform rear = scene.GetRootGameObjects().Single(o => o.name == "Rear").transform;
            rear.position = new Vector3(-7, 3, -24);
            rear.localScale = new Vector3(6, 6, 1);
            GameObject court = new GameObject("South gate - Purification");
            court.transform.position = new Vector3(0, 0, -25);
            Transform Marker(string name, Vector3 position)
            {
                Transform point = new GameObject(name).transform;
                point.SetParent(court.transform, false);
                point.position = position;
                return point;
            }

            // 既存の工兵二枠は元の位置を維持。野営地の南側には騎士が一枠に重なっても出せる余白を取る。
            Set(deployment, "deploymentPoints.Array.size", k_DawnMusterCount + 2);
            for (int i = 0; i < k_DawnMusterCount; i++)
            {
                Set(deployment, $"deploymentPoints.Array.data[{i + 2}]", Marker($"Muster {i + 1}", DawnMusterPosition(i)));
            }

            GameObject Stonework(string name, Vector3 center, Vector3 size, Material material, bool solid = true)
            {
                GameObject part = Block(name, center, size, material, solid);
                part.transform.SetParent(court.transform, true);
                return part;
            }
            Stonework("South gate east", new Vector3(7, 3, -24), new Vector3(6, 6, 1), Stone);
            Stonework("South gate lintel", new Vector3(0, 5, -24), new Vector3(8, 1, 1), Gold);
            Collider floor = Stonework("Court", new Vector3(0, -.5f, -47), new Vector3(32, 1, 46), Stone)
                .GetComponent<Collider>();
            foreach (int side in new[] { -1, 1 })
            {
                Stonework("Outer wall", new Vector3(side * 16, 3, -47), new Vector3(1, 6, 46), s_Slate);
                Stonework("Shoulder", new Vector3(side * 13, 3, -24), new Vector3(6, 6, 1), s_Slate);
                Stonework("Gate posts", new Vector3(side * 4, 2, -23.4f), new Vector3(.5f, 4, .5f), Teal, false);
            }
            Stonework("End wall", new Vector3(0, 3, -70), new Vector3(32, 6, 1), s_Slate);
            Transform plaza = Marker("Purification circle", new Vector3(0, 0, k_DawnSealZ));
            Renderer[] ring = new Renderer[12];
            for (int i = 0; i < ring.Length; i++)
            {
                Quaternion turn = Quaternion.Euler(0, i * 30, 0);
                GameObject tile = Stonework("Circle inlay", plaza.position + turn * new Vector3(0, .01f, 4),
                    new Vector3(1.9f, .02f, .28f), Teal, false);
                tile.transform.rotation = turn;
                tile.transform.SetParent(plaza, true);
                ring[i] = tile.GetComponent<Renderer>();
            }

            // 内側の二重方陣は封印中だけ発光色で見せる。足場、接地、照準の判定には含めない。
            Transform sigil = Marker("Seal lattice", plaza.position);
            sigil.SetParent(plaza, true);
            for (int i = 0; i < 8; i++)
            {
                Quaternion turn = Quaternion.Euler(0, 45 * i, 0);
                GameObject stroke = Stonework("Seal stroke", plaza.position + turn * new Vector3(0, .012f, 2.15f),
                    new Vector3(4.4f, .016f, .12f), Teal, false);
                stroke.transform.rotation = turn;
                stroke.transform.SetParent(sigil, true);
            }

            // 正面の防壁で発生源を隠す。西から肉薄する坂と東から射撃を交わす坂は高さを揃える。
            Stonework("Source screen", new Vector3(0, 3.5f, -55), new Vector3(14, 7, 2), s_Slate);
            Stonework("West return", new Vector3(-6, 3, -57.5f), new Vector3(2, 6, 3), s_Slate);
            Stonework("Source dais", new Vector3(0, 1.2f, -63), new Vector3(10, 2.4f, 6), Stone);
            Stonework("East perch", new Vector3(10, 1.2f, -56), new Vector3(6, 2.4f, 6), Stone);
            Stonework("Archer tower", new Vector3(10, 1.2f, -65), new Vector3(6, 2.4f, 6), s_Slate);
            Stonework("Firing line", new Vector3(10, 2.41f, -58.6f), new Vector3(5.8f, .02f, .28f), Gold, false);
            Stonework("Enemy battlement", new Vector3(10, 2.41f, -62.4f), new Vector3(5.8f, .02f, .28f), Red, false);
            void Ramp(string name, Vector3 centre, float yaw)
            {
                Quaternion rotation = Quaternion.Euler(Mathf.Atan2(2.4f, 8f) * Mathf.Rad2Deg, yaw, 0);
                Stonework(name, centre - rotation * Vector3.up * .25f, new Vector3(5, .5f, Mathf.Sqrt(8 * 8 + 2.4f * 2.4f)),
                    s_Brass).transform.rotation = rotation;
            }
            Ramp("East ascent", new Vector3(10, 1.2f, -49), 0);
            Ramp("West breach", new Vector3(-9, 1.2f, -63), -90);
            // 射線を切って交戦をやめられるのは坂の手前。高台からは中央を見下ろせる。
            Stonework("Ramp cover", new Vector3(12, 1.75f, -44), new Vector3(2, 3.5f, 1), s_Slate);

            TotalWarPurificationEncounter3D battle = court.AddComponent<TotalWarPurificationEncounter3D>();
            EncounterCombat3D combat = court.AddComponent<EncounterCombat3D>();
            DawnPurificationCourt3D gate = court.AddComponent<DawnPurificationCourt3D>();
            Transform formation = Marker("South garrison", Vector3.zero);
            formation.gameObject.SetActive(false);
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Assets/MyAsset/Data/PLACEHOLDER_Enemy3D.prefab");
            CharacterActor3D Enemy(string name, Vector3 point)
            {
                GameObject unit = (GameObject)PrefabUtility.InstantiatePrefab(prefab, formation);
                unit.name = name;
                unit.transform.position = point + .04f * Vector3.up;
                unit.SetActive(true);
                PrefabUtility.RecordPrefabInstancePropertyModifications(unit);
                PrefabUtility.RecordPrefabInstancePropertyModifications(unit.transform);
                return unit.GetComponent<CharacterActor3D>();
            }
            CharacterActor3D source = Enemy("Blight source", new Vector3(0, 2.4f, -63));
            Set(source, "characterInfo", AssetDatabase.LoadAssetAtPath<Game.Core.CharacterInfo>(k_Kit + "BlightSource.asset"));
            // 共通の被弾カプセルを使い、見た目を核に差し替える。上の光柱は目印。
            GameObject body = source.transform.Find("Visual/Body").gameObject;
            body.SetActive(false);
            PrefabUtility.RecordPrefabInstancePropertyModifications(body);
            GameObject crystal = Stonework("Core", source.transform.position + Vector3.up * .9f,
                Vector3.one * .96f, Red, false);
            crystal.transform.SetParent(source.transform, true);
            crystal.transform.localRotation = Quaternion.Euler(35.264f, 0, 45);
            GameObject beacon = Stonework("Blight beacon", new Vector3(0, 5.5f, -63), new Vector3(.2f, 2.7f, .2f), Red, false);
            beacon.transform.SetParent(source.transform, true);
            CharacterActor3D archer = Enemy("Perch archer", new Vector3(10, 2.4f, -65));
            ProximityAttack3D sentry = archer.gameObject.AddComponent<ProximityAttack3D>();
            Set(sentry, "target", knight);
            Set(sentry, "encounter", battle);
            Set(sentry, "activationDistance", 13f);
            Set(sentry, "cooldown", 2.4f);
            Set(sentry, "attack", AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_ExpeditionCaptainBolt3D.asset"));

            CharacterActor3D commander = Enemy("Assault captain", new Vector3(0, 0, -52));
            CharacterActor3D[] assault = new[] { commander, Enemy("West vanguard", new Vector3(-6, 0, -51)),
                Enemy("East vanguard", new Vector3(6, 0, -51)), Enemy("West raider", new Vector3(-9, 0, -48)),
                Enemy("East raider", new Vector3(8, 0, -44)) };
            // 封印中は無効な状態で待機。各波は防壁の左右に現れ、核破壊時には残党と一緒に消える。
            CharacterActor3D[] reserves = new CharacterActor3D[14];
            for (int i = 0; i < reserves.Length; i++)
            {
                int lane = i / 2;
                int side = i % 2 == 0 ? -1 : 1;
                Vector3 point = new Vector3(side * (1.5f + lane % 4 * 1.6f), 0, -53 + lane / 4 * 2);
                CharacterActor3D guard = Enemy($"Seal reserve {i + 1}", point);
                guard.gameObject.SetActive(false);
                PrefabUtility.RecordPrefabInstancePropertyModifications(guard.gameObject);
                reserves[i] = guard;
            }
            Set(combat, "initialCombatants", assault.Concat(reserves).Select(a => a.GetComponent<EncounterCombatant3D>())
                .Append(sister.GetComponent<EncounterCombatant3D>()).ToArray());
            Set(combat, "independentActors", new[] { archer, source });
            Set(sister, "groupCombat", combat);
            Set(combat, "escortRegroupDistance", 4.5f);
            Set(combat, "objective", battle);
            Set(combat, "knight", knight);
            Set(combat, "enemyCommander", commander);
            Set(combat, "defendersPerOrder", 3);
            Set(combat, "obstructionLayers", LayerMask.GetMask("Ground", "Default"));
            Set(battle, "knight", knight);
            Set(battle, "challenge", AssetDatabase.LoadAssetAtPath<ChallengeDefinition>(k_Kit + "DawnPurification.asset"));
            Set(battle, "startAutomatically", false);
            Set(battle, "traits", (int)EncounterTraits.GroupBattle);
            Set(battle, "sourceActor", source);
            Set(battle, "commanderActor", commander);
            Set(battle, "eliteActor", commander);
            Set(battle, "purificationAnchor", plaza);
            Set(battle, "config.victoryKind", (int)TotalWarVictoryKind.SourceDestroyed);
            Set(battle, "contestedRadius", 4f);
            Set(battle, "encounterCombat", combat);
            Set(battle, "routableEnemiesRoot", formation);
            Set(battle, "formationRoot", formation);
            Set(gate, "knight", knight);
            Set(gate, "formation", formation.gameObject);
            Set(gate, "commander", commander);
            Set(gate, "plaza", plaza);
            Set(gate, "floor", floor);
            Set(gate, "reinforcements", reserves);
            Set(gate, "ring", ring);
            Set(gate, "sigil", sigil.gameObject);
            Set(gate, "intact", Teal);
            Set(gate, "broken", Red);
            Set(combat, "alliedCommander", sister.GetComponent<CharacterActor3D>());
            Set(deployment, "encounters", new Object[] { combat });
            Set(Find<ExpeditionHud3D>(scene), "purificationCourt", gate);
        }
    }
}
