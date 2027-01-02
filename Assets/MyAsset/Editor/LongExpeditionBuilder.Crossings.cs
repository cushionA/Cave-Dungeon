using System;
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
        private enum Crossing { None, Lock, Drawbridge, Ferry, Turntable, Furnace, Freight, Ambush, Fracture, Marsh, Race }

        private static Crossing CrossingAt(int index) => index switch
        {
            1 or 28 or 34 or 53 => Crossing.Lock,
            2 or 26 or 40 or 63 => Crossing.Drawbridge,
            3 or 14 or 37 or 46 or 61 or 69 => Crossing.Ferry,
            4 or 30 or 57 or 65 => Crossing.Turntable,
            5 or 8 or 44 or 59 => Crossing.Furnace,
            6 or 32 or 43 or 58 => Crossing.Freight,
            7 or 31 or 55 or 67 => Crossing.Ambush,
            9 or 19 or 38 or 47 or 71 => Crossing.Fracture,
            10 or 29 or 41 or 54 => Crossing.Marsh,
            16 or 23 or 35 or 52 or 66 => Crossing.Race,
            _ => Crossing.None
        };

        // 操作盤を過ぎた枝道に置く。本路の迂回、通行許可、既存の保存キーは変えない。
        private static void AddCrossing(int index, Collider gallery)
        {
            Crossing kind = CrossingAt(index);
            if (kind == Crossing.None) { return; }
            LongExpeditionRoute route = LongExpeditionRoute.Get(index);
            bool late = index is 19 or 23 or 26 or 32 or 34 or 41 or 44 or 46 or 52 or 54 or 57 or 61 or 63 or 65 or 69 or 71;
            int x = (late ? route.Second : route.First) * LongExpeditionRoute.Step;
            int depth = late ? 290 : 110;
            int start = (index - 1) * k_Length;
            Vector3 at = new(x, 0, start + depth);
            if (kind == Crossing.Ambush) { at = new Vector3(0, 0, start + 89); }
            GameObject module = Module("Reach" + kind, root => BuildCrossing(root, kind));
            GameObject instance = Place(module, at, Vector3.forward);
            if (kind == Crossing.Ambush)
            {
                AreaEntry3D trigger = instance.GetComponent<AreaEntry3D>();
                using SerializedObject spawner = new(Find<OrdinaryEnemySpawner3D>(gallery.gameObject.scene));
                SerializedProperty points = spawner.FindProperty("spawnPoints");
                for (int n = 0; n < points.arraySize; n++)
                {
                    SerializedProperty point = points.GetArrayElementAtIndex(n);
                    if (point.FindPropertyRelative("id").stringValue.StartsWith("patrol-03", StringComparison.Ordinal))
                    {
                        point.FindPropertyRelative("entry").objectReferenceValue = trigger;
                    }
                }
                spawner.ApplyModifiedPropertiesWithoutUndo();
            }
            if (kind is not (Crossing.Lock or Crossing.Drawbridge or Crossing.Turntable or Crossing.Ferry)) { return; }

            // 開口は通路幅の20 m × 前後10 m。広場側の床は追跡・戦闘の基準なので名前も参照も残す。
            int north = depth + 5, south = depth - 5;
            gallery.transform.position = new Vector3(0, -.5f, start + (north + 380) * .5f);
            gallery.transform.localScale = new Vector3(220, 1, 380 - north);
            Floor("South quay", new Vector3(0, 0, start + south * .5f), 220, south);
            if (x > -100) { Floor("West quay", at + Vector3.left * (60 + x * .5f), 100 + x, 10); }
            if (x < 100) { Floor("East quay", at + Vector3.right * (60 - x * .5f), 100 - x, 10); }
        }

        private static GameObject Child(GameObject parent, string name, Vector3 local = default)
        {
            GameObject child = new(name);
            child.transform.SetParent(parent.transform, false);
            child.transform.localPosition = local;
            return child;
        }

        private static BoxCollider Zone(GameObject parent, string name, Vector3 center, Vector3 size)
        {
            BoxCollider zone = Child(parent, name, center).AddComponent<BoxCollider>();
            zone.size = size;
            zone.isTrigger = true;
            return zone;
        }

        private static BoxCollider Solid(GameObject parent, string name, Vector3 center, Vector3 size, Material material)
        {
            GameObject block = Block(name, center, size, material);
            block.transform.SetParent(parent.transform, false);
            return block.GetComponent<BoxCollider>();
        }

        private static void Winch(GameObject root, int side, string prompt, UnityAction use, float x = 2.6f)
        {
            GameObject stand = Child(root, side < 0 ? "South winch" : "North winch", new(x, 0, side * (root.GetComponent<TwoStopMechanism3D>() != null ? 10.5f : 7.6f)));
            Lever3D lever = stand.AddComponent<Lever3D>();
            NpcInteraction3D control = stand.GetComponent<NpcInteraction3D>();
            Set(control, "interactionType", (int)InteractionType.Switch);
            Set(control, "interactionPrompt", prompt);
            Set(control, "interactionRadius", 2f);
            Set(lever, "showControl", true);
            UnityEventTools.AddPersistentListener(lever.OnPulled, use);
            Part(stand, "Plinth", new(0, .25f, 0), new(1, .5f, 1), s_Slate);
            Part(stand, "Rim", new(0, .55f, 0), new(1.04f, .12f, 1.04f), s_Brass);
            Part(stand, "Spindle", new(0, .95f, 0), new(.2f, 1, .2f), s_Timber);
            // 進行用の金の菱形、転移台の青緑の菱形と、往復操作のできる輪を形で区別する。
            for (int i = 0; i < 8; i++)
            {
                float angle = i * 45;
                Vector3 rim = Quaternion.Euler(0, 0, angle) * (Vector3.up * .51f);
                Part(stand, "Wheel", new Vector3(0, 1.4f, 0) + rim, new(.47f, .13f, .17f), Teal, angle);
            }
            for (int i = 0; i < 4; i++)
            {
                Part(stand, "Spoke", new(0, 1.4f, 0), new(.08f, 1.4f, .14f), s_Brass, i * 45);
            }
            Part(stand, "Hub", new(0, 1.4f, 0), new(.36f, .36f, .28f), Gold, 45);
        }

        private static void BuildCrossing(GameObject root, Crossing kind)
        {
            switch (kind)
            {
                case Crossing.Lock:
                case Crossing.Drawbridge:
                case Crossing.Turntable:
                    Waterway(root, kind);
                    break;
                case Crossing.Ferry: Ferry(root); break;
                case Crossing.Furnace:
                case Crossing.Marsh: Hazard(root, kind == Crossing.Marsh); break;
                case Crossing.Fracture: Fracture(root); break;
                case Crossing.Race:
                case Crossing.Freight: Portcullis(root, kind == Crossing.Race); break;
                case Crossing.Ambush:
                    AreaEntry3D entry = root.AddComponent<AreaEntry3D>();
                    Set(entry, "volume", Zone(root, "Trip line", new(0, 1, 0), new(20, 4, 3)));
                    Set(entry, "direction", (int)EntryDirection3D.FromBack);
                    Set(entry, "once", true);
                    Set(entry, "flagId", "reach.sentries");
                    for (int i = -1; i <= 1; i++)
                    {
                        Part(root, "Fletching", new(1 + i, .55f, i * .5f), new(.1f, .42f, .15f), Red, -25);
                        Part(root, "Shaft", new(.84f + i, .22f, i * .5f), new(.06f, .65f, .06f), s_Timber, -25);
                    }
                    break;
            }
        }
    }
}
