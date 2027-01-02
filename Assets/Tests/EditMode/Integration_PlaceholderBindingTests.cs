using System;
using System.IO;
using System.Linq;
using Game.Core;
using Game.Editor;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Game.Tests.EditMode
{
    public sealed class Integration_PlaceholderBindingTests
    {
        private string _folder;
        private string _manifest;
        private string _oldClip;
        private string _newClip;
        private string _motion;
        private JObject _entry;

        [SetUp]
        public void SetUp()
        {
            _folder = "Assets/" + nameof(Integration_PlaceholderBindingTests) + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(_folder));
            _manifest = Path.GetTempFileName();
            _oldClip = _folder + "/PLACEHOLDER_Attack.anim";
            _newClip = _folder + "/Attack.anim";
            _motion = _folder + "/Swing.asset";
            AnimationClip old = new AnimationClip();
            AssetDatabase.CreateAsset(old, _oldClip);
            AssetDatabase.CreateAsset(new AnimationClip(), _newClip);
            MotionDefinition motion = ScriptableObject.CreateInstance<MotionDefinition>();
            motion.info.activeClip = old;
            AssetDatabase.CreateAsset(motion, _motion);
            _entry = new JObject
            {
                ["id"] = "swing",
                ["feature"] = "Animation",
                ["type"] = "Animation",
                ["description"] = "攻撃の見た目",
                ["placeholder"] = _oldClip,
                ["path"] = _newClip,
                ["target"] = Target(_motion, "Swing", "MotionDefinition", "info.activeClip"),
                ["status"] = "pending"
            };
        }

        [TearDown]
        public void TearDown()
        {
            if (SceneManager.GetActiveScene().path == _folder + "/Harness.unity")
            {
                Scene harness = SceneManager.GetActiveScene();
                Scene empty = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
                SceneManager.SetActiveScene(empty);
                EditorSceneManager.CloseScene(harness, true);
            }
            AssetDatabase.DeleteAsset(_folder);
            File.Delete(_manifest);
        }

        [Test]
        public void Bind_ClipOnMotion_ChangesOnlyRequestedEntryAndRemovesActiveMarker()
        {
            JObject other = new JObject { ["id"] = "other", ["status"] = "pending" };
            File.WriteAllText(_manifest, new JArray(_entry, other).ToString());
            PlaceholderBinding.Apply(_manifest, "swing");

            Assert.That(AssetDatabase.GetAssetPath(ActiveClip()), Is.EqualTo(_newClip));
            JArray result = JArray.Parse(File.ReadAllText(_manifest));
            Assert.That((string)result[0]["status"], Is.EqualTo("placed"));
            Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(ActiveClip(), out string guid, out long localId));
            Assert.That((string)result[0]["binding"]?["guid"], Is.EqualTo(guid));
            Assert.That((long)result[0]["binding"]["localId"], Is.EqualTo(localId));
            Assert.That((string)result[0]["binding"]["assetHash"], Has.Length.EqualTo(64));
            Assert.That((string)result[0]["binding"]["targetHash"], Has.Length.EqualTo(64));
            Assert.That(JToken.DeepEquals(result[1], other), Is.True);
            Assert.That(File.Exists(_oldClip), Is.False);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(_manifest, "swing"));
        }

        [Test]
        public void Bind_MultipleMatchingClipsWithoutSelection_RejectsWithActionableReason()
        {
            _entry["path"] = CopyClips();
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var error = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(_manifest, "swing"));
            StringAssert.Contains("選択", error.Message);
            Assert.That(AssetDatabase.GetAssetPath(ActiveClip()), Is.EqualTo(_oldClip));
        }

        private string CopyClips()
        {
            string copy = _folder + "/Potion.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset("Assets/MyAsset/Data/PLACEHOLDER_HealingDraughtMotion3D.asset", copy));
            Assert.AreEqual(3, AssetDatabase.LoadAllAssetsAtPath(copy).OfType<AnimationClip>().Count());
            return copy;
        }

        [TestCase("target")]
        [TestCase("path")]
        public void Preview_PlacedRowStillNeedsOldFile_RejectsRetirement(string usage)
        {
            JObject child = (JObject)_entry.DeepClone();
            child["id"] = "placed-child";
            child["status"] = "placed";
            child.Remove("placeholder");
            if (usage == "target") child["target"]["file"] = _oldClip;
            else child["path"] = _oldClip;
            var original = new JArray(_entry, child).ToString();
            File.WriteAllText(_manifest, original);
            var error = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Preview(_manifest, "swing"));
            StringAssert.Contains("placed-child", error.Message);
            Assert.IsTrue(File.Exists(_oldClip));
            Assert.AreEqual(original, File.ReadAllText(_manifest));
        }

        [TestCase("missing")]
        [TestCase("wrongType")]
        [TestCase("staleReference")]
        [TestCase("badPath")]
        [TestCase("missingProperty")]
        [TestCase("duplicate")]
        [TestCase("shared")]
        public void Bind_InvalidOrSharedEntry_PreservesOriginalAndManifest(string reason)
        {
            switch (reason)
            {
                case "missing": _entry["path"] = _folder + "/Absent.anim"; break;
                case "wrongType": _entry["path"] = _motion; break;
                case "staleReference": _entry["placeholder"] = _folder + "/PLACEHOLDER_Other.anim"; break;
                case "badPath": _entry["path"] = _folder + "/../" + Path.GetFileName(_folder) + "/Attack.anim"; break;
                case "missingProperty": _entry["target"]["property"] = "info.duration"; break;
                case "shared":
                    MotionDefinition other = ScriptableObject.CreateInstance<MotionDefinition>();
                    other.info.preMotionClip = ActiveClip();
                    AssetDatabase.CreateAsset(other, _folder + "/Other.asset");
                    break;
            }

            JArray entries = new JArray(_entry);
            if (reason == "duplicate") entries.Add(_entry.DeepClone());
            string original = entries.ToString();
            File.WriteAllText(_manifest, original);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(_manifest, "swing"));
            Assert.That(File.ReadAllText(_manifest), Is.EqualTo(original));
            Assert.That(AssetDatabase.GetAssetPath(ActiveClip()), Is.EqualTo(_oldClip));
        }

        [TestCase(false, false, false)]
        [TestCase(true, false, false)]
        [TestCase(true, true, false)]
        [TestCase(true, true, true)]
        public void Bind_MarkedObject_AssignsEmptyFieldAndPersistsCleanName(bool sceneFile, bool editManifestDuringSave,
            bool editTargetDuringSave)
        {
            string source = _folder + "/Rock.asset";
            AssetDatabase.CreateAsset(new Mesh(), source);
            string target = _folder + (sceneFile ? "/Room.unity" : "/Room.prefab");
            // バッチ起動直後の無題シーンには他のシーンを加算できない。
            if (sceneFile && string.IsNullOrEmpty(SceneManager.GetActiveScene().path))
            {
                if (!Application.isBatchMode) Assert.Ignore("開いている無題シーンを保存してから実行してください。");
                Assert.IsTrue(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), _folder + "/Harness.unity"));
            }
            Scene scene = sceneFile
                ? EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive)
                : EditorSceneManager.NewPreviewScene();
            try
            {
                GameObject room = new GameObject("Room");
                SceneManager.MoveGameObjectToScene(room, scene);
                GameObject rock = new GameObject("[PLACEHOLDER] Rock", typeof(MeshFilter));
                SceneManager.MoveGameObjectToScene(rock, scene);
                rock.transform.SetParent(room.transform);
                GameObject child = new GameObject("Pebble", typeof(MeshFilter));
                SceneManager.MoveGameObjectToScene(child, scene);
                child.transform.SetParent(rock.transform);
                child.GetComponent<MeshFilter>().sharedMesh = AssetDatabase.LoadAssetAtPath<Mesh>(source);
                if (sceneFile) Assert.That(EditorSceneManager.SaveScene(scene, target), Is.True);
                else PrefabUtility.SaveAsPrefabAsset(room, target);
            }
            finally
            {
                if (sceneFile) EditorSceneManager.CloseScene(scene, true);
                else EditorSceneManager.ClosePreviewScene(scene);
            }

            _entry.Remove("placeholder");
            _entry["type"] = "Model";
            _entry["path"] = source;
            _entry["target"] = Target(target, "Room/[PLACEHOLDER] Rock", "MeshFilter", "m_Mesh");
            JObject placed = (JObject)_entry.DeepClone();
            placed["id"] = "pebble";
            placed["status"] = "placed";
            placed["target"]["object"] = "Room/[PLACEHOLDER] Rock/Pebble";
            JObject sibling = (JObject)_entry.DeepClone();
            sibling["id"] = "rocky";
            sibling["target"]["object"] = "Room/[PLACEHOLDER] Rocky";
            File.WriteAllText(_manifest, new JArray(_entry, placed, sibling).ToString());
            if (editManifestDuringSave)
            {
                string original = File.ReadAllText(_manifest);
                byte[] before = File.ReadAllBytes(target);
                var plan = PlaceholderBinding.Preview(_manifest, "swing");
                void OnSave(Scene saved)
                {
                    if (saved.path != target) return;
                    File.AppendAllText(_manifest, "\n");
                    if (editTargetDuringSave) File.AppendAllText(target, "\n# later change\n");
                }
                EditorSceneManager.sceneSaved += OnSave;
                try { Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(plan)); }
                finally { EditorSceneManager.sceneSaved -= OnSave; }
                Assert.AreEqual(original + "\n", File.ReadAllText(_manifest));
                if (editTargetDuringSave) StringAssert.EndsWith("# later change\n", File.ReadAllText(target));
                else CollectionAssert.AreEqual(before, File.ReadAllBytes(target));
                Assert.IsFalse(SceneManager.GetSceneByPath(target).isLoaded);
                return;
            }
            PlaceholderBinding.Apply(_manifest, "swing");

            Assert.That(SceneManager.GetSceneByPath(target).isLoaded, Is.False);
            if (sceneFile) scene = EditorSceneManager.OpenPreviewScene(target);
            try
            {
                GameObject root = sceneFile ? scene.GetRootGameObjects()[0] : AssetDatabase.LoadAssetAtPath<GameObject>(target);
                MeshFilter filter = root.transform.Find("Rock").GetComponent<MeshFilter>();
                Assert.That(AssetDatabase.GetAssetPath(filter.sharedMesh), Is.EqualTo(source));
                JArray manifest = JArray.Parse(File.ReadAllText(_manifest));
                Assert.That((string)manifest[0]["status"], Is.EqualTo("placed"));
                Assert.That((string)manifest[0]["target"]["object"], Is.EqualTo("Room/Rock"));
                Assert.That((string)manifest[1]["target"]["object"], Is.EqualTo("Room/Rock/Pebble"));
                Assert.IsTrue(JToken.DeepEquals(sibling, manifest[2]));
            }
            finally
            {
                if (sceneFile) EditorSceneManager.ClosePreviewScene(scene);
            }
        }

        [TestCase(false)]
        [TestCase(true)]
        public void Preview_ArrayReference_RequiresUniqueMatchAndPersistsIndex(bool ambiguous)
        {
            string path = _folder + "/Catalog.asset";
            string old = _folder + "/PLACEHOLDER_Bow.asset";
            var bow = ScriptableObject.CreateInstance<MotionDefinition>();
            AssetDatabase.CreateAsset(bow, old);
            var catalog = ScriptableObject.CreateInstance<MotionCatalog>();
            catalog.Configure(new[]
            {
                new MotionCatalog.Entry { name = "first", motion = ambiguous ? bow : null },
                new MotionCatalog.Entry { name = "second", motion = bow }
            }, null);
            AssetDatabase.CreateAsset(catalog, path);
            _entry["placeholder"] = old;
            _entry["type"] = "ScriptableObject";
            _entry["path"] = _motion;
            _entry["target"] = Target(path, "Catalog", "MotionCatalog", "entries.motion");
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            if (ambiguous)
            {
                var error = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Preview(_manifest, "swing"));
                StringAssert.Contains("添字", error.Message);
                Assert.That(File.Exists(old), Is.True);
                return;
            }
            var plan = PlaceholderBinding.Preview(_manifest, "swing");
            const string exact = "entries.Array.data[1].motion";
            StringAssert.Contains(exact, plan.Description);
            PlaceholderBinding.Apply(plan);
            Assert.AreEqual(exact, (string)JArray.Parse(File.ReadAllText(_manifest))[0]["target"]["property"]);
            Assert.IsTrue(AssetDatabase.LoadAssetAtPath<MotionCatalog>(path).TryResolve("second", out var bound));
            Assert.AreEqual(_motion, AssetDatabase.GetAssetPath(bound));
        }

        [TestCase("object")]
        [TestCase("component")]
        [TestCase("renamed")]
        public void Preview_AmbiguousObjectOrComponent_RejectsBeforeSaving(string conflict)
        {
            string path = _folder + "/Room.prefab";
            string mesh = _folder + "/Rock.asset";
            AssetDatabase.CreateAsset(new Mesh(), mesh);
            Scene preview = EditorSceneManager.NewPreviewScene();
            try
            {
                GameObject room = new GameObject("Room");
                SceneManager.MoveGameObjectToScene(room, preview);
                GameObject child = new GameObject("[PLACEHOLDER] Rock", typeof(MeshCollider));
                SceneManager.MoveGameObjectToScene(child, preview);
                child.transform.SetParent(room.transform);
                if (conflict == "component") child.AddComponent<MeshCollider>();
                else UnityEngine.Object.Instantiate(child, room.transform).name = conflict == "object" ? child.name : "Rock";
                PrefabUtility.SaveAsPrefabAsset(room, path);
            }
            finally { EditorSceneManager.ClosePreviewScene(preview); }
            _entry.Remove("placeholder");
            _entry["path"] = mesh;
            _entry["target"] = Target(path, "Room/[PLACEHOLDER] Rock", "MeshCollider", "m_Mesh");
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            byte[] before = File.ReadAllBytes(path);
            var error = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Preview(_manifest, "swing"));
            StringAssert.Contains("特定", error.Message);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path));
        }

        [Test]
        public void Preview_SecondClip_WritesNothingThenPersistsSpecificClipAndRebinds()
        {
            string multi = CopyClips();
            MotionInfo clips = AssetDatabase.LoadAssetAtPath<MotionDefinition>(multi).info;
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            string[] files = { _motion, _motion + ".meta", _oldClip, _oldClip + ".meta", multi, multi + ".meta", _manifest };
            byte[][] original = files.Select(File.ReadAllBytes).ToArray();

            var plan = PlaceholderBinding.Preview(_manifest, "swing", clips.activeClip);
            Assert.That(plan.Description, Does.Contain("info.activeClip").And.Contain("Active").And.Contain(_oldClip));
            Assert.That(plan.Description, Does.Contain(_motion).And.Contain("MotionDefinition").And.Contain(".meta"));
            for (int i = 0; i < files.Length; i++)
                CollectionAssert.AreEqual(original[i], File.ReadAllBytes(files[i]), files[i]);

            PlaceholderBinding.Apply(plan);
            AssertClip(clips.activeClip);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(plan));
            var alternate = PlaceholderBinding.Preview(_manifest, "swing", clips.recoveryClip);
            PlaceholderBinding.Apply(alternate);
            AssertClip(clips.recoveryClip);
            PlaceholderBinding.Apply(PlaceholderBinding.Preview(_manifest, "swing", clips.activeClip));
            AssertClip(clips.activeClip);
        }

        private void AssertClip(AnimationClip expected)
        {
            AssetDatabase.ImportAsset(_motion, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);
            Assert.That(ActiveClip(), Is.EqualTo(expected));
            Assert.IsTrue(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(expected, out string guid, out long localId));
            JToken placed = JArray.Parse(File.ReadAllText(_manifest))[0];
            Assert.That((string)placed["path"], Is.EqualTo(AssetDatabase.GetAssetPath(expected)));
            Assert.That((string)placed["binding"]["guid"], Is.EqualTo(guid));
            Assert.That((long)placed["binding"]["localId"], Is.EqualTo(localId));
            Assert.That((string)placed["status"], Is.EqualTo("placed"));
        }

        [TestCase("manifest")]
        [TestCase("same-file-clip")]
        [TestCase("new-asset")]
        [TestCase("dirty-target")]
        public void Apply_ChangedSincePreview_RejectsAndPreservesLaterWork(string change)
        {
            string multi = CopyClips();
            MotionInfo clips = AssetDatabase.LoadAssetAtPath<MotionDefinition>(multi).info;
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            PlaceholderBinding.Apply(PlaceholderBinding.Preview(_manifest, "swing", clips.activeClip));
            AnimationClip next = AssetDatabase.LoadAssetAtPath<AnimationClip>(_newClip);
            var plan = PlaceholderBinding.Preview(_manifest, "swing", next);
            MotionDefinition motion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion);
            switch (change)
            {
                case "manifest":
                    File.AppendAllText(_manifest, "\n");
                    break;
                case "new-asset":
                    next.frameRate = 17;
                    EditorUtility.SetDirty(next);
                    AssetDatabase.SaveAssetIfDirty(next);
                    break;
                default:
                    motion.info.activeClip = clips.preMotionClip;
                    EditorUtility.SetDirty(motion);
                    if (change != "dirty-target") AssetDatabase.SaveAssetIfDirty(motion);
                    break;
            }
            byte[] target = File.ReadAllBytes(_motion);
            string original = File.ReadAllText(_manifest);
            AnimationClip current = motion.info.activeClip;
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(plan));
            CollectionAssert.AreEqual(target, File.ReadAllBytes(_motion));
            Assert.AreEqual(original, File.ReadAllText(_manifest));
            Assert.That(ActiveClip(), Is.EqualTo(current));
            if (change == "same-file-clip")
                Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Preview(_manifest, "swing", next));
        }

        [Test]
        public void Preview_SharedClipAndMissingTarget_ExplainsWhyWithoutChangingFiles()
        {
            MotionDefinition other = ScriptableObject.CreateInstance<MotionDefinition>();
            other.info.preMotionClip = ActiveClip();
            AssetDatabase.CreateAsset(other, _folder + "/Other.asset");
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var shared = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Preview(_manifest, "swing"));
            StringAssert.Contains("共有", shared.Message);
            _entry.Remove("target");
            _entry["type"] = "UI";
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var missing = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Preview(_manifest, "swing"));
            StringAssert.Contains("差し替え先", missing.Message);
            Assert.That(AssetDatabase.GetAssetPath(ActiveClip()), Is.EqualTo(_oldClip));
        }

        [Test]
        public void Preview_TargetAlsoUsesPlaceholderInSecondField_StopsBeforeSaving()
        {
            var motion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion);
            motion.info.preMotionClip = ActiveClip();
            EditorUtility.SetDirty(motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var error = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Preview(_manifest, "swing"));
            StringAssert.Contains("共有", error.Message);
            Assert.That(AssetDatabase.GetAssetPath(ActiveClip()), Is.EqualTo(_oldClip));
        }


        [TestCase(false)]
        [TestCase(true)]
        public void Shared_PlaceOneFieldAtATime_RetiresOnlyAfterLastUse(bool sameFile)
        {
            string file = sameFile ? _motion : _folder + "/Other.asset";
            var other = sameFile ? AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion)
                : ScriptableObject.CreateInstance<MotionDefinition>();
            other.info.preMotionClip = ActiveClip();
            if (!sameFile) AssetDatabase.CreateAsset(other, file);
            EditorUtility.SetDirty(other);
            AssetDatabase.SaveAssetIfDirty(other);
            File.WriteAllText(_manifest, new JArray(_entry).ToString());

            var uses = PlaceholderBinding.Uses(_manifest, "swing");
            Assert.AreEqual(2, uses.Length);
            var extra = uses.Single(x => (string)x.Target["property"] == "info.preMotionClip");
            Assert.AreEqual(file, (string)extra.Target["file"]);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.PreviewAdditional(
                _manifest, "swing", uses.Single(x => x != extra), null));
            var plan = PlaceholderBinding.PreviewAdditional(_manifest, "swing", extra, null);
            Assert.AreEqual(_oldClip, AssetDatabase.GetAssetPath(other.info.preMotionClip));
            PlaceholderBinding.Apply(plan);

            var rows = JArray.Parse(File.ReadAllText(_manifest));
            Assert.True(JToken.DeepEquals(_entry, rows[0]));
            Assert.AreEqual("placed", (string)rows[1]["status"]);
            Assert.AreEqual(_oldClip, AssetDatabase.GetAssetPath(ActiveClip()));
            Assert.AreEqual(_newClip, AssetDatabase.GetAssetPath(AssetDatabase.LoadAssetAtPath<MotionDefinition>(file).info.preMotionClip));
            Assert.AreEqual(1, PlaceholderBinding.Uses(_manifest, "swing").Length);
            PlaceholderBinding.Apply(_manifest, "swing");
            Assert.False(File.Exists(_oldClip));
            Assert.AreEqual(_newClip, AssetDatabase.GetAssetPath(ActiveClip()));
            PlaceholderBinding.Verify(_manifest, (string)rows[1]["id"]);
            PlaceholderBinding.Verify(_manifest, "swing");
        }

        [Test]
        public void Shared_ChangedSourceOrManifest_ChangesLookupKey()
        {
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            string Key() => PlaceholderBinding.Uses(_manifest, "swing").Single().Key;
            string initial = Key();
            _entry["description"] = "別の用途";
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            string updated = Key();
            Assert.AreNotEqual(initial, updated);
            AnimationClip clip = ActiveClip();
            clip.frameRate = 12;
            EditorUtility.SetDirty(clip);
            AssetDatabase.SaveAssetIfDirty(clip);
            Assert.AreNotEqual(updated, Key());
        }

        [Test]
        public void Shared_TimelineWithSignals_DoesNotOfferIndependentReplacement()
        {
            string path = _folder + "/PLACEHOLDER_Event.playable";
            EventTimelineAuthoring.Create(File.ReadAllText("designs/events/mock-mine-seal-opens.timeline.json"), path);
            _entry["placeholder"] = path;
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var error = Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Uses(_manifest, "swing"));
            StringAssert.Contains("Timeline", error.Message);
        }

        [Test]
        public void Shared_ChangedTargetAfterScan_RejectsStaleSelection()
        {
            var motion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion);
            motion.info.preMotionClip = ActiveClip();
            EditorUtility.SetDirty(motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var extra = PlaceholderBinding.Uses(_manifest, "swing").Single(x => (string)x.Target["property"] == "info.preMotionClip");
            motion.info.preMotionClip = null;
            EditorUtility.SetDirty(motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.PreviewAdditional(_manifest, "swing", extra, null));
            Assert.True(File.Exists(_oldClip));
        }

        [Test]
        public void Verify_ReassignedClip_RejectsEvenWhenFileStillExists()
        {
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            PlaceholderBinding.Apply(_manifest, "swing");
            var motion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion);
            motion.info.activeClip = null;
            EditorUtility.SetDirty(motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Verify(_manifest, "swing"));
        }

        [Test]
        public void Shared_PrimaryRemovedAfterPreview_LeavesAdditionalSlotUntouched()
        {
            var other = ScriptableObject.CreateInstance<MotionDefinition>();
            other.info.preMotionClip = ActiveClip();
            string file = _folder + "/Other.asset";
            AssetDatabase.CreateAsset(other, file);
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var extra = PlaceholderBinding.Uses(_manifest, "swing").Single(x => (string)x.Target["file"] == file);
            var plan = PlaceholderBinding.PreviewAdditional(_manifest, "swing", extra, null);
            var motion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion);
            motion.info.activeClip = null;
            EditorUtility.SetDirty(motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(plan));
            Assert.AreEqual(_oldClip, AssetDatabase.GetAssetPath(other.info.preMotionClip));
            Assert.AreEqual(1, JArray.Parse(File.ReadAllText(_manifest)).Count);
        }

        [TestCase("all")]
        [TestCase("partial")]
        [TestCase("second-save")]
        [TestCase("stale")]
        public void Shared_MaterialInTwoScenesAndPrefab_OnlyCommitsConfirmedGroup(string mode)
        {
            const string material = "Assets/MyAsset/Data/PLACEHOLDER_Bolt3D.mat";
            string old = _folder + "/PLACEHOLDER_Bolt.mat", next = _folder + "/Paint.mat";
            Assert.True(AssetDatabase.CopyAsset(material, old));
            Assert.True(AssetDatabase.CopyAsset(material, next));
            Material replacement = AssetDatabase.LoadAssetAtPath<Material>(next);
            replacement.name = "Paint";
            EditorUtility.SetDirty(replacement);
            AssetDatabase.SaveAssetIfDirty(replacement);
            string[] files = { _folder + "/A.unity", _folder + "/B.unity", _folder + "/Rock.prefab" };
            if (string.IsNullOrEmpty(SceneManager.GetActiveScene().path))
            {
                if (!Application.isBatchMode) Assert.Ignore("無題シーンを保存してから実行してください。");
                Assert.True(EditorSceneManager.SaveScene(SceneManager.GetActiveScene(), _folder + "/Harness.unity"));
            }
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
            try
            {
                var rock = new GameObject("Rock", typeof(MeshRenderer));
                SceneManager.MoveGameObjectToScene(rock, scene);
                rock.GetComponent<MeshRenderer>().sharedMaterial = AssetDatabase.LoadAssetAtPath<Material>(old);
                foreach (string file in files.Take(2)) Assert.True(EditorSceneManager.SaveScene(scene, file, true));
                PrefabUtility.SaveAsPrefabAsset(rock, files[2]);
            }
            finally { EditorSceneManager.CloseScene(scene, true); }

            _entry["type"] = "Material";
            _entry["placeholder"] = old;
            _entry["path"] = next;
            _entry["target"] = Target(files[0], "Rock", "MeshRenderer", "m_Materials.Array.data[0]");
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var uses = PlaceholderBinding.Uses(_manifest, "swing");
            Assert.AreEqual(3, uses.Length);
            var selection = mode == "partial" ? uses.Skip(1).ToArray() : uses;
            var plan = PlaceholderBinding.PreviewGroup(_manifest, "swing", selection, replacement);
            if (mode == "stale") File.AppendAllText(files[1], "\n# later change\n");
            var snapshot = files.Append(old).SelectMany(f => new[] { f, f + ".meta" }).Append(_manifest)
                .ToDictionary(f => f, File.ReadAllBytes);
            int saves = 0;
            void OnSave(Scene saved)
            {
                if (files.Contains(saved.path) && ++saves == 2 && mode == "second-save")
                    File.AppendAllText(_manifest, "\n");
            }
            EditorSceneManager.sceneSaved += OnSave;
            try
            {
                if (mode is "stale" or "second-save")
                {
                    Assert.Throws<InvalidOperationException>(() => PlaceholderBinding.Apply(plan));
                    Assert.AreEqual(mode == "stale" ? 0 : 2, saves);
                    foreach (var item in snapshot)
                    {
                        if (item.Key == _manifest && mode == "second-save")
                            Assert.AreEqual(new JArray(_entry).ToString() + "\n", File.ReadAllText(_manifest));
                        else CollectionAssert.AreEqual(item.Value, File.ReadAllBytes(item.Key), item.Key);
                    }
                    return;
                }
                PlaceholderBinding.Apply(plan);
            }
            finally { EditorSceneManager.sceneSaved -= OnSave; }
            var entries = JArray.Parse(File.ReadAllText(_manifest));
            Assert.AreEqual(3, entries.Count);
            Assert.AreEqual(mode == "partial", File.Exists(old));
            Assert.AreEqual(mode == "partial" ? "pending" : "placed", (string)entries[0]["status"]);
            foreach (var row in entries.Where(r => (string)r["status"] == "placed"))
                StringAssert.Contains("参照一致", PlaceholderBinding.Verify(_manifest, (string)row["id"]));
            if (mode == "partial") Assert.AreEqual(1, PlaceholderBinding.Uses(_manifest, "swing").Length);
        }

        [Test]
        public void Shared_AdditionalClipInSameAssetRequiresSameLocalIdAsPrimary()
        {
            string source = _folder + "/PLACEHOLDER_Clips.asset";
            Assert.IsTrue(AssetDatabase.CopyAsset("Assets/MyAsset/Data/PLACEHOLDER_HealingDraughtMotion3D.asset", source));
            MotionInfo clips = AssetDatabase.LoadAssetAtPath<MotionDefinition>(source).info;
            Assert.AreNotEqual(clips.activeClip, clips.recoveryClip);
            MotionDefinition motion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion);
            motion.info.activeClip = clips.activeClip;
            motion.info.preMotionClip = clips.recoveryClip;
            EditorUtility.SetDirty(motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            _entry["placeholder"] = source;
            File.WriteAllText(_manifest, new JArray(_entry).ToString());

            PlaceholderBinding.SharedUse extra = PlaceholderBinding.Uses(_manifest, "swing")
                .Single(use => (string)use.Target["property"] == "info.preMotionClip");
            byte[] before = File.ReadAllBytes(_motion);
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                PlaceholderBinding.PreviewAdditional(_manifest, "swing", extra, null));
            StringAssert.Contains("サブアセット", error.Message);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(_motion));
        }

        [Test]
        public void Shared_TwoSlotsInSameFile_BothRecordFinalHash()
        {
            var motion = AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion);
            motion.info.preMotionClip = ActiveClip();
            EditorUtility.SetDirty(motion);
            AssetDatabase.SaveAssetIfDirty(motion);
            File.WriteAllText(_manifest, new JArray(_entry).ToString());
            var uses = PlaceholderBinding.Uses(_manifest, "swing");
            PlaceholderBinding.Apply(PlaceholderBinding.PreviewGroup(_manifest, "swing", uses, null));
            foreach (var id in new[] { "swing", "swing-ref-1" })
                StringAssert.DoesNotContain("変更されています", PlaceholderBinding.Verify(_manifest, id));
        }

        [Test]
        public void Bind_TwoPendingFieldsOnOneObject_KeepsMarkerUntilBothPlaced()
        {
            string file = _folder + "/Room.prefab", mesh = _folder + "/Mesh.asset";
            AssetDatabase.CreateAsset(new Mesh(), mesh);
            var room = new GameObject("Room");
            try
            {
                var rock = new GameObject("[PLACEHOLDER] Rock", typeof(MeshFilter), typeof(MeshCollider));
                rock.transform.SetParent(room.transform);
                PrefabUtility.SaveAsPrefabAsset(room, file);
            }
            finally { UnityEngine.Object.DestroyImmediate(room); }
            _entry.Remove("placeholder");
            _entry["path"] = mesh;
            _entry["target"] = Target(file, "Room/[PLACEHOLDER] Rock", "MeshFilter", "m_Mesh");
            var other = (JObject)_entry.DeepClone();
            other["id"] = "collision";
            other["target"]["component"] = "MeshCollider";
            File.WriteAllText(_manifest, new JArray(_entry, other).ToString());
            PlaceholderBinding.Apply(_manifest, "swing");
            Assert.NotNull(AssetDatabase.LoadAssetAtPath<GameObject>(file).transform.Find("[PLACEHOLDER] Rock"));
            PlaceholderBinding.Apply(_manifest, "collision");
            Assert.NotNull(AssetDatabase.LoadAssetAtPath<GameObject>(file).transform.Find("Rock"));
            PlaceholderBinding.Verify(_manifest, "swing");
            PlaceholderBinding.Verify(_manifest, "collision");
        }

        private AnimationClip ActiveClip() => AssetDatabase.LoadAssetAtPath<MotionDefinition>(_motion).info.activeClip;

        private static JObject Target(string file, string path, string component, string property) =>
            new JObject { ["file"] = file, ["object"] = path, ["component"] = component, ["property"] = property };
    }
}
