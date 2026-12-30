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

        [TestCase(1, 22140, 24820)]
        [TestCase(25, 22140, 24580)]
        [TestCase(49, 23460, 25500)]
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
            Assert.AreEqual(expectedRequired, required);
            Assert.AreEqual(expectedFull, full);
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
            float edge = origin.z;
            foreach (Bounds slab in slabs)
            {
                Assert.That(slab.min.z, Is.EqualTo(edge).Within(.01f), scene.name);
                Assert.That(slab.max.y, Is.EqualTo(0f).Within(.01f), scene.name);
                Assert.IsTrue(slab.min.x < 0 && slab.max.x > 0, scene.name);
                edge = slab.max.z;
            }
            Assert.That(edge, Is.EqualTo(origin.z + k_Length).Within(.01f), scene.name);

            // 門・討伐柵・隣接床の待機柵は解放後の状態とし、騎士の幅を含む移動範囲に固定壁がないか調べる。
            Bounds[] walls = boxes.Where(box => box.GetComponent<ExpeditionStageFloor3D>() == null
                && box.name != "Relay gate" && box.name != "Warden seal" && box.name != "Wait for floor"
                && box.name != "Chapter gate")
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

            using SerializedObject seal = new(roots.Single(root => root.name == "Seal").GetComponent<ExpeditionFlagState3D>());
            FlagConditionSet condition = (FlagConditionSet)seal.FindProperty("conditions").boxedValue;
            string[] keys = levers.Take(2).Select(LeverFlag).ToArray();
            bool Opens(int mask)
            {
                FlagManager flags = new();
                flags.SetGlobalFlag(keys[0], (mask & 1) != 0);
                flags.SetGlobalFlag(keys[1], (mask & 2) != 0);
                return condition.IsMet(flags, scene.path);
            }
            Assert.IsFalse(Opens(0), scene.name);
            Assert.IsTrue(Opens(3), scene.name);
            bool either = index % 4 == 1 || (index > 24 && index % 4 == 3);
            Assert.AreEqual(either, Opens(1), scene.name);
            Assert.AreEqual(either, Opens(2), scene.name);

            // 同じ交差点でも、訪問した台座・宝箱の組み合わせが違えば別の探索状態になる。
            Queue<(Vector2Int cell, int visited, int distance)> queue = new();
            HashSet<(Vector2Int, int)> seen = new();
            queue.Enqueue((Vector2Int.zero, 0, 0));
            int required = -1;
            while (queue.Count > 0)
            {
                (Vector2Int cell, int mask, int distance) = queue.Dequeue();
                if (cell == first) { mask |= 1; }
                if (cell == second) { mask |= 2; }
                if (cell == chest) { mask |= 4; }
                if (!seen.Add((cell, mask))) { continue; }
                if (cell == gate)
                {
                    int total = distance + exit.y - gate.y;
                    if (required < 0 && Opens(mask)) { required = total; }
                    if (mask == 7) { return (required, total); }
                    continue;
                }
                foreach (Vector2Int direction in s_Directions)
                {
                    Vector2Int next = cell + direction * k_Step;
                    if (next.y <= 0 || next.y > gate.y || !slabs[0].Contains(Position(next) - Vector3.up * .1f)) { continue; }
                    if (Clear(cell, next)) { queue.Enqueue((next, mask, distance + k_Step)); }
                }
            }
            throw new AssertionException($"{scene.name} の入口から両台座・宝箱を経由して門まで到達できません。");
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
