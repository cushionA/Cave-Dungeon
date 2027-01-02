using Game.Runtime;
using UnityEngine;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static void Portcullis(GameObject root, bool timed)
        {
            PassageGate3D gate = root.AddComponent<PassageGate3D>();
            GameObject door = Gate("Grille", Vector3.zero, timed ? Gold : Teal);
            door.transform.SetParent(root.transform, false);
            Object.DestroyImmediate(door.GetComponent<BoxCollider>());
            BoxCollider barrier = Child(root, "Barrier").AddComponent<BoxCollider>();
            barrier.gameObject.layer = 6;
            barrier.center = new(0, 3, 0);
            barrier.size = new(20, 6, 1);
            Set(gate, "barrier", barrier);
            Set(gate, "door", door.transform);
            Set(gate, "rise", 6f);
            Set(gate, "passage", Zone(root, "Threshold", new(0, 1, 0), new(20, 4, 2)));
            if (timed)
            {
                Set(gate, "partyRoute", Zone(root, "Approach", new(0, 1, 0), new(20, 4, 20)));
                Set(gate, "allowRestart", true);
                Set(gate, "duration", 4f);
                GameObject[] lights = new GameObject[4];
                Part(root, "Lintel", new(0, 5.6f, 0), new(20, .5f, 1), s_Slate);
                for (int i = 0; i < lights.Length; i++)
                {
                    lights[i] = Child(root, "Countdown", new(1.6f * (i - 1.5f), 5.6f, 0));
                    Part(lights[i], "Hour", Vector3.zero, new(.65f, .65f, 1.15f), Gold, 45);
                    lights[i].SetActive(false);
                }
                Set(gate, "lights", lights);
                Winch(root, -1, "時限門を開く", gate.OpenTemporarily);
                Winch(root, 1, "時限門を開く", gate.OpenTemporarily);
                return;
            }

            Set(gate, "flagId", "reach.freight");
            Winch(root, 1, "荷揚げ門を固定する", gate.LatchOpen);
            // 箱の押し出し許容差（1 cm）より低く、平床と同一面のヒット競合を避ける。
            BoxCollider pad = Solid(root, "Scale", new(-2, -.095f, -3), new(2, .2f, 2), s_Brass);
            GameObject cap = Child(root, "Cap", new(-2, .08f, -3));
            Part(cap, "Plate", Vector3.zero, new(2, .06f, 2), Teal);
            Part(cap, "Weight", new(0, .04f, 0), new(1, .04f, 1), s_Brass);
            PressurePlate3D plate = pad.gameObject.AddComponent<PressurePlate3D>();
            Set(plate, "surface", pad);
            Set(plate, "gate", gate);
            Set(plate, "cap", cap.transform);
            Set(plate, "targets", (int)(MechanismTargets.Knight | MechanismTargets.Summon | MechanismTargets.Crate));
            BoxCollider box = Solid(root, "Ballast", new(-2, .5f, -6.5f), Vector3.one, s_Timber);
            PushCrate3D crate = box.gameObject.AddComponent<PushCrate3D>();
            Set(crate, "limits", Zone(root, "Rails", new(-2, .5f, -4.5f), new(2, 2, 5.5f)));
            foreach (int side in new[] { -1, 1 })
            {
                Part(box.gameObject, "Hoop", new(.33f * side, 0, 0), new(.09f, 1.02f, 1.02f), Teal);
                Part(root, "Rail", new(-2 + side, .01f, -5), new(.08f, .03f, 6), s_Brass);
            }
            Winch(root, -1, "荷箱を元に戻す", crate.ResetPosition, 1);
        }

        private static void Fracture(GameObject root)
        {
            foreach (int side in new[] { -1, 1 })
            {
                Solid(root, "Buttress", new(6 * side, 2.5f, 0), new(8, 5, 1.8f), Stone);
                Part(root, "Coping", new(6 * side, 4.95f, 0), new(8, .36f, 2.2f), s_Slate);
                Part(root, "Footing", new(6 * side, .3f, 0), new(8, .6f, 2.15f), s_Slate);
                Part(root, "Jamb", new(2.32f * side, 2.5f, 0), new(.64f, 5, 2.04f), s_Brass);
            }
            BoxCollider plug = Solid(root, "Plug", new(0, 1.8f, 0), new(4, 3.6f, 1), Stone);
            plug.GetComponent<Renderer>().enabled = false;
            GameObject intact = Child(root, "Fault");
            Part(intact, "Masonry", new(0, 1.8f, 0), new(4, 3.6f, 1), Stone);
            for (int i = 0; i < 4; i++)
            {
                Part(intact, "Vein", new(0, .45f + i * .9f, 0), new(.09f, 1.12f, 1.04f), Gold, i % 2 == 0 ? 31 : -31);
            }
            BreakableSurface3D wall = root.AddComponent<BreakableSurface3D>();
            Set(wall, "surface", plug);
            Set(wall, "intact", intact);
            Set(wall, "allowAttack", true);
            Set(wall, "allowBlast", true);
            Set(wall, "flagId", "reach.breached");
        }

        private static void Hazard(GameObject root, bool marsh)
        {
            // 危険帯の東側は常に乾いた退避路。予告の終了を待たず迂回できる。
            Hazard3D hazard = root.AddComponent<Hazard3D>();
            Set(hazard, "volume", Zone(root, "Exposure", new(-2, .55f, 0), new(16, 1.5f, 4)));
            Set(hazard, "damage", 8);
            Set(hazard, "interval", .75f);
            Part(root, "Verge", new(6, .01f, 0), new(.13f, .03f, 4), Gold);
            GameObject active = Child(root, marsh ? "Brine" : "Fire");
            Set(hazard, "active", active);
            if (marsh)
            {
                Set(hazard, "poison", true);
                Part(active, "Pool", new(-2, .01f, 0), new(16, .03f, 4), s_Enamel);
                for (int i = 0; i < 19; i++)
                {
                    Part(active, "Salt", new(-9.5f + .82f * i, .05f, 1.6f * Mathf.Sin(i * 2)),
                        new(.22f, .16f + i % 3 * .1f, .22f), Red, 30);
                }
                return;
            }
            GameObject warning = Child(root, "Heat");
            Part(root, "Grate", new(-2, .01f, 0), new(16, .04f, 4), s_Slate);
            for (int i = 0; i < 12; i++)
            {
                float x = -9.33f + 1.33f * i;
                Part(warning, "Glow", new(x, .04f, 0), new(.4f, .05f, 4), Gold);
                Part(active, "Jet", new(x, .65f, 0), new(.35f, 1.3f, 4), Red, 12);
            }
            Set(hazard, "warning", warning);
            Set(hazard, "warningSeconds", 1.5f);
            Set(hazard, "activeSeconds", 1f);
            Set(hazard, "restSeconds", 3f);
            active.SetActive(false);
        }
    }
}
