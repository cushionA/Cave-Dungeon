using Game.Runtime;
using UnityEngine;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static void Waterway(GameObject root, Crossing kind)
        {
            bool drain = kind == Crossing.Lock;
            bool swing = kind == Crossing.Turntable;
            GameObject water = Child(root, "Tide", new(0, drain ? -.2f : -1.5f, 0));
            Part(water, "Surface", Vector3.zero, new(20, .1f, 10), s_Enamel);
            for (int i = -4; i <= 4; i++)
            {
                Part(water, "Current", new(6 * Mathf.Sin(i * 2), .05f, i), new(3 + i % 3, .02f, .08f), Teal);
            }
            GameObject wet = Child(root, "Deep channel");
            FallRecovery3D recovery = wet.AddComponent<FallRecovery3D>();
            Set(recovery, "volume", Zone(wet, "Undertow", new(0, -2, 0), new(20, 3.2f, 10)));
            GameObject barriers = Child(root, "Bank barriers");
            var refuges = new RecoveryPoint3D[2];
            TwoStopMechanism3D drive;
            if (drain)
            {
                WaterLevel3D sluice = root.AddComponent<WaterLevel3D>();
                drive = sluice;
                Set(sluice, "water", water.transform);
                Set(sluice, "drop", 2.2f);
                // 柵を越えても排水・注水中に復帰できるよう、階段が開くまで落水判定を残す。
                wet.transform.SetParent(barriers.transform, false);
                GameObject dry = Child(root, "Spillway");
                for (int i = 0; i < 20; i++)
                {
                    float y = -.2f * Mathf.Min(i + 1, 20 - i);
                    Solid(dry, "Step", new(0, y - .25f, -4.75f + i * .5f), new(20, .5f, .5f), Stone);
                }
                dry.SetActive(false);
                Set(sluice, "secondAccess", dry);
                foreach (int side in new[] { -1, 1 })
                {
                    Solid(root, "Gauge", new(6 * side, .3f, 0), new(.6f, 6, .6f), s_Slate);
                    for (int i = -3; i <= 6; i++)
                    {
                        Part(root, "Tide mark", new(6 * side, .5f * i, 0), new(.65f, .09f, .65f), i == 0 ? Teal : s_Brass);
                    }
                }
            }
            else
            {
                RotatingBridge3D bridge = root.AddComponent<RotatingBridge3D>();
                drive = bridge;
                GameObject hinge = Child(root, "Hinge", new(0, 0, swing ? 0 : -5));
                GameObject span = Child(hinge, "Span", new(0, 0, swing ? 0 : 5));
                BoxCollider deck = Solid(span, "Keel", new(0, -.22f, 0), new(4, .44f, 10), s_Slate);
                for (int i = 0; i < 16; i++)
                {
                    Part(span, "Timber", new(0, -.03f, (i - 7.5f) * .625f), new(4, .1f, .586f), s_Timber);
                }
                foreach (int side in new[] { -1, 1 })
                {
                    Part(span, "Inlay", new(1.8f * side, .02f, 0), new(.16f, .05f, 10), Gold);
                    Part(span, "Spine", new(1.7f * side, -.43f, 0), new(.4f, .24f, 10), s_Brass);
                }
                Vector3 turn = swing ? new(0, -90, 0) : new(90, 0, 0);
                hinge.transform.localRotation = Quaternion.Euler(-turn);
                Set(bridge, "pivot", hinge.transform);
                Set(bridge, "deck", deck);
                Set(bridge, "secondAngles", turn);
            }

            foreach (int side in new[] { -1, 1 })
            {
                RecoveryPoint3D refuge = Child(root, "Quay", new(0, 0, side * 8)).AddComponent<RecoveryPoint3D>();
                Set(refuge, "safeArea", Zone(root, "Stable bank", new(0, .5f, side * 7.5f), new(19, 2, 4)));
                refuges[side == 1 ? 0 : 1] = refuge;
                float width = drain ? 20 : 4.6f;
                float z = side * 5.16f;
                BoxCollider rail = Solid(barriers, "Rail", new(0, .55f, z), new(width, 1.1f, .21f), s_Slate);
                rail.GetComponent<Renderer>().enabled = false;
                Part(barriers, "Crossbar", new(0, .87f, z), new(width, .15f, .2f), s_Timber);
                Part(barriers, "Stop", new(0, .96f, z), new(width, .05f, .22f), Teal);
                int bays = drain ? 8 : 2;
                for (int i = 0; i <= bays; i++)
                {
                    float x = (width - .2f) * ((float)i / bays - .5f);
                    Part(barriers, "Bollard", new(x, .55f, z), new(.22f, 1.1f, .22f), s_Timber);
                    Part(barriers, "Cap", new(x, 1.08f, z), new(.25f, .14f, .25f), s_Brass);
                }
                Winch(root, side, drain ? "水門を切り替える" : swing ? "橋を回す" : "跳ね橋を動かす", drive.Toggle);
            }
            Set(recovery, "fallback", refuges);
            Set(drive, "flagId", drain ? "reach.drained" : "reach.bridged");
            Set(drive, "secondFence", barriers);
            Set(drive, "clearance", Zone(root, "Sweep", new(0, 1, 0),
                new(drain ? 20 : swing ? 11 : 5, drain ? 7 : 20, 11)));
        }

        private static void Ferry(GameObject root)
        {
            Solid(root, "Hold", new(0, -2.7f, 0), new(20, .6f, 10), Stone);
            // 西の細道は残す。北から縄を下ろす前に踏み抜いても南の固定はしごからやり直せる。
            Solid(root, "Towpath", new(-7, -.18f, 0), new(1.8f, .36f, 10), s_Slate);
            Part(root, "Guide", new(-7.8f, .01f, 0), new(.1f, .04f, 10), Gold);
            BoxCollider floor = Solid(root, "Weak span", new(0, -.12f, 0), new(4, .24f, 10), s_Timber);
            floor.GetComponent<Renderer>().enabled = false;
            BreakableSurface3D span = root.AddComponent<BreakableSurface3D>();
            Set(span, "surface", floor);
            GameObject intact = Child(root, "Old planks");
            for (int i = 0; i < 16; i++)
            {
                Part(intact, "Split timber", new(.1f * (i % 3), -.12f, (i - 7.5f) * .625f),
                    new(4 - .15f * (i % 4), .24f, .54f), s_Timber);
            }
            for (int i = 0; i < 5; i++)
            {
                Part(intact, "Rot", new(.42f, .01f, i * 1.23f - 4.3f), new(.12f, .035f, .55f), Red);
            }
            Set(span, "intact", intact);
            Set(span, "collapseOnStep", true);
            Set(span, "delay", 1.6f);
            GameObject warning = Child(root, "Splinters");
            Part(warning, "Crack", new(0, .03f, 0), new(.16f, .05f, 10), Red);
            warning.SetActive(false);
            Set(span, "warning", warning);
            foreach (int side in new[] { -1, 1 })
            {
                Solid(root, "Quay face", new(0, -1.75f, side * 5.25f), new(20, 1.5f, .5f), Stone);
                Solid(root, "Hold wall", new(side * 10.25f, -1.2f, 0), new(.5f, 2.4f, 10), Stone);
                bool rope = side > 0;
                float x = side * 3.5f;
                Ladder3D ladder = Child(root, rope ? "Rope" : "Fixed").AddComponent<Ladder3D>();
                Set(ladder, "bottom", Child(root, "Foot", new(x, -2.4f, side * 4)).AddComponent<NpcInteraction3D>());
                Set(ladder, "top", Child(root, "Landing", new(x, 0, side * 6)).AddComponent<NpcInteraction3D>());
                GameObject steps = Child(root, "Steps", new(x, 0, side * 4.9f));
                for (int i = 0; i < 8; i++)
                {
                    Part(steps, "Rung", new(0, -.3f * i, 0), new(1, .11f, .16f), Gold);
                }
                for (int i = -1; i <= 1; i += 2)
                {
                    Part(steps, "Stile", new(.48f * i, -.8f, 0), new(.1f, 3.2f, .1f), s_Brass);
                }
                Set(ladder, "deployed", steps);
                if (!rope) { continue; }
                GameObject bundle = Child(root, "Bundle", new(x, .2f, 5));
                for (int i = -2; i <= 2; i++)
                {
                    Part(bundle, "Coil", new(.2f * i, 0, 0), new(.18f, .48f, .5f), i % 2 == 0 ? Gold : s_Timber);
                }
                Set(ladder, "rolled", bundle);
                Set(ladder, "flagId", "reach.rope");
                steps.SetActive(false);
            }
        }
    }
}
