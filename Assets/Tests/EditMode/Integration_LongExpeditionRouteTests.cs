using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class Integration_LongExpeditionRouteTests
    {
        private const int k_Length = 448;
        private const int k_Step = 20;
        private static readonly Vector2Int[] s_Directions =
            { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left };

        [Test]
        public void ExpeditionWind_GalleryShaderCompiles()
        {
            Shader shader = AssetDatabase.LoadAssetAtPath<Shader>("Assets/MyAsset/Data/FieldRoute/Galleries.shader");
            Assert.IsNotNull(shader);
            Assert.IsFalse(ShaderUtil.ShaderHasError(shader), "床に風の道を描画できない");
        }

        [Test]
        public void ExpeditionWind_SteeringFollowsTheBendsAndTheEndsFadeOut()
        {
            for (int index = 1; index <= LongExpeditionRoute.Count; ++index)
            {
                ExpeditionWindPath[] paths = ExpeditionWindPath.ForReach(index);
                Assert.AreEqual(4, paths.Length, "Galleries の描画枠");
                Assert.That(paths.Count(p => p.Length > 0f), Is.GreaterThanOrEqualTo(2), $"Reach{index:00}");
                foreach (ExpeditionWindPath path in paths)
                {
                    if (path.Length == 0f) { continue; }
                    Vector2 forward = path.Direction;
                    Vector2 right = new(forward.y, -forward.x);
                    float crest = Mathf.PI * .5f / path.RadiansPerMetre;
                    Vector2 straight = path.Start + forward * crest;
                    Vector2 centre = straight + right * path.Bend;
                    Assert.That(path.Strength(centre, forward), Is.EqualTo(1f));
                    Assert.That(path.Strength(straight, forward), Is.LessThan(.5f));
                    Assert.Zero(path.Strength(centre, -forward));
                    Assert.Zero(path.Strength(centre, right));
                    Assert.Zero(path.Strength(centre, Vector2.zero));
                    Assert.Zero(path.Strength(centre + right * 4, forward));
                    Assert.Zero(path.Strength(path.Start, forward));
                    Assert.Zero(path.Strength(path.Start + forward * path.Length, forward));
                    Assert.That(path.Strength(path.Start + forward, forward), Is.InRange(.1f, .3f));
                }
            }
        }

        [Test]
        public void ExpeditionChoices_FirstForkOffersTwoApproachesBeforeTheFirstPatrol()
        {
            var choices = new HashSet<int>();
            LongExpeditionRoute.ForEachRoad(1, (x, z, endX, endZ, _) =>
            {
                if (z == 2 && endZ == 2 && x == 0 && endX != 0) { choices.Add(System.Math.Sign(endX)); }
            });
            CollectionAssert.AreEquivalent(new[] { -1, 1 }, choices);
        }

        [TestCase(1, 16180, 20260)]
        [TestCase(25, 16580, 19460)]
        [TestCase(49, 16380, 19860)]
        public void LongExpedition_AuthoredWallsAndRelays_AllowBothRequiredAndFullRoutes(
            int first, int expectedRequired, int expectedFull)
        {
            int required = 0, full = 0;
            for (int index = first; index < first + 24; index++)
            {
                Scene scene = EditorSceneManager.OpenPreviewScene($"Assets/Scenes/LongExpedition/Reach{index:00}.unity");
                try
                {
                    (int through, int survey) = Measure(scene, index);
                    required += through;
                    full += survey;
                }
                finally { EditorSceneManager.ClosePreviewScene(scene); }
            }
            // 各章の南端から章末の仕掛けまで。区画間の接続路を含む格子中心線の長さ。
            Assert.AreEqual((expectedRequired, expectedFull), (required, full));
        }

        private static (int, int) Measure(Scene scene, int index)
        {
            GameObject[] roots = scene.GetRootGameObjects();
            Vector3 origin = Vector3.forward * ((index - 1) * k_Length);
            Vector2Int Cell(Component item)
            {
                Vector3 p = item.transform.position - origin;
                return Vector2Int.RoundToInt(new Vector2(p.x, p.z));
            }
            Vector3 Position(Vector2Int cell) => origin + new Vector3(cell.x, 0, cell.y);

            BoxCollider[] boxes = roots.Select(root => root.GetComponent<BoxCollider>())
                .Where(box => box != null && box.enabled && !box.isTrigger && box.gameObject.activeSelf).ToArray();
            Bounds[] slabs = boxes.Where(box => box.GetComponent<ExpeditionStageFloor3D>() != null)
                .Select(WorldBounds).OrderBy(bounds => bounds.min.z).ToArray();
            // 橋と水路だけに実際の開口がある。床と開口が重なりも欠けもなく全域を覆うこと。
            var span = new Bounds(origin + new Vector3(0, -.5f, 190), new Vector3(220, 1, 380));
            var expected = new List<Bounds> { span,
                new(origin + new Vector3(0, -.5f, 400), new Vector3(24, 1, 40)),
                new(origin + new Vector3(0, -.5f, 434), new Vector3(20, 1, 28)) };
            GameObject cut = roots.SingleOrDefault(root => root.GetComponent<TwoStopMechanism3D>() != null
                || root.GetComponentInChildren<Ladder3D>(true) != null);
            if (cut != null)
            {
                expected.RemoveAt(0);
                Vector3 at = cut.transform.position - origin;
                void Slab(float left, float right, float near, float far)
                {
                    if (left == right) { return; }
                    expected.Add(new Bounds(origin + new Vector3((left + right) / 2, -.5f, (near + far) / 2),
                        new Vector3(right - left, 1, far - near)));
                }
                Slab(-110, 110, 0, at.z - 5);
                Slab(-110, at.x - 10, at.z - 5, at.z + 5);
                Slab(at.x + 10, 110, at.z - 5, at.z + 5);
                Slab(-110, 110, at.z + 5, 380);
            }
            CollectionAssert.AreEquivalent(expected, slabs, scene.name);
            ExpeditionWindPath[] wind = ExpeditionWindPath.ForReach(index);
            VerifyWindClearance(index, wind, slabs, boxes);

            // 門・討伐柵・隣接床の待機柵は解放後の状態とし、騎士の幅を含む移動範囲に固定壁がないか調べる。
            Bounds[] walls = boxes.Where(box => box.GetComponent<ExpeditionStageFloor3D>() == null
                && box.name != "Relay gate" && box.name != "Warden seal" && box.name != "Wait for floor"
                && box.name != "Chapter gate" && box.name != "Sluice" && box.name != "Drawgate")
                .Select(WorldBounds).ToArray();
            bool Clear(Vector2Int a, Vector2Int b)
            {
                Vector2Int delta = b - a;
                Bounds path = new((Position(a) + Position(b)) * .5f + Vector3.up * .86f,
                    new Vector3(Mathf.Abs(delta.x) + .66f, 1.72f, Mathf.Abs(delta.y) + .66f));
                return !walls.Any(path.Intersects);
            }

            // ミニマップと生成済みシーンで、各交差点から進める方向が一致する。
            HashSet<(Vector2Int from, Vector2Int to)> roads = new();
            LongExpeditionRoute.ForEachRoad(index, (x, row, endX, endRow, _) =>
            {
                Vector2Int end = new Vector2Int(endX, endRow);
                Vector2Int step = new Vector2Int(System.Math.Sign(endX - x), System.Math.Sign(endRow - row));
                for (Vector2Int p = new Vector2Int(x, row); p != end; p += step)
                {
                    roads.Add((p, p + step));
                    roads.Add((p + step, p));
                }
            });
            foreach (Vector2Int from in roads.Select(edge => edge.from).Distinct())
            {
                foreach (Vector2Int delta in s_Directions)
                {
                    Vector2Int to = from + delta;
                    if (to.y < 1 || to.y > 18) { continue; }
                    Assert.AreEqual(Clear(from * k_Step, to * k_Step), roads.Contains((from, to)),
                        $"{scene.name} {from} → {to}");
                }
            }

            Vector2Int gate = Cell(boxes.Single(box => box.name == "Relay gate"));
            Lever3D[] levers = roots.SelectMany(root => root.GetComponentsInChildren<Lever3D>(true))
                .Where(item => item.GetComponentInParent<AreaMechanism3D>(true) == null)
                .OrderBy(item => item.transform.position.z).ToArray();
            Vector2Int exit = index % 24 == 0 ? Cell(levers[2]) : new Vector2Int(0, k_Length);
            Assert.IsTrue(Clear(gate, exit), scene.name);
            if (index < 72) { Assert.IsTrue(Clear(exit, new Vector2Int(0, k_Length)), scene.name); }
            if (index == 24 || index == 48)
            {
                // 踏破しないうちに次の区画を解放してしまわないよう、先読みは章の門を越えた位置から。
                BoxCollider passage = boxes.Single(box => box.name == "Chapter gate");
                Assert.Greater(Cell(passage).y, exit.y + 2);
                BoxCollider north = roots.Single(root => root.name.StartsWith("North ") &&
                    root.name.EndsWith($"Reach{index + 1:00}.unity")).GetComponent<BoxCollider>();
                Assert.Greater(WorldBounds(north).min.z, WorldBounds(passage).max.z);
            }
            WorldItemPickup3D cache = roots.SelectMany(root => root.GetComponentsInChildren<WorldItemPickup3D>(true))
                .Single(pickup =>
                {
                    using SerializedObject item = new(pickup);
                    return item.FindProperty("placementId").stringValue == $"long-expedition.{index:00}.cache";
                });
            Vector2Int first = Cell(levers[0]), second = Cell(levers[1]), chest = Cell(cache);

            string[] keys = levers.Take(2).Select(LeverFlag).ToArray();
            FlagConditionSet GateCondition(string key)
            {
                using SerializedObject obj = new(roots.Single(root => root.name == key).GetComponent<ExpeditionFlagState3D>());
                return (FlagConditionSet)obj.FindProperty("conditions").boxedValue;
            }
            FlagConditionSet condition = GateCondition("Seal");
            bool Opens(int mask)
            {
                FlagManager flags = new();
                flags.SetGlobalFlag(keys[0], (mask & 1) != 0);
                flags.SetGlobalFlag(keys[1], (mask & 2) != 0);
                return condition.IsMet(flags, scene.path);
            }
            bool duel = index % 4 == 3;
            Assert.AreEqual(duel, Opens(0), scene.name);
            Assert.IsTrue(Opens(3), scene.name);
            bool either = index % 4 == 1 || duel;
            Assert.AreEqual(either, Opens(1), scene.name);
            Assert.AreEqual(either, Opens(2), scene.name);
            if (duel)
            {
                FlagConditionSet passage = GateCondition("Victory gate");
                FlagManager flags = new();
                flags.SetGlobalFlag(keys[0], true);
                Assert.IsFalse(passage.IsMet(flags, scene.path), scene.name);
                flags.SetGlobalFlag(keys[0], false);
                flags.SetGlobalFlag(keys[1], true);
                Assert.IsTrue(passage.IsMet(flags, scene.path), scene.name);
                flags.SetGlobalFlag(keys[1], false);
                flags.SetLocalFlag(scene.path, "expedition.enemy.defeated.captain", true);
                Assert.IsTrue(passage.IsMet(flags, scene.path), scene.name);
            }

            // レバーから北へ進む時も、北から戻る時も、操作前の柵は通れない。
            Vector2Int sluice = Cell(boxes.Single(box => box.name == "Sluice"));
            Vector2Int drawgate = Cell(boxes.Single(box => box.name == "Drawgate"));
            Assert.AreEqual(first + Vector2Int.up * 10, sluice, scene.name);
            Assert.AreEqual(second + Vector2Int.up * 10, drawgate, scene.name);
            ExpeditionFlagState3D[] shortcuts = roots.Where(root => root.name == "Passage")
                .Select(root => root.GetComponent<ExpeditionFlagState3D>()).OrderBy(item => Cell(item).y).ToArray();
            Assert.AreEqual(2, shortcuts.Length);
            for (int i = 0; i < shortcuts.Length; ++i)
            {
                using SerializedObject state = new(shortcuts[i]);
                GameObject bars = (GameObject)state.FindProperty("activeWhenUnmet").GetArrayElementAtIndex(0).objectReferenceValue;
                Assert.AreEqual(i == 0 ? "Sluice" : "Drawgate", bars.name);
                FlagConditionSet release = (FlagConditionSet)state.FindProperty("conditions").boxedValue;
                FlagManager flags = new();
                flags.SetGlobalFlag(keys[1 - i], true);
                Assert.IsFalse(release.IsMet(flags, scene.path), scene.name);
                flags.SetGlobalFlag(keys[1 - i], false);
                flags.SetGlobalFlag(keys[i], true);
                Assert.IsTrue(release.IsMet(flags, scene.path), scene.name);
            }
            // 同じ交差点でも、訪問した台座・宝箱の組み合わせが違えば別の探索状態になる。
            Queue<(Vector2Int cell, int visited, int distance, bool foundWind)> queue = new();
            HashSet<(Vector2Int, int)> seen = new();
            queue.Enqueue((Vector2Int.zero, 0, 0, false));
            int required = -1;
            while (queue.Count > 0)
            {
                (Vector2Int cell, int mask, int distance, bool foundWind) = queue.Dequeue();
                if (cell == first) { mask |= 1; }
                if (cell == second) { mask |= 2; }
                if (cell == chest) { mask |= 4; }
                if (!seen.Add((cell, mask))) { continue; }
                if (cell == gate)
                {
                    int total = distance + exit.y - gate.y;
                    // 風を探して遠回りしなくても、通常の最短路と全回収路の両方で乗れる。
                    if (required < 0 && Opens(mask))
                    {
                        Assert.IsTrue(foundWind, scene.name + " の開門経路");
                        required = total;
                    }
                    if (mask == 7)
                    {
                        Assert.IsTrue(foundWind, scene.name + " の全回収経路");
                        return (required, total);
                    }
                    continue;
                }
                foreach (Vector2Int direction in s_Directions)
                {
                    Vector2Int next = cell + direction * k_Step;
                    if (next.y <= 0 || next.y > gate.y || !span.Contains(Position(next) - Vector3.up * .1f)) { continue; }
                    Vector2Int mid = (cell + next) / 2;
                    if (mid == sluice && (mask & 1) == 0 || mid == drawgate && (mask & 2) == 0) { continue; }
                    if (!Clear(cell, next)) { continue; }
                    Vector2 point = new(mid.x, origin.z + mid.y);
                    bool onRoute = foundWind || wind.Any(path => path.Strength(point, direction) > 0f);
                    queue.Enqueue((next, mask, distance + k_Step, onRoute));
                }
            }
            throw new AssertionException($"{scene.name} の入口から両台座・宝箱を経由して門まで到達できません。");
        }

        // 閉じた柵、崩れ壁、船着場の開口を含め、風の芯に沿って騎士が通れること。
        private static void VerifyWindClearance(int index, ExpeditionWindPath[] wind, Bounds[] slabs, BoxCollider[] boxes)
        {
            Bounds[] solids = boxes.Where(box => box.GetComponent<ExpeditionStageFloor3D>() == null)
                .Select(WorldBounds).ToArray();
            foreach (ExpeditionWindPath path in wind)
            {
                Vector2 right = new(path.Direction.y, -path.Direction.x);
                for (float d = 0; d < path.Length; d += .5f)
                {
                    Vector2 point = path.Start + path.Direction * d + right * path.Offset(d);
                    Vector3 feet = new(point.x, -.1f, point.y);
                    Bounds body = new(new Vector3(point.x, .86f, point.y), new Vector3(.66f, 1.72f, .66f));
                    if (!slabs.Any(slab => slab.Contains(feet)) || solids.Any(body.Intersects))
                    {
                        Assert.Fail($"Reach{index:00} 風の道に足場がないか障害物がある {feet}");
                    }
                }
            }
        }

        // 保存された壁はすべて直角回転。プレビューシーンの物理同期に依存せず判定する。
        private static Bounds WorldBounds(BoxCollider box)
        {
            Vector3 size = box.transform.TransformVector(box.size);
            return new Bounds(box.transform.TransformPoint(box.center),
                new Vector3(Mathf.Abs(size.x), Mathf.Abs(size.y), Mathf.Abs(size.z)));
        }

        private static string LeverFlag(Lever3D lever)
        {
            using SerializedObject data = new(lever);
            return data.FindProperty("onPulled.m_PersistentCalls.m_Calls.Array.data[0].m_Arguments.m_StringArgument").stringValue;
        }
    }
}
