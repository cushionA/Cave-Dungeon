#if UNITY_EDITOR
using Game.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.Events;

namespace Game.Runtime
{
    /// <summary>遠征デバッグで dock を選んだ Play 中だけ作成する、実際に歩ける配置例。</summary>
    internal sealed class DockMechanismSample3D : MonoBehaviour
    {
        private static readonly Color s_Timber = new(.49f, .30f, .17f);
        private static readonly Color s_Stone = new(.28f, .35f, .38f);
        private static readonly Color s_Gold = new(1f, .65f, .06f);
        private static readonly Color s_Sea = new(.08f, .39f, .58f);
        private Material _material;
        private AudioClip _cue;

        internal void Build(CharacterActor3D marksman, AudioClip cue)
        {
            _material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            _cue = cue;
            Floor("Pier", 0, 0, 0, 52, 8);
            Floor("Far bank", 0, 0, 15, 52, 6);
            Block("Sea", new(0, -2.6f, 8), new(60, .1f, 8), s_Sea, false);
            Beacon(1.8f, 0, 2);
            Beacon(-2, 0, 14);
            FallRecovery3D sea = Node("Water recovery").AddComponent<FallRecovery3D>();
            RecoveryPoint3D home = Node("Return to amber beacon", new(0, 0, 0)).AddComponent<RecoveryPoint3D>();
            Set(home, "safeArea", Zone("Landing area", new(0, 0, 0), new(52, 1, 8)));
            Set(sea, "volume", Zone("Water", new(0, -5, 0), new(90, 4, 70)), "fallback", new[] { home });
            Approach(marksman);
            Bridge(-21, true);
            Bridge(-11, false);
            Sluice();
            LowerDeck();
            Gates();
            Traps();
            gameObject.SetActive(true);
            Physics.SyncTransforms();
        }

        private AudioSource SoundAt(GameObject source)
        {
            AudioSource signal = source.AddComponent<AudioSource>();
            signal.playOnAwake = false;
            signal.clip = _cue;
            signal.spatialBlend = 1f;
            signal.rolloffMode = AudioRolloffMode.Linear;
            signal.minDistance = 4f;
            signal.maxDistance = 15f;
            ExpeditionAudioChannelSource.Bind(signal, ExpeditionAudioChannel.SoundEffects);
            return signal;
        }

        private void OnDestroy()
        {
            if (_material != null) { Destroy(_material); }
        }

        private void Approach(CharacterActor3D marksman)
        {
            Floor("Stern", 0, 0, 8, 2.5f, 8);
            Floor("West gangway", -5, 0, 8, 2, 8);
            for (int i = 0; i < 3; i++)
            {
                Vector3 at = new(-.8f + .72f * i, .3f, 3.5f + i * .2f);
                Block("Embedded arrow", at, new(.045f, .84f, .045f), s_Timber, false).transform.localRotation
                    = Quaternion.Euler(38, 0, -12);
                Block("Fletching", at + new Vector3(.04f, .26f, .23f), new(.13f, .14f, .09f), Color.red, false);
            }
            AreaEntry3D entry = Node("Stern approach").AddComponent<AreaEntry3D>();
            Set(entry, "volume", Zone("Entry", new(0, 1, 6), new(2.6f, 3, 2)),
                "direction", (int)EntryDirection3D.FromBack, "once", true, "flagId", "dock.stern");
            entry.OnEnter.AddListener(SoundAt(entry.gameObject).Play);
            CharacterActor3D template = Instantiate(marksman, transform);
            template.gameObject.SetActive(false);
            template.name = "Archer template";
            EncounterCombatant3D source = template.GetComponent<EncounterCombatant3D>();
            using SerializedObject settings = new(source);
            ProximityAttack3D attack = template.gameObject.AddComponent<ProximityAttack3D>();
            Set(attack, "attack", settings.FindProperty("attack").objectReferenceValue, "activationDistance", 10f);
            OrdinaryEnemySpawner3D spawner = Node("Stern ambush").AddComponent<OrdinaryEnemySpawner3D>();
            Transform post = Node("Archer post", new(0, .04f, 13)).transform;
            post.localRotation = Quaternion.Euler(0, 180, 0);
            using SerializedObject data = new(spawner);
            SerializedProperty points = data.FindProperty("spawnPoints");
            points.arraySize = 1;
            SerializedProperty point = points.GetArrayElementAtIndex(0);
            point.FindPropertyRelative("id").stringValue = "dock.archer";
            point.FindPropertyRelative("pose").objectReferenceValue = post;
            point.FindPropertyRelative("entry").objectReferenceValue = entry;
            point.FindPropertyRelative("prefab").objectReferenceValue = template;
            point.FindPropertyRelative("activateRange").floatValue = 12f;
            data.ApplyModifiedPropertiesWithoutUndo();
        }

        private void Bridge(float x, bool swing)
        {
            Transform pivot = Node("Hinge", new(x, 0, swing ? 8 : 4)).transform;
            BoxCollider deck = Floor("Bridge deck", x, 0, 8, 2.4f, 8);
            deck.transform.SetParent(pivot, true);
            RotatingBridge3D bridge = pivot.gameObject.AddComponent<RotatingBridge3D>();
            GameObject ends = Node("North and south rails");
            GameObject sides = Node("East and west rails");
            foreach (int sign in new[] { -1, 1 })
            {
                Block("Rail", new(x, .65f, 8 + sign * 4.1f), new(2.6f, 1.3f, .2f), Color.red)
                    .transform.SetParent(ends.transform, true);
                if (swing)
                {
                    Floor("Side landing", x + sign * 5.5f, 0, 8, 3, 4);
                    Floor("Side gangway", x + sign * 5.5f, 0, 8 + sign * 3, 3, 2);
                    Block("Rail", new(x + sign * 4.1f, .65f, 8), new(.2f, 1.3f, 2.6f), Color.red)
                        .transform.SetParent(sides.transform, true);
                    Lever("橋を回す", x + sign * 6, 8, bridge.Toggle);
                }
                Lever(swing ? "橋を回す" : "跳ね橋を動かす", x + 1.7f, 8 + sign * 5, bridge.Toggle);
            }
            Set(bridge, "pivot", pivot, "deck", deck, "firstFence", ends, "secondFence", sides,
                "clearance", Zone("Bridge sweep", new(x, 1, 8), new(swing ? 8.7f : 2.8f, 4, 8.7f)),
                "secondAngles", swing ? new Vector3(0, 90, 0) : new Vector3(-90, 0, 0),
                "flagId", swing ? "dock.swing" : "dock.raised");
            Beacon(x - 1.7f, 0, 13);
        }

        private void Sluice()
        {
            WaterLevel3D water = Node("Tide gate").AddComponent<WaterLevel3D>();
            GameObject surface = Block("Waterline", new(7, -.15f, 8), new(4, .1f, 8), s_Sea, false);
            GameObject wet = Node("Flooded passage");
            GameObject dry = Node("Stairs");
            FallRecovery3D recovery = wet.AddComponent<FallRecovery3D>();
            Set(recovery, "volume", Zone("Deep water", new(7, -1.3f, 8), new(4, 2.4f, 8)),
                "fallback", new[] { Node("Upper refuge", new(7, 0, 2)).AddComponent<RecoveryPoint3D>() });
            for (int i = 0; i < 16; i++)
            {
                float y = -.2f * Mathf.Min(i + 1, 16 - i);
                Floor("Step", 7, y, 4.25f + .5f * i, 4, .5f).transform.SetParent(dry.transform, true);
            }
            Block("Tide post", new(9, 0, 8), new(.3f, 5, .3f), s_Timber);
            Block("High water mark", new(9, -.1f, 8), new(.34f, .16f, .34f), s_Gold, false);
            Set(water, "water", surface.transform, "drop", 2f, "firstAccess", wet, "secondAccess", dry,
                "clearance", Zone("Waterway", new(7, -.5f, 8), new(4.2f, 5, 8.3f)), "flagId", "dock.drained",
                "secondFence", Rails());
            Lever("水門を切り替える", 8, 3, water.Toggle);
            Lever("水門を切り替える", 8, 13, water.Toggle);

            GameObject Rails()
            {
                GameObject rails = Node("Sluice fences");
                foreach (int z in new[] { 4, 12 })
                {
                    Block("Flood barrier", new(7, .55f, z), new(4, 1.1f, .15f), s_Sea).transform.SetParent(rails.transform, true);
                }
                return rails;
            }
        }

        private void LowerDeck()
        {
            Floor("Hold", 18, -2, 8, 10, 9);
            GameObject plank = Block("Planks", new(18, -.1f, 6), new(4, .2f, 4), s_Timber);
            BreakableSurface3D deck = plank.AddComponent<BreakableSurface3D>();
            GameObject intact = Block("Deck boards", new(18, -.09f, 6), new(4, .2f, 4), s_Timber, false);
            plank.GetComponent<Renderer>().enabled = false;
            Set(deck, "surface", plank.GetComponent<BoxCollider>(), "intact", intact, "collapseOnStep", true,
                "delay", 1.3f, "warning", Block("Split", new(18, .03f, 6), new(.16f, .04f, 4), Color.red, false));
            GameObject wall = Block("Cracked wall", new(20, -.5f, 8), new(.35f, 3, 8), s_Stone);
            wall.GetComponent<Renderer>().enabled = false;
            GameObject masonry = Node("Masonry");
            Block("Wall", wall.transform.localPosition, wall.transform.localScale, s_Stone, false)
                .transform.SetParent(masonry.transform, true);
            GameObject crack = Block("Crack", new(19.8f, -.6f, 8), new(.08f, 2.4f, .12f), s_Gold, false);
            crack.transform.localRotation = Quaternion.Euler(24, 0, 0);
            crack.transform.SetParent(masonry.transform, true);
            Set(wall.AddComponent<BreakableSurface3D>(), "surface", wall.GetComponent<BoxCollider>(),
                "intact", masonry, "allowAttack", true, "allowBlast", true, "flagId", "dock.wall");
            Ladder(false, 15, 5, 3);
            Ladder(true, 17, 11, 13);
            Beacon(17, 0, 14);
        }

        private void Ladder(bool rope, float x, float near, float far)
        {
            Ladder3D ladder = Node(rope ? "Rope ladder" : "Fixed ladder").AddComponent<Ladder3D>();
            NpcInteraction3D bottom = Node(rope ? "Rope bottom" : "Fixed ladder bottom", new(x, -2, near)).AddComponent<NpcInteraction3D>();
            NpcInteraction3D top = Node("Landing", new(x, 0, far)).AddComponent<NpcInteraction3D>();
            float z = (near + far) * .5f;
            GameObject steps = Node("Rungs");
            for (int i = 0; i < 6; i++)
            {
                Block("Rung", new(x, -.3f - i * .3f, z), new(1, .08f, .16f), s_Gold, false)
                    .transform.SetParent(steps.transform, true);
            }
            foreach (float side in new[] { -.45f, .45f })
            {
                Block("Upright", new(x + side, -.8f, z), new(.1f, 2.4f, .1f), s_Timber, false)
                    .transform.SetParent(steps.transform, true);
            }
            Set(ladder, "top", top, "bottom", bottom, "deployed", steps);
            if (rope)
            {
                Set(ladder, "flagId", "dock.rope", "rolled", Block("Bundle", new(x, .2f, z), new(1, .4f, .5f), s_Gold, false));
            }
        }

        private void Gates()
        {
            Floor("Warehouse entrance", -8, 0, -6, 8, 4);
            Floor("Warehouse left", -11, 0, -9, 2, 2);
            Floor("Warehouse right", -6, 0, -9, 4, 2);
            Floor("Warehouse back", -8, 0, -13, 8, 6);
            Floor("Race", 3, 0, -10, 6, 12);
            PassageGate3D hold = Gate(-8, 8);
            PassageGate3D race = Gate(3, 6);
            Lever("門を固定する", -7, -14, hold.LatchOpen);
            Lever("時限門を開く", 3, -4, race.OpenTemporarily);
            Lever("時限門を開く", 3, -14, race.OpenTemporarily);
            BoxCollider pad = Floor("Pressure plate", -9, 0, -9, 2, 2);
            GameObject cap = Block("Switch cap", new(-9, .08f, -9), new(2, .08f, 2), s_Gold, false);
            PressurePlate3D plate = pad.gameObject.AddComponent<PressurePlate3D>();
            Set(plate, "surface", pad, "targets", (int)(MechanismTargets.Knight | MechanismTargets.Summon
                | MechanismTargets.Crate), "gate", hold, "cap", cap.transform);
            AudioSource click = SoundAt(plate.gameObject);
            plate.OnPressed.AddListener(click.Play);
            plate.OnReleased.AddListener(click.Play);
            BoxCollider box = Block("Movable crate", new(-9, .5f, -6), Vector3.one, s_Timber).GetComponent<BoxCollider>();
            PushCrate3D crate = box.gameObject.AddComponent<PushCrate3D>();
            Set(crate, "limits", Zone("Cargo lane", new(-8, 1, -7), new(7, 3, 7)));
            for (int i = -1; i <= 1; i += 2)
            {
                Block("Gold band", new(-9 + i * .31f, .5f, -6), new(.09f, 1.02f, 1.02f), s_Gold, false)
                    .transform.SetParent(box.transform, true);
            }
            Lever("荷箱を元に戻す", -5, -5, crate.ResetPosition);
            // 箱は射線を遮る高さを維持し、左端に押すと階段から上段へ渡れる。
            for (int i = 0; i < 5; i++)
            {
                Floor("Loading stairs", -10.9f, .17f * (i + 1), -2.25f - i * .7f, 1.3f, .7f);
            }
            Floor("Crate step", -10.9f, 1.17f, -7.15f, 1.3f, 1.14f);
        }

        private PassageGate3D Gate(float x, float width)
        {
            PassageGate3D gate = Node("Passage gate", new(x, 0, -12)).AddComponent<PassageGate3D>();
            Vector3 center = new(x, 1.25f, -12);
            Vector3 size = new(width, 2.5f, .3f);
            BoxCollider block = Block("Barrier", center, size, s_Timber).GetComponent<BoxCollider>();
            block.GetComponent<Renderer>().enabled = false;
            Transform door = Block("Gate", center, size, s_Timber, false).transform;
            if (x > 0) { Set(gate, "partyRoute", Zone("Race approach", new(x, 1, -10), new(width, 3, 12))); }
            GameObject[] lamps = new GameObject[5];
            for (int i = 0; i < lamps.Length; i++)
            {
                lamps[i] = Block("Lantern", new(x + i - 2, 2.8f, -11.55f), Vector3.one * .4f, s_Gold, false);
            }
            Set(gate, "barrier", block, "door", door, "passage", Zone("Crossing", new(x, 1, -12), new(width, 3, 2)),
                "lights", lamps, "duration", 3f, "allowRestart", true,
                "flagId", x < 0 ? "dock.hold" : "dock.race");
            AudioSource chime = SoundAt(gate.gameObject);
            gate.OnOpen.AddListener(chime.Play);
            gate.OnClose.AddListener(chime.Play);
            gate.OnCountdown.AddListener(chime.Play);
            Beacon(x - 2, 0, -15);
            return gate;
        }

        private void Traps()
        {
            Floor("Waiting area", 14, 0, -6, 10, 4);
            Floor("Refuge", 14, 0, -14, 10, 4);
            Floor("Bypass", 17, 0, -10, 4, 4);
            BoxCollider poison = Floor("Poison pool", 10.5f, 0, -10, 3, 4);
            BoxCollider fire = Floor("Fire grate", 13.5f, 0, -10, 3, 4);
            Set(poison.gameObject.AddComponent<Hazard3D>(), "floor", poison, "poison", true, "interval", .75f,
                "active", Block("Poison", new(10.5f, .02f, -10), new(3, .04f, 4), Color.green, false));
            Hazard3D jet = fire.gameObject.AddComponent<Hazard3D>();
            Set(jet, "volume", Zone("Flames", new(13.5f, .75f, -10), new(3, 1.6f, 4)),
                "warningSeconds", 1.5f, "activeSeconds", 1f, "restSeconds", 3f, "interval", .6f,
                "warning", Block("Heat", new(13.5f, .02f, -10), new(3, .04f, 4), s_Gold, false),
                "active", Block("Jet", new(13.5f, .75f, -10), new(3, 1.5f, 4), Color.red, false));
            jet.OnWarning.AddListener(SoundAt(jet.gameObject).Play);
        }

        private void Beacon(float x, float y, float z)
        {
            Block("Post", new(x, y + 1, z), new(.25f, 2, .25f), s_Timber);
            Block("Beacon", new(x, y + 2, z), Vector3.one * .6f, s_Gold, false);
        }

        private void Lever(string prompt, float x, float z, UnityAction action)
        {
            GameObject root = Node(prompt, new(x, 0, z));
            Lever3D lever = root.AddComponent<Lever3D>();
            Set(root.GetComponent<NpcInteraction3D>(), "interactionType", (int)InteractionType.Switch,
                "interactionPrompt", prompt, "interactionRadius", 1.45f);
            Set(lever, "showControl", true);
            lever.OnPulled.AddListener(action);
            Block("Handle", new(x, .5f, z), new(.18f, 1, .18f), s_Gold, false).transform.localRotation = Quaternion.Euler(25, 0, 0);
            Block("Plinth", new(x, .15f, z), new(.55f, .3f, .55f), s_Stone, false);
        }

        private GameObject Node(string label, Vector3 at = default)
        {
            GameObject node = new(label);
            node.transform.SetParent(transform, false);
            node.transform.localPosition = at;
            return node;
        }

        private BoxCollider Zone(string label, Vector3 at, Vector3 size)
        {
            BoxCollider box = Node(label, at).AddComponent<BoxCollider>();
            box.size = size;
            box.isTrigger = true;
            return box;
        }

        private BoxCollider Floor(string label, float x, float y, float z, float width, float depth)
            => Block(label, new(x, y - .1f, z), new(width, .2f, depth), s_Stone).GetComponent<BoxCollider>();

        private GameObject Block(string label, Vector3 at, Vector3 size, Color color, bool solid = true)
        {
            GameObject block = GameObject.CreatePrimitive(PrimitiveType.Cube);
            block.name = "[PLACEHOLDER] " + label;
            block.transform.SetParent(transform, false);
            block.transform.localPosition = at;
            block.transform.localScale = size;
            block.layer = LayerMask.NameToLayer("Ground");
            block.GetComponent<BoxCollider>().enabled = solid;
            Renderer view = block.GetComponent<Renderer>();
            view.sharedMaterial = _material;
            MaterialPropertyBlock tint = new();
            tint.SetColor("_BaseColor", color);
            view.SetPropertyBlock(tint);
            return block;
        }

        // Inspector と同じ設定項目だけを使い、試遊用の初期化 API を本編に持ち込まない。
        private static void Set(Component component, params object[] pairs)
        {
            using SerializedObject settings = new(component);
            for (int i = 0; i < pairs.Length; i += 2)
            {
                SerializedProperty property = settings.FindProperty((string)pairs[i]);
                switch (pairs[i + 1])
                {
                    case Object[] array:
                        property.arraySize = array.Length;
                        for (int j = 0; j < array.Length; j++) { property.GetArrayElementAtIndex(j).objectReferenceValue = array[j]; }
                        break;
                    case Object reference: property.objectReferenceValue = reference; break;
                    case int number: property.intValue = number; break;
                    case float seconds: property.floatValue = seconds; break;
                    case bool value: property.boolValue = value; break;
                    case string text: property.stringValue = text; break;
                    case Vector3 angles: property.vector3Value = angles; break;
                }
            }
            settings.ApplyModifiedPropertiesWithoutUndo();
        }
    }
}
#endif
