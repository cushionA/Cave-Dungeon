using System;
using System.IO;
using System.Linq;
using Game.Editor;
using Newtonsoft.Json.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;

namespace Game.Tests.EditMode
{
    public sealed class ImportProfilesTests
    {
        private const string k_Root = "Assets/MyAsset/Data/FieldRoute/EngineerHi3D/Model/";
        private const string k_Pack = k_Root + "EngineerPackFit.fbx";
        private const string k_Color = k_Root + "Leather.png";
        private const string k_Signal = "Assets/MyAsset/Data/Audio/PLACEHOLDER_SentinelSignal.wav";
        private string _folder;
        private string Project => Path.GetDirectoryName(Application.dataPath);

        [SetUp]
        public void SetUp()
        {
            _folder = "Assets/MyAsset/Data/ImportTest" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets/MyAsset/Data", Path.GetFileName(_folder));
        }

        [TearDown]
        public void TearDown() => AssetDatabase.DeleteAsset(_folder);

        private string Copy(string original)
        {
            string file = _folder + "/" + Path.GetFileName(original);
            Assert.True(AssetDatabase.CopyAsset(original, file));
            return file;
        }

        [TestCase("Assets/MyAsset/Data/FieldRoute/EngineerHi3D/Materials/Leather.mat", "material")]
        [TestCase("Assets/MyAsset/Data/FieldRoute/EngineerHi3D/Prefabs/EngineerChief.prefab", "prefab")]
        [TestCase("Assets/MyAsset/UI/ExpeditionMenuArt/Items.png", "ui")]
        [TestCase(k_Pack, "equipment")]
        [TestCase(k_Root + "Engineer.fbx", "character")]
        [TestCase(k_Color, "color")]
        [TestCase("Assets/MyAsset/Data/FieldRoute/GhostKnightHi3D/Model/MetalRough.jpg", "data")]
        [TestCase("Assets/MyAsset/Data/PLACEHOLDER_ExpeditionItemIcons.png", "ui")]
        [TestCase("Assets/MyAsset/Data/Audio/PLACEHOLDER_ExpeditionTitleTheme.wav", "bgm")]
        [TestCase("Assets/MyAsset/Data/Audio/PLACEHOLDER_ExpeditionCaveAmbience.wav", "ambience")]
        [TestCase(k_Signal, "se")]
        public void Existing_ReviewedExamplesAreStable(string file, string usage)
        {
            byte[] meta = File.ReadAllBytes(file + ".meta");
            JObject plan = ImportProfiles.Plan(file, usage, "existing", Project);
            Assert.IsEmpty((JArray)plan["changes"], plan.ToString());
            if (file == k_Signal) Assert.IsNotEmpty((string)plan["exception"]);
            ImportProfiles.Apply(file, usage, "existing", Project, (string)plan["revision"]);
            CollectionAssert.AreEqual(meta, File.ReadAllBytes(file + ".meta"));
        }

        [Test]
        public void RejectsWrongRoleOutsideProjectAndChangedPlan()
        {
            Assert.Throws<InvalidOperationException>(() => ImportProfiles.Plan(k_Pack, "color", "existing", Project));
            Assert.Throws<InvalidOperationException>(() => ImportProfiles.Plan(k_Signal, "bgm", "existing", Project));
            Assert.Throws<InvalidOperationException>(() => ImportProfiles.Plan(k_Color, "color", "new", Project));
            Assert.Throws<InvalidOperationException>(() => ImportProfiles.Plan(k_Color, "color", "existing", Project + "/other"));
            Assert.Throws<InvalidOperationException>(() => ImportProfiles.Plan("Assets/MyAsset/Data/../UI/a.png", "ui", "new", Project));
            Assert.Throws<InvalidOperationException>(() => ImportProfiles.Plan(k_Color, "normal", "existing", Project));
            string path = Copy(k_Color);
            JObject plan = ImportProfiles.Plan(path, "data", "new", Project);
            TextureImporter importer = (TextureImporter)AssetImporter.GetAtPath(path);
            importer.filterMode = FilterMode.Point;
            importer.SaveAndReimport();
            byte[] meta = File.ReadAllBytes(path + ".meta");
            Assert.Throws<InvalidOperationException>(() => ImportProfiles.Apply(path, "data", "new", Project, (string)plan["revision"]));
            CollectionAssert.AreEqual(meta, File.ReadAllBytes(path + ".meta"));
        }

        [TestCase("normal")]
        [TestCase("data")]
        public void NewTexture_ReimportPreservesIdentityAndSecondRunWritesNothing(string usage)
        {
            string path = Copy(k_Color);
            JObject plan = ImportProfiles.Plan(path, usage, "new", Project);
            Assert.IsNotEmpty((JArray)plan["changes"]);
            JObject result = ImportProfiles.Apply(path, usage, "new", Project, (string)plan["revision"]);
            Assert.True(JToken.DeepEquals(plan["identities"], result["identities"]));
            Assert.IsEmpty((JArray)result["changes"]);
            byte[] meta = File.ReadAllBytes(path + ".meta");
            ImportProfiles.Apply(path, usage, "new", Project, (string)result["revision"]);
            CollectionAssert.AreEqual(meta, File.ReadAllBytes(path + ".meta"));
        }

        [TestCase(k_Color, "ui")]
        [TestCase(k_Signal, "se")]
        public void NewAsset_ReceivesDefaultsWithoutInheritingTheOriginalGuidException(string file, string usage)
        {
            string path = Copy(file);
            JObject plan = ImportProfiles.Plan(path, usage, "new", Project);
            Assert.IsNotEmpty((JArray)plan["changes"]);
            JObject result = ImportProfiles.Apply(path, usage, "new", Project, (string)plan["revision"]);
            Assert.IsEmpty((JArray)result["changes"]);
            Assert.AreEqual((string)plan["guid"], (string)result["guid"]);
            if (usage == "ui") Assert.NotNull(AssetDatabase.LoadAssetAtPath<Sprite>(path));
            else Assert.AreEqual(AudioClipLoadType.CompressedInMemory, ((AudioImporter)AssetImporter.GetAtPath(path)).defaultSampleSettings.loadType);
        }

        [Test]
        public void Address_OnlyAddsAnUnclaimedKeyAndPreservesExistingRegistrations()
        {
            string path = Copy(k_Color);
            string other = Copy(k_Signal);
            // 4.2.0 の OnPostprocessAllAssets は未知のグループ名を既定の設定にも追加する。
            // 別の設定・別ファイルで、既定側が既に認識している名前だけを使う。
            const string groupName = "Shared_UI";
            AddressableAssetSettings main = AddressableAssetSettingsDefaultObject.GetSettings(false);
            AddressableAssetGroup original = main.FindGroup(groupName);
            Assert.NotNull(original);
            AddressableAssetGroup[] existing = main.groups.ToArray();
            string mainFile = AssetDatabase.GetAssetPath(main);
            byte[] mainBytes = File.ReadAllBytes(mainFile);
            byte[] originalBytes = File.ReadAllBytes(AssetDatabase.GetAssetPath(original));
            AddressableAssetSettings settings = AddressableAssetSettings.Create(_folder + "/Catalog", "TestSettings", false, true);
            AddressableAssetGroup group = settings.CreateGroup(groupName, true, false, false, null, typeof(BundledAssetGroupSchema));
            Assert.AreNotSame(original, group);
            settings.AddLabel("explicit");
            AssetDatabase.SaveAssetIfDirty(settings);
            AssetDatabase.SaveAssetIfDirty(group);
            const string key = "test/leather";
            const string owner = "preview scope";
            JObject Plan(string file, string address) => ImportAddress.Plan(settings, Project, file, groupName, address, "explicit", owner);
            JObject Apply(string revision) => ImportAddress.Apply(settings, Project, path, groupName, key, "explicit", owner, revision);
            JObject plan = Plan(path, key);
            Assert.AreEqual("add", (string)plan["action"]);
            Assert.Throws<InvalidOperationException>(() => Apply("stale"));
            Assert.IsNull(settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path)));
            JObject added = Apply((string)plan["revision"]);
            Assert.AreEqual("keep", (string)added["action"]);
            string file = AssetDatabase.GetAssetPath(group);
            byte[] before = File.ReadAllBytes(file);
            Apply((string)added["revision"]);
            Assert.Throws<InvalidOperationException>(() => Plan(path, "test/changed"));
            Assert.Throws<InvalidOperationException>(() => Plan(other, key));
            CollectionAssert.AreEqual(before, File.ReadAllBytes(file));
            AddressableAssetEntry saved = settings.FindAssetEntry(AssetDatabase.AssetPathToGUID(path));
            Assert.AreEqual(key, saved.address);
            Assert.True(saved.labels.SetEquals(new[] { "explicit" }));
            Assert.True(AssetDatabase.DeleteAsset(_folder + "/Catalog"));
            CollectionAssert.AreEquivalent(existing, main.groups);
            CollectionAssert.AreEqual(mainBytes, File.ReadAllBytes(mainFile));
            CollectionAssert.AreEqual(originalBytes, File.ReadAllBytes(AssetDatabase.GetAssetPath(original)));
        }

        [Test]
        public void FailedVerification_RestoresSettingsMetaAndIdentity()
        {
            string path = Copy(k_Color);
            byte[] meta = File.ReadAllBytes(path + ".meta");
            JObject plan = ImportProfiles.Plan(path, "data", "new", Project);
            InvalidOperationException error = Assert.Throws<InvalidOperationException>(() =>
                ImportProfiles.Apply(path, "data", "new", Project, (string)plan["revision"], () =>
                {
                    Assert.False(((TextureImporter)AssetImporter.GetAtPath(path)).sRGBTexture);
                    throw new InvalidOperationException("verification");
                }));
            StringAssert.Contains("verification", error.Message);
            CollectionAssert.AreEqual(meta, File.ReadAllBytes(path + ".meta"));
            Assert.True(((TextureImporter)AssetImporter.GetAtPath(path)).sRGBTexture);
            Assert.AreEqual((string)plan["revision"], (string)ImportProfiles.Plan(path, "data", "new", Project)["revision"]);
        }
    }
}
