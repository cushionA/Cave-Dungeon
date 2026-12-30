using System;
using Game.Core;
using Game.Runtime;
using UnityEditor;
using UnityEngine;

namespace Game.Editor
{
    internal static partial class LongExpeditionBuilder
    {
        // 4区画ごとに床と沿道の様式を替える。仕上げ3は石畳、4は板張り。
        private static readonly (string name, string floor, int finish, Action<GameObject, bool> sculpt)[] s_Regions =
        {
            ("Waterway",   "447280", 3, null),
            ("Kiln",       "895849", 3, null),
            ("Geode",      "586E89", 3, null),
            ("Wind",       "716D82", 3, null),
            ("Archives",   "765741", 3, null),
            ("Belfry",     "7D735D", 3, null),

            ("Strand",     "B7956A", 3, Strand),
            ("Kelp",       "8EC9AC", 4, Kelp),
            ("Drowned",    "41788D", 3, Drowned),
            ("Shipwreck",  "D39872", 4, Shipwreck),
            ("Saltpan",    "B4BEC8", 3, Saltpan),
            ("Lighthouse", "536481", 3, Lighthouse),

            ("Upland",     "749355", 3, Upland),
            ("Aqueduct",   "579B9D", 3, Aqueduct),
            ("Windmill",   "ECC582", 4, Windmill),
            ("Icefall",    "8AB9D6", 3, Icefall),
            ("Orrery",     "8F6D81", 3, Orrery),
            ("Starpath",   "454878", 3, Starpath),
        };
        private static readonly GameObject[] s_Walls = new GameObject[s_Regions.Length];
        private static readonly GameObject[] s_Vistas = new GameObject[s_Regions.Length];
        private static readonly GameObject[] s_Arrows = new GameObject[3];
        private static GameObject s_Post;
        private static Material s_Enamel, s_Cloth, s_Timber;

        private static void RegisterFloor(int index, int region) =>
            RegisterFloor(Id(index), $"Reach{index:00}Floor", region);

        private static void RegisterFloor(string id, string name, int region)
        {
            string path = $"{k_Kit}{name}.mat";
            if (AssetDatabase.LoadAssetAtPath<Material>(path) == null)
            {
                Material floor = new Material(Stone);
                ColorUtility.TryParseHtmlString("#" + s_Regions[region].floor, out Color color);
                floor.SetVector("_Pigment", color);
                floor.SetFloat("_Finish", s_Regions[region].finish);
                AssetDatabase.CreateAsset(floor, path);
            }
            Register(path, $"material/stage/{id}-floor").SetLabel("stage-" + id, true, true);
        }

        private static GameObject Block(string name, Vector3 center, Vector3 size, Material material, bool solid = true)
        {
            GameObject part = GameObject.CreatePrimitive(PrimitiveType.Cube);
            part.name = name;
            part.transform.position = center;
            part.transform.localScale = size;
            part.GetComponent<MeshRenderer>().sharedMaterial = material;
            if (solid) { part.layer = 6; }
            else { UnityEngine.Object.DestroyImmediate(part.GetComponent<BoxCollider>()); }
            return part;
        }

        private static Collider Floor(string name, Vector3 center, int width, int depth)
        {
            GameObject slab = Block(name, center - .5f * Vector3.up, new Vector3(width, 1, depth), Stone);
            slab.AddComponent<ExpeditionStageFloor3D>();
            return slab.GetComponent<BoxCollider>();
        }

        private static GameObject Gate(string name, Vector3 center, Material material)
        {
            GameObject gate = new GameObject(name);
            gate.transform.position = center;
            BoxCollider box = gate.AddComponent<BoxCollider>();
            box.center = new Vector3(0, 3, 0);
            box.size = new Vector3(20, 6, 1);
            gate.layer = 6;
            for (int i = -5; i <= 5; i++)
            {
                Part(gate, "Bar", new Vector3(i * 1.7f, 2.7f, 0), new Vector3(.58f, 5.4f, .6f), s_Slate);
            }
            Part(gate, "Seal", new Vector3(0, 2.3f, 0), new Vector3(19, .25f, .8f), material);
            Part(gate, "Crest", new Vector3(0, 2.3f, 0), new Vector3(1.5f, 1.5f, 1), material, 45);
            return gate;
        }

        private static void Part(GameObject parent, string name, Vector3 center, Vector3 size, Material mat, float roll = 0)
        {
            GameObject model = Block(name, center, size, mat, false);
            model.transform.SetParent(parent.transform, false);
            model.transform.localRotation = Quaternion.Euler(0, 0, roll);
        }

        private static GameObject Place(GameObject prefab, Vector3 position, Vector3 heading)
        {
            GameObject instance = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            instance.transform.SetPositionAndRotation(position, Quaternion.LookRotation(heading));
            PrefabUtility.RecordPrefabInstancePropertyModifications(instance.transform);
            return instance;
        }

        private static GameObject Module(string name, Action<GameObject> construct, GameObject basis = null)
        {
            string path = k_Kit + name + ".prefab";
            GameObject prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            if (prefab != null) { return prefab; }
            GameObject root = basis == null ? new GameObject(name) : (GameObject)PrefabUtility.InstantiatePrefab(basis);
            try
            {
                if (basis != null)
                {
                    root.name = name;
                    PrefabUtility.RecordPrefabInstancePropertyModifications(root);
                }
                construct(root);
                return PrefabUtility.SaveAsPrefabAsset(root, path);
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        private static void PrepareArchitecture(Material enamel, Material cloth, Material timber)
        {
            s_Enamel = enamel;
            s_Cloth = cloth;
            s_Timber = timber;
            GameObject bank = Module("Esplanade", Esplanade);
            for (int i = 0; i < s_Regions.Length; i++)
            {
                string name = s_Regions[i].name;
                Action<GameObject, bool> sculpt = s_Regions[i].sculpt;
                if (sculpt == null)
                {
                    s_Walls[i] = Module(name, root => Wall(root, i));
                    s_Vistas[i] = s_Walls[i];
                    continue;
                }
                s_Walls[i] = Module(name, root => sculpt(root, false), bank);
                s_Vistas[i] = Module(name + "Vista", root => sculpt(root, true), bank);
            }
            Material[] pigments = { Teal, Gold, Red };
            for (int i = 0; i < pigments.Length; i++)
            {
                s_Arrows[i] = Module(new[] { "MainTrail", "RelayTrail", "CacheTrail" }[i], root =>
                {
                    for (int sign = -1; sign <= 1; sign += 2)
                    {
                        GameObject line = Block("Inlay", new Vector3(.64f * sign, .018f, 0), new Vector3(.31f, .03f, 2), pigments[i], false);
                        line.transform.SetParent(root.transform, false);
                        line.transform.localRotation = Quaternion.Euler(0, -45 * sign, 0);
                    }
                    Part(root, "Trail", new Vector3(0, .015f, 5), new Vector3(.14f, .025f, 7), pigments[i]);
                });
            }
            s_Post = Module("Waystone", root =>
            {
                NpcInteraction3D action = root.AddComponent<NpcInteraction3D>();
                Set(action, "interactionType", (int)InteractionType.SavePoint);
                Set(action, "interactionPrompt", "野営地・発見済みの区画へ転移");
                Set(action, "interactionRadius", 2.8f);
                Transform arrival = new GameObject("Arrival").transform;
                arrival.SetParent(root.transform, false);
                arrival.localPosition = new Vector3(5, .04f, 0);
                Set(root.AddComponent<ExpeditionFastTravelPoint3D>(), "arrivalAnchor", arrival);
                Part(root, "Plinth", new Vector3(0, .32f, 0), new Vector3(2, .64f, 2), Stone);
                Part(root, "Beacon", new Vector3(0, 1.9f, 0), new Vector3(1, 1, 1), Teal, 45);
                Part(root, "Shaft", new Vector3(0, 4, 0), new Vector3(.09f, 3, .09f), Teal);
            });
        }

        private static void PlaceReachWall(int index, Vector2Int cell, Vector2Int delta, Vector3 center)
        {
            int region = (index - 1) / 4;
            LongExpeditionRoute r = LongExpeditionRoute.Get(index);
            // 枝道の突き当たりと入口を目印にする。直線部は区画ごとに飾りの並びをずらす。
            bool endpoint = delta.x != 0 && ((cell.x == r.First && cell.y == 4)
                || (cell.x == r.Cache && cell.y == 7) || (cell.x == r.Second && cell.y == 11));
            bool approach = cell.x == 0 && cell.y == 2 && delta.y == 1;
            int bay = delta.x == 0 ? cell.x : cell.y;
            bool accent = endpoint || approach || (bay + index + delta.x + delta.y) % 5 == 0;
            Place(accent ? s_Vistas[region] : s_Walls[region], center, new Vector3(-delta.x, 0, -delta.y));
        }

        private static void PlaceCourtWall(int index, int side, int depth, Vector3 center)
        {
            int region = (index - 1) / 4;
            // 通常の広場では対角に置き、ボスの広場では出口の両脇を飾る。
            int farSide = index % 2 == 0 ? 1 : -1;
            int vistaDepth = index % 4 == 0 || side == farSide ? 410 : 390;
            Place(depth == vistaDepth ? s_Vistas[region] : s_Walls[region], center, Vector3.left * side);
        }

        private static void WallCollider(GameObject root)
        {
            root.layer = 6;
            BoxCollider box = root.AddComponent<BoxCollider>();
            box.center = new Vector3(0, 3, .65f);
            box.size = new Vector3(20, 6, 1.3f);
        }

        private static void Esplanade(GameObject root)
        {
            WallCollider(root);
            Part(root, "Base", new Vector3(0, .44f, .65f), new Vector3(20, .88f, 1.3f), s_Slate);
            Part(root, "Coping", new Vector3(0, .96f, .65f), new Vector3(20, .16f, 1.3f), Stone);
            // 反対側の道の敵と矢印が欄干越しに見えると、直接進めるように見えてしまう。
            Part(root, "Screen", new Vector3(0, 1.81f, .09f), new Vector3(20, 1.54f, .08f), s_Slate);
            for (int side = -1; side <= 1; side += 2)
            {
                Part(root, "Bollard", new Vector3(9.56f * side, 1.3f, .65f), new Vector3(.8f, 2.6f, 1.25f), Stone);
                Part(root, "Cap", new Vector3(9.56f * side, 2.6f, .65f), new Vector3(.88f, .23f, 1.3f), s_Brass);
            }
        }

        private static void Wall(GameObject root, int region)
        {
            WallCollider(root);
            Material light = region % 2 == 0 ? Teal : Gold;
            Part(root, "Dado", new Vector3(0, .55f, .5f), new Vector3(20, 1.1f, 1), Stone);
            Part(root, "Frieze", new Vector3(0, 1.14f, .5f), new Vector3(20, .13f, 1.04f), s_Brass);
            if (region != 3)
            {
                Part(root, "Recess", new Vector3(0, 4.2f, .2f), new Vector3(20, 6.4f, .4f), s_Slate);
                Part(root, "Architrave", new Vector3(0, 6.8f, .5f), new Vector3(20, .6f, 1), Stone);
            }
            for (int i = -1; i <= 1; i++)
            {
                float x = i * 6.6f;
                Part(root, "Pier", new Vector3(x - 2.9f, 3.5f, .65f), new Vector3(.86f, 7, 1.3f), Stone);
                Part(root, "Capital", new Vector3(x - 2.9f, 6, .65f), new Vector3(1.42f, .44f, 1.35f), s_Brass);
                Part(root, "Sconce", new Vector3(x - 2.9f, 2.2f, 1.28f), new Vector3(.22f, .86f, .12f), light);
                switch (region)
                {
                    case 0:
                        Part(root, "Spillway", new Vector3(x, 3.25f, .45f), new Vector3(2, 4.2f, .15f), Stone);
                        Part(root, "Cascade", new Vector3(x, 2.85f, .6f), new Vector3(.5f, 3.35f, .18f), Teal);
                        Part(root, "Channel", new Vector3(x, .04f, 1.65f), new Vector3(6.65f, .08f, 1.2f), Teal);
                        break;
                    case 1:
                        Part(root, "Brazier", new Vector3(x, 2.2f, .5f), new Vector3(3, 2, .17f), Red);
                        for (int j = -2; j <= 2; j++)
                            Part(root, "Grate", new Vector3(x + .5f * j, 2.1f, .67f), new Vector3(.2f, 1.6f, .15f), Gold);
                        Part(root, "Hood", new Vector3(x, 3.65f, .67f), new Vector3(4, .8f, .87f), Stone);
                        break;
                    case 2:
                        for (int j = -1; j <= 1; j++)
                        {
                            float h = j == 0 ? 3.7f : 2;
                            Part(root, "Quartz", new Vector3(x + j, 1.3f + h / 2, .95f), new Vector3(.65f, h, .62f), j == i ? Gold : Teal, -18 * j);
                        }
                        break;
                    case 3:
                        Part(root, "Lintel", new Vector3(x, 6.6f, .45f), new Vector3(6.65f, .44f, .7f), Stone);
                        Part(root, "Pennant", new Vector3(x - 1, 4.9f, .56f), new Vector3(1.5f, 3.2f, .08f), Red);
                        Part(root, "Sigil", new Vector3(x - 1, 4.6f, .65f), new Vector3(.61f, .61f, .09f), Gold, 45);
                        break;
                    case 4:
                        for (int j = 0; j < 4; j++)
                        {
                            Part(root, "Stack", new Vector3(x, 1.8f + j, .55f), new Vector3(4.8f, .7f, .31f), j == 2 ? Red : Stone);
                            Part(root, "Shelf", new Vector3(x, 1.34f + j, .8f), new Vector3(5, .12f, .48f), s_Brass);
                        }
                        break;
                    default:
                        for (int j = -1; j <= 1; j++)
                        {
                            float h = j == 0 ? 4.4f : 3.3f;
                            Part(root, "Lancet", new Vector3(x + j, 1.6f + h / 2, .5f), new Vector3(.64f, h, .08f), j == 0 ? Gold : Red);
                        }
                        Part(root, "Rose", new Vector3(x, 4, .88f), new Vector3(1.3f, 1.3f, .25f), s_Brass, 45);
                        break;
                }
            }
        }
    }
}
