#if UNITY_EDITOR
using System;
using Game.Core;
using PixelCrushers.LoveHate;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>Play 中に空のオブジェクトへ追加して試す、一度だけの選択。遠征スロットには登録しない。</summary>
    [DisallowMultipleComponent]
    [AddComponentMenu("SisterGame/検証/Goblin Reputation Trial")]
    public sealed class GoblinReputationTrial : MonoBehaviour, ISaveableWithMissingEntry
    {
        private const int k_Knight = FactionDatabase.PlayerFactionID;
        [Min(0.01f)] public float memorySeconds = 30f;
        [SerializeField, Range(0, 100)] private float trust = 50f;
        private FactionManager _manager;
        private FactionDatabase _source;
        private FactionMember _knight, _patient, _witness, _sister, _listener;
        private bool _decided;
        private string _preview;

        public float Patient => _patient.GetAffinity(k_Knight);
        public float Sister => _sister.GetAffinity(k_Knight);
        public float Witness => _witness.GetAffinity(k_Knight);
        public float Listener => _listener.GetAffinity(k_Knight);
        public float Mood => _sister.pad.pleasure;

        private void Awake()
        {
            if (FactionManager.instance != null)
            {
                Debug.LogWarning("別の派閥があるため、ゴブリンの試行を開始しません。", this);
                enabled = false;
                return;
            }

            _source = ScriptableObject.CreateInstance<FactionDatabase>();
            _source.Initialize();
            _source.personalityTraitDefinitions = new[] { new TraitDefinition("思いやり", "") };
            int patient = _source.CreateNewFaction("負傷したゴブリン", "");
            int witness = _source.CreateNewFaction("目撃したゴブリン", "");
            int sister = _source.CreateNewFaction("シスター", "");
            int listener = _source.CreateNewFaction("別室のゴブリン", "");
            _source.SetPersonalityTrait(sister, 0, 100f);

            GameObject host = Child("試行用の派閥");
            _manager = host.AddComponent<FactionManager>();
            _manager.factionDatabase = _source;
            host.SetActive(true);
            _knight = Member(k_Knight);
            _patient = Member(patient);
            _witness = Member(witness);
            _sister = Member(sister);
            _listener = Member(listener);
            _patient.SetPersonalAffinity(patient, 100f);
            _witness.SetPersonalAffinity(patient, 60f);
            _sister.SetPersonalAffinity(patient, 60f);
            _listener.SetPersonalAffinity(patient, 60f);
        }

        private GameObject Child(string label, Transform parent = null)
        {
            var child = new GameObject(label);
            child.SetActive(false);
            child.transform.SetParent(parent != null ? parent : transform, false);
            return child;
        }

        private FactionMember Member(int id)
        {
            GameObject child = Child(_manager.GetFaction(id).name, _manager.transform);
            var member = child.AddComponent<FactionMember>();
            member.factionManager = _manager;
            member.factionID = id;
            member.sharePlayerAffinityWithRumors = false;
            member.deedImpactThreshold = 0f;
            child.SetActive(true);
            return member;
        }

        [ContextMenu("ゴブリンを助ける")]
        public void Rescue() => WitnessChoice(true);

        [ContextMenu("ゴブリンを傷つける")]
        public void Attack() => WitnessChoice(false);

        private void WitnessChoice(bool rescue)
        {
            if (!isActiveAndEnabled || _manager == null || _decided) { return; }
            _decided = true;
            var deed = Deed.GetNew(rescue ? "Help" : "Attack", k_Knight, _patient.factionID,
                rescue ? 40f : -40f, rescue ? 0f : 50f, 1f, new[] { rescue ? 100f : -100f });
            try
            {
                _patient.WitnessDeed(deed, _knight, false);
                _witness.WitnessDeed(deed, _knight, false);
                _sister.WitnessDeed(deed, _knight, false);
            }
            finally { Deed.Release(deed); }

            // 試行では行為の強さにかかわらず、同じ秒数で比較する。
            SetLifetime(_patient);
            SetLifetime(_witness);
            SetLifetime(_sister);
            if (Mood > 0 && Sister > 0) { Show("シスター", "あの子を助けてくれて、ありがとう。"); }
            if (Mood < 0 && Sister < 0) { Show("シスター", "待って。あの子を傷つける必要があったの？"); }
        }

        private void SetLifetime(FactionMember member)
        {
            float now = PixelCrushers.GameTime.time;
            foreach (Rumor memory in member.longTermMemory)
            {
                memory.shortTermExpiration = now + memorySeconds * 0.5f;
                memory.longTermExpiration = now + memorySeconds;
            }
        }

        [ContextMenu("目撃者が噂を伝える")]
        public void Tell()
        {
            if (!isActiveAndEnabled || _manager == null || !_decided || Listener != 0f || trust <= 0f) { return; }
            _witness.CleanMemory();
            _sister.CleanMemory();
            if (_witness.longTermMemory.Count == 0) { return; }
            _listener.SetPersonalAffinity(_witness.factionID, trust);
            _witness.ShareRumors(_listener);
            SetLifetime(_listener);
            if (Listener > 0) { Show("別室のゴブリン", "仲間を助けてくれたんだってな。"); }
            if (Listener < 0) { Show("別室のゴブリン", "仲間に手を出したって聞いたぞ。"); }
        }

        private void Show(string speaker, string text)
        {
            if (CombatLineDisplay3D.Active != null) { CombatLineDisplay3D.Active.Show(speaker, text, this); }
        }

        [Serializable]
        private struct Reputation
        {
            public bool decided;
            public float patient, witness, sister, listener;
        }

        public string SaveId => "GoblinReputationTrial";
        public object Serialize() => JsonUtility.ToJson(new Reputation
        {
            decided = _decided, patient = Patient, witness = Witness, sister = Sister, listener = Listener
        });

        public void Deserialize(object data) => Restore(JsonUtility.FromJson<Reputation>((string)data));

        [ContextMenu("試行を一時保存")]
        private void KeepPreview()
        {
            if (_manager != null) { _preview = (string)Serialize(); }
        }

        [ContextMenu("試行を読み込む")]
        private void LoadPreview()
        {
            if (_manager != null && _preview != null) { Deserialize(_preview); }
        }

        [ContextMenu("最初から")]
        public void RestoreMissingEntry() => Restore(default);

        private void Restore(Reputation saved)
        {
            if (_manager == null) { return; }
            ClearTransient();
            _decided = saved.decided;
            _patient.SetPersonalAffinity(k_Knight, saved.patient);
            _witness.SetPersonalAffinity(k_Knight, saved.witness);
            _sister.SetPersonalAffinity(k_Knight, saved.sister);
            _listener.SetPersonalAffinity(k_Knight, saved.listener);
        }

        private void OnDisable()
        {
            if (_manager != null) { ClearTransient(); }
        }

        private void ClearTransient()
        {
            if (CombatLineDisplay3D.Active != null) { CombatLineDisplay3D.Active.Clear(this); }
            foreach (var member in new[] { _patient, _witness, _sister, _listener })
            {
                if (member == null) { continue; }
                if (member.longTermMemory.Count > 0) { member.ForgetDeed(member.longTermMemory[0].deedGuid); }
                member.pad = new Pad();
            }
        }

        private void OnDestroy()
        {
            // Love/Hate は ResetAll のため複製元も保持する。
            if (_source != null) { Destroy(_source); }
            if (_manager == null) { return; }
            if (FactionManager.instance == _manager) { FactionManager.instance = null; }
            Destroy(_manager.factionDatabase);
            Destroy(_manager.gameObject);
        }
    }
}
#endif
