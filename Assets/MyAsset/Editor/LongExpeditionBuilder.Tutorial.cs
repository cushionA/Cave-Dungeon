using Game.Runtime;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        private static void BuildTutorial()
        {
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            RegisterFloor("training", "TrainingFloor", 0);
            Floor("Practice court", new Vector3(0, 0, -80), 20, 80);
            Block("Rear parapet", new Vector3(0, 3, -119.7f), new Vector3(20, 6, .6f), s_Slate);
            for (int side = -1; side <= 1; side += 2)
            {
                // 両端に遠征隊の旗、剣の稽古場の両脇に水路を配する。
                for (int i = 0; i < 4; i++)
                {
                    GameObject wall = s_Walls[i == 0 || i == 3 ? 3 : 0];
                    Place(wall, new Vector3(10 * side, 0, -110 + i * 20), Vector3.left * side);
                }
                foreach (int z in new[] { -100, -60 })
                {
                    Block("Parade stripe", new Vector3(2.8f * side, .012f, z),
                        new Vector3(.11f, .024f, 30), s_Brass, false);
                }
            }
            foreach (int z in new[] { -110, -100, -74, -64 })
            {
                Place(s_Arrows[0], new Vector3(0, 0, z), Vector3.forward);
            }
            // 正面を向いたままでも画面左に省略用の金の矢印が見える位置。
            GameObject shortcut = Place(s_Arrows[1], new Vector3(-2.2f, 0, -113), Vector3.left);
            shortcut.transform.localScale = new Vector3(.75f, 1, .32f);
            PrefabUtility.RecordPrefabInstancePropertyModifications(shortcut.transform);
            BuildDepartureGate();

            ExpeditionTutorialCourse3D course = new GameObject("Course").AddComponent<ExpeditionTutorialCourse3D>();
            Set(course, "skip", TrainingLever(-5, -113, "Skip training", "訓練を省いて野営地へ"));
            Set(course, "finish", TrainingLever(0, -49, "Finish training", "野営地へ出発"));
            Set(course, "target", BuildPracticeTarget(new Vector3(0, 0, -80)));
            Save(scene, k_Tutorial);
        }

        private static Lever3D TrainingLever(float x, float z, string name, string prompt)
        {
            GameObject station = EventInstance(k_RelayPath, new Vector3(x, 0, z));
            Lever3D lever = station.GetComponentInChildren<Lever3D>();
            lever.gameObject.name = name;
            PrefabUtility.RecordPrefabInstancePropertyModifications(lever.gameObject);
            Set(lever, "showControl", true);
            Set(lever.GetComponent<NpcInteraction3D>(), "interactionPrompt", prompt);
            return lever;
        }

        private static ExplosiveProp3D BuildPracticeTarget(Vector3 point)
        {
            for (int i = 0; i < 12; i++)
            {
                Quaternion angle = Quaternion.Euler(0, i * 30, 0);
                Vector3 center = point + angle * new Vector3(0, .018f, 4);
                Block("Sparring circle", center, new Vector3(1.98f, .036f, .16f),
                    i % 3 == 0 ? Gold : s_Brass, false).transform.rotation = angle;
            }
            ExplosiveProp3D target = Charge(point);
            Set(target, "blastRadius", 1f);
            Set(target, "blastDamage", 1);
            // 的の紋も樽と一緒に消す。攻撃判定は本編と同じコライダーだけに持たせる。
            Part(target.gameObject, "Target face", new Vector3(0, .75f, -.66f), new Vector3(.8f, .8f, .06f), s_Cloth, 45);
            Part(target.gameObject, "Inner ring", new Vector3(0, .75f, -.7f), new Vector3(.53f, .53f, .06f), Red, 45);
            Part(target.gameObject, "Bullseye", new Vector3(0, .75f, -.74f), new Vector3(.27f, .27f, .06f), Gold, 45);
            return target;
        }

        private static void BuildDepartureGate()
        {
            GameObject gate = new GameObject("Sunrise gate");
            gate.transform.SetPositionAndRotation(new Vector3(0, 0, -40), Quaternion.Euler(0, 180, 0));
            WallCollider(gate);
            Relief(gate, "Curtain wall", s_Slate, 0, 3.8f, 20, 7.6f, layer: 0);
            for (int side = -1; side <= 1; side += 2)
            {
                Relief(gate, "Oak door", s_Timber, side * 1.95f, 2.28f, 3.82f, 4.56f);
                Relief(gate, "Door brace", s_Brass, side * 1.95f, 2.28f, 5f, .22f, side * 47, 2);
                Relief(gate, "Latch", Gold, side * .62f, 2.2f, .48f, .48f, 45, 3);
                Relief(gate, "Jamb", Stone, side * 4.52f, 3.6f, 1.25f, 7.2f, layer: 2);
                Relief(gate, "Capital", s_Brass, side * 4.52f, 6.9f, 1.85f, .5f, layer: 3);
                Relief(gate, "Standard", Red, side * 7.37f, 4.48f, 2.45f, 5.25f);
                Relief(gate, "Sword", s_Cloth, side * 7.37f, 4.3f, .28f, 3.3f, layer: 2);
                Relief(gate, "Guard", Gold, side * 7.37f, 5.15f, 1.58f, .24f, layer: 3);
            }
            Relief(gate, "Lintel", Stone, 0, 4.86f, 10.5f, .6f, layer: 3);
            Relief(gate, "Dawn", Gold, 0, 5.8f, 1.68f, 1.68f, 45, 2);
            for (int ray = -3; ray <= 3; ray++)
            {
                int roll = ray * 25;
                Vector3 offset = Quaternion.Euler(0, 0, roll) * (Vector3.up * 1.95f);
                Relief(gate, "Sunbeam", Gold, offset.x, 5.8f + offset.y, .17f, 1.16f, roll, 2);
            }
        }
    }
}
