using System;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static void BuildReach(int index, LongExpeditionRoute r)
        {
            int region = (index - 1) / 4;
            bool boss = index % 4 == 0;
            float z = (index - 1) * k_Length;
            Vector3 At(float x, float depth) => new Vector3(x, 0, z + depth);
            Vector3 Cell(int x, int row) => At(x * LongExpeditionRoute.Step, row * LongExpeditionRoute.Step);
            RegisterFloor(index, region);
            Collider gallery = Floor("Galleries", At(0, 190), 220, 380);
            var (court, crossing) = ReachFloorPlan.Generate(index);
            Collider arena = Floor(court.Name, court.Center, court.Width, court.Depth);
            Floor(crossing.Name, crossing.Center, crossing.Width, crossing.Depth);

            GalleryPaths(index, z);
            PassageLandmarks(index, r, z);

            for (int side = -1; side <= 1; side += 2)
            {
                Block("Threshold", At(9.5f * side, 5) + Vector3.up * 3, new Vector3(1, 6, 10), Stone);
                Block("Court entry", At(9.5f * side, 375) + Vector3.up * 3, new Vector3(1, 6, 10), Stone);
                Block("Flank", At(11 * side, 380) + Vector3.up * 3, new Vector3(4, 6, 1), Stone);
                Block("Flank", At(11 * side, 420) + Vector3.up * 3, new Vector3(4, 6, 1), Stone);
                PlaceCourtWall(index, side, 390, At(side * 12, 390));
                PlaceCourtWall(index, side, 410, At(side * 12, 410));
                Block("Exit rail", At(side * 9.5f, 434) + Vector3.up * 3, new Vector3(1, 6, 28), Stone);
            }
            Place(s_Arrows[0], At(0, 371), Vector3.forward);
            Place(s_Arrows[0], At(0, 425), Vector3.forward);
            GameObject gate = Gate("Relay gate", At(0, 360), Gold);
            GameObject seal = Gate("Warden seal", At(0, 421), Red);
            AddEvents(index, Label(index), At(0, 28), Cell(r.First, 4), Cell(r.Second, 11), Cell(r.Cache, 7), At(0, 354), gate);
            Vector3[] packs =
            {
                Cell(r.A, 3), Cell(r.First, 4) + Vector3.right * Math.Sign(r.A - r.First) * 7,
                Cell(r.B, LongExpeditionRoute.Bend(index)), Cell(r.Cache, 7) + Vector3.right * Math.Sign(r.B - r.Cache) * 7,
                Cell(r.C, 9), Cell(r.Second, 11) + Vector3.right * Math.Sign(r.C - r.Second) * 7,
                Cell(r.D, 14), boss ? Cell(0, 17) : At(0, 400)
            };
            AddCombat(index, packs, At(0, 400), boss ? arena : null, seal);
            AddCrossing(index, gallery);
            Waypoint(index, At(-5, 30));
            AddTrade(index, At(5, 28));
            AddErrand(index, At(0, 28), Cell(r.Cache, 7));

            string current = PathOf(index);
            string previous = index == 1 ? k_Hub : PathOf(index - 1);
            Boundary(z + 9, 18, -1, previous, "", index == 1 ? null : z + .3f);
            if (index > 1) { Boundary(z + 21, 5, 1, current, previous); }
            bool chapterEnd = index % LongExpeditionRoute.ChapterLength == 0;
            if (chapterEnd) { AddFinale(index, At(0, 436)); }
            if (index < LongExpeditionRoute.Count)
            {
                // 章末は仕掛けより先でのみ次の章の到着・転移先を記録する。旧セーブの鐘の位置は維持。
                if (chapterEnd)
                {
                    FlagConditionSet cleared = new(FlagConditionMode.All,
                        new FlagCondition(FlagConditionScope.Global, LongExpeditionRoute.CompletionFlag(index)));
                    GameObject passage = Gate("Chapter gate", At(0, 439), Teal);
                    EventState("Chapter passage", At(0, 439), cleared, 0, "", "", passage);
                }
                float depth = chapterEnd ? 8 : 18;
                Boundary(z + k_Length - depth / 2, depth, 1, PathOf(index + 1), "", z + k_Length - .3f);
                Boundary(z + k_Length - 21, 5, -1, current, PathOf(index + 1));
            }
            else
            {
                Place(s_Walls[region], At(0, k_Length), Vector3.back);
            }
        }

        private static void GalleryPaths(int index, float z)
        {
            Vector3 Cell(int x, int row) => new Vector3(x * LongExpeditionRoute.Step, 0, z + row * LongExpeditionRoute.Step);
            Dictionary<Vector2Int, HashSet<Vector2Int>> corridors = new();
            void Link(Vector2Int from, Vector2Int to)
            {
                if (!corridors.TryGetValue(from, out HashSet<Vector2Int> exits))
                {
                    corridors.Add(from, exits = new HashSet<Vector2Int>());
                }
                exits.Add(to);
            }
            HashSet<(Vector2Int, Vector2Int)> marked = new();
            void Road(int x, int row, int endX, int endRow, int color)
            {
                Vector2Int direction = new Vector2Int(Math.Sign(endX - x), Math.Sign(endRow - row));
                Vector3 heading = new Vector3(direction.x, 0, direction.y);
                Vector2Int next = new Vector2Int(x, row);
                while (next.x != endX || next.y != endRow)
                {
                    Vector2Int here = next;
                    next += direction;
                    Link(here, next);
                    Link(next, here);
                    // 目印は角と分岐に絞る。同じ進行方向に色の異なる案内を重ねない。
                    if ((here.x == x && here.y == row || color != 0) && marked.Add((here, direction)))
                    {
                        Place(s_Arrows[color], Cell(here.x, here.y) + heading * 4, heading);
                    }
                }
            }

            LongExpeditionRoute.ForEachRoad(index, Road);
            Link(new Vector2Int(0, 1), new Vector2Int(0, 0));
            Link(new Vector2Int(0, 18), new Vector2Int(0, 19));
            foreach (KeyValuePair<Vector2Int, HashSet<Vector2Int>> pair in corridors)
            {
                Vector2Int p = pair.Key;
                foreach (Vector2Int delta in new[] { Vector2Int.up, Vector2Int.right, Vector2Int.down, Vector2Int.left })
                {
                    if (pair.Value.Contains(p + delta)) { continue; }
                    Vector3 outwards = new Vector3(delta.x, 0, delta.y);
                    PlaceReachWall(index, p, delta, Cell(p.x, p.y) + outwards * 10);
                }
            }
        }

        private static void Boundary(float z, float depth, int direction, string load, string unload, float? barrier = null)
        {
            GameObject crossing = new GameObject((direction > 0 ? "North " : "South ") + load);
            crossing.transform.position = new Vector3(0, 3, z);
            AreaBoundaryTrigger3D trigger = crossing.AddComponent<AreaBoundaryTrigger3D>();
            BoxCollider volume = crossing.GetComponent<BoxCollider>();
            volume.isTrigger = true;
            volume.size = new Vector3(20, 8, depth);
            Rigidbody body = crossing.GetComponent<Rigidbody>();
            body.isKinematic = true;
            body.useGravity = false;
            Set(trigger, "sceneToLoad", load);
            Set(trigger, "sceneToUnload", unload);
            Set(trigger, "expectedEntryDirection", Vector2.up * direction);
            if (!barrier.HasValue) { return; }
            GameObject stop = new GameObject("Wait for floor");
            stop.transform.position = new Vector3(0, 3, barrier.Value);
            BoxCollider box = stop.AddComponent<BoxCollider>();
            box.size = new Vector3(20, 8, .4f);
            Set(trigger, "passageBarrier", box);
        }

        private static void Waypoint(int index, Vector3 position)
        {
            GameObject post = Place(s_Post, position, Vector3.forward);
            ExpeditionFastTravelPoint3D point = post.GetComponent<ExpeditionFastTravelPoint3D>();
            Set(point, "pointId", Id(index));
        }
    }
}
