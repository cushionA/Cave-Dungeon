using System.Collections.Generic;
using Unity.Scripting.LifecycleManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Game.Core;
using PixelCrushers.LoveHate;

namespace Game.Runtime
{
    /// <summary>
    /// Love/HateとGameManagerを接続するブリッジ。
    /// C# standard eventで購読（R3不要）。
    /// </summary>
    public partial class LoveHateBridge : MonoBehaviour
    {
        [Header("Deed Templates")]
        [SerializeField] private string _attackDeedTag = "Attack";
        [SerializeField] private string _helpDeedTag = "Help";
        [SerializeField] private string _healDeedTag = "Heal";

        private FactionManager _factionManager;
        private GameEvents _events;

        [AutoStaticsCleanup]
        private static readonly Dictionary<int, DeedReporter> _reporterCache = new Dictionary<int, DeedReporter>();

        private void Awake()
        {
            _factionManager = FindAnyObjectByType<FactionManager>();
        }

        private void OnEnable()
        {
            SceneManager.sceneUnloaded += OnSceneUnloaded;
            _events = GameManager.Events;
            if (_events != null)
            {
                _events.OnDamageDealtEvent += OnDamageDealt;
            }
        }

        private void OnDisable()
        {
            SceneManager.sceneUnloaded -= OnSceneUnloaded;
            ClearCache();
            if (_events != null)
            {
                _events.OnDamageDealtEvent -= OnDamageDealt;
                _events = null;
            }
        }

        /// <summary>
        /// キャッシュをクリアする（シーン遷移時など）。
        /// </summary>
        public static void ClearCache()
        {
            _reporterCache.Clear();
        }

        private void OnSceneUnloaded(Scene scene)
        {
            ClearCache();
        }

        private void OnDamageDealt(DamageResult result, int attackerHash, int defenderHash)
        {
            ReportDeedInternal(attackerHash, defenderHash, _attackDeedTag);
        }

        public void ReportHeal(int healerHash, int targetHash)
        {
            ReportDeedInternal(healerHash, targetHash, _healDeedTag);
        }

        public void ReportHelp(int helperHash, int targetHash)
        {
            ReportDeedInternal(helperHash, targetHash, _helpDeedTag);
        }

        private void ReportDeedInternal(int actorHash, int targetHash, string deedTag)
        {
            if (_factionManager == null)
            {
                return;
            }

            GameObject actorGo = FindGameObjectByHash(actorHash);
            FactionMember target = FindFactionMember(targetHash);

            if (actorGo != null && target != null)
            {
                // アクターの現在の登録から通知先を解決する。
                    if (!_reporterCache.TryGetValue(actorHash, out DeedReporter reporter))
                    {
                        reporter = actorGo.GetComponent<DeedReporter>();
                        if (reporter != null)
                        {
                            _reporterCache[actorHash] = reporter;
                        }
                    }
                    if (reporter != null)
                    {
                        reporter.ReportDeed(deedTag, target);
                    }
            }
        }

        public float GetAffinity(int fromHash, int toHash)
        {
            FactionMember from = FindFactionMember(fromHash);
            FactionMember to = FindFactionMember(toHash);

            if (from == null || to == null)
            {
                return 0f;
            }

            return from.GetAffinity(to.factionID);
        }

        public void SetAffinity(int fromHash, int toHash, float value)
        {
            FactionMember from = FindFactionMember(fromHash);
            FactionMember to = FindFactionMember(toHash);

            if (from != null && to != null && _factionManager != null)
            {
                _factionManager.SetPersonalAffinity(from.factionID, to.factionID, value);
            }
        }

        private FactionMember FindFactionMember(int characterHash)
        {
            GameObject go = FindGameObjectByHash(characterHash);
            if (go != null)
            {
                return go.GetComponent<FactionMember>();
            }

            return null;
        }

        private static GameObject FindGameObjectByHash(int characterHash) =>
            GameManager.Data?.GetManaged(characterHash)?.gameObject;
    }
}
