using Game.Core;
using UnityEngine;

namespace Game.Runtime
{
    /// <summary>野営地南門を越えた試行だけ敵陣を展開する。野営地へ戻ると撤退。</summary>
    [RequireComponent(typeof(TotalWarPurificationEncounter3D), typeof(EncounterCombat3D))]
    public sealed class DawnPurificationCourt3D : MonoBehaviour
    {
        [SerializeField] private CharacterActor3D knight;
        [SerializeField] private GameObject formation;
        [SerializeField] private CharacterActor3D commander;
        [SerializeField] private Transform plaza;
        [SerializeField] private Collider floor;

        [SerializeField] private CharacterActor3D[] reinforcements;
        [SerializeField] private Renderer[] ring;
        [SerializeField] private GameObject sigil;
        [SerializeField] private Material intact;
        [SerializeField] private Material broken;
        [SerializeField, Min(.1f)] private float breachSeconds = 8f;
        [SerializeField, Min(.1f)] private float waveInterval = 4f;

        public TotalWarPurificationEncounter3D Battle { get; private set; }
        public bool IsBreached { get; private set; }
        public bool IsLosingSeal => !IsBreached && _occupiedSeconds > 0f;
        public float SecondsToBreach => Mathf.Max(0f, breachSeconds - _occupiedSeconds);
        public int ReinforcementCount { get; private set; }
        public bool HasReserves => ReinforcementCount < reinforcements.Length;

        private float _occupiedSeconds;
        private float _nextWave;
        private int _litTiles = -1;
        private EncounterCombat3D _combat;
        private bool _deployed;
        private bool _ordered;
        private ulong _loadRevision;

        private void Awake()
        {
            Battle = GetComponent<TotalWarPurificationEncounter3D>();
            _combat = GetComponent<EncounterCombat3D>();
        }

        private void OnEnable() => _combat.FocusApproach = ApproachSource;

        private void OnDisable()
        {
            if (_combat != null) { _combat.FocusApproach = null; }
        }

        // 南門の防壁と二つの坂。核の目撃位置を基準に、門→西の通路→坂の麓→台座へ進む。
        private Vector3? ApproachSource(EncounterSighting3D sighting, Vector3 feet)
        {
            if (sighting.Target != Battle.ActiveSource) { return null; }
            Vector3 source = sighting.Position;
            Vector3 offset = feet - source;
            if (offset.z > 37f) { return source + new Vector3(0f, -2.4f, 35f); }
            if (offset.x >= 7f && offset.z < 18f)
            {
                // 東の高台は台座につながらない。射程に入らない兵は東坂を下りる。
                return source + new Vector3(10f, -2.4f, 21f);
            }
            if (Mathf.Abs(offset.x) <= 5.2f && Mathf.Abs(offset.z) <= 3f && offset.y > -.3f) { return null; }
            if (offset.x < -5f && Mathf.Abs(offset.z) <= 1.5f) { return source + Vector3.left * 3f; }
            if (offset.x > -11f && offset.z >= 9f)
            {
                return source + new Vector3(-13f, -2.4f, Mathf.Clamp(offset.z - 5f, 14f, 29f));
            }
            return source + new Vector3(-14f, -2.4f, 0f);
        }

        private void FixedUpdate()
        {
            SaveManager saves = GameManager.Saves;
            if (knight == null || !knight.IsAlive || saves == null || saves.IsApplyingLoad
                || (_deployed && _loadRevision != saves.LoadRevision)
                || knight.transform.position.z > transform.position.z + (_deployed ? 1f : 0f))
            {
                Withdraw();
                return;
            }

            if (!_deployed)
            {
                formation.SetActive(true);
                if (!Battle.TryStartEncounter())
                {
                    formation.SetActive(false);
                    return;
                }
                _loadRevision = saves.LoadRevision;
                _deployed = true;
            }

            if (!Battle.IsRunning)
            {
                if (Battle.AchievedVictory.HasValue) { RestoreSeal(); }
                return;
            }
            AdvanceSeal(Time.fixedDeltaTime);

            // 騎士の位置を教えず、敵隊長が南門側の魔法陣の奪取を指示する。射手はこの分隊の外で高台を押さえる。
            if (!_ordered && commander.IsAlive)
            {
                _ordered = _combat.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.DefendPoint,
                    position: plaza.position, surface: floor);
            }
        }

        private void AdvanceSeal(float delta)
        {
            bool invaded = Battle.IsPurificationZoneContested;
            bool defended = Battle.HasAlliedDefender;
            if (IsBreached && defended && !invaded)
            {
                RestoreSeal();
            }
            if (!IsBreached)
            {
                _occupiedSeconds = invaded && !defended ? _occupiedSeconds + delta : 0f;
                ShowSeal(Mathf.CeilToInt(ring.Length * SecondsToBreach / breachSeconds));
                if (SecondsToBreach > 0f) { return; }
                IsBreached = true;
            }
            if (!HasReserves) { return; }
            _nextWave -= delta;
            if (_nextWave > 0f) { return; }

            // 二体ずつ。奪還しても出撃済みの敵や使った増援枠は巻き戻さない。
            for (int i = 0; i < 2 && HasReserves; i++)
            {
                reinforcements[ReinforcementCount++].gameObject.SetActive(true);
            }
            _nextWave = waveInterval;
        }

        private void ShowSeal(int lit)
        {
            if (_litTiles == lit) { return; }
            _litTiles = lit;
            sigil.SetActive(lit > 0);
            for (int i = 0; i < ring.Length; i++)
            {
                ring[i].sharedMaterial = i < lit ? intact : broken;
            }
        }

        private void RestoreSeal()
        {
            _occupiedSeconds = 0f;
            _nextWave = 0f;
            IsBreached = false;
            ShowSeal(ring.Length);
        }

        private void Withdraw()
        {
            if (!_deployed) { return; }
            _deployed = false;
            _ordered = false;
            RestoreSeal();
            ReinforcementCount = 0;
            Battle.WithdrawToStart();
            formation.SetActive(false);
        }
    }
}
