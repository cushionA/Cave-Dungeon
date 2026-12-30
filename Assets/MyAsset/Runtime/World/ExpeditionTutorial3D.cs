using Game.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

namespace Game.Runtime
{
    /// <summary>新規データの騎士を訓練場に送り、出発時に野営地の最初の記録を作る。</summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(PlayerCharacterInput3D))]
    public sealed class ExpeditionTutorial3D : MonoBehaviour
    {
        private const string k_Path = ExpeditionSceneLoading.TrainingPath;
        [SerializeField] private ExpeditionAutosave3D autosave;

        private enum Lesson { Loading, Move, Look, Guard, Dodge, Strike, Hit, Departure }
        private Lesson _lesson;
        private ExpeditionTutorialCourse3D _course;
        private PlayerCharacterInput3D _controls;
        private PlayerInput _input;
        private CharacterActor3D _knight;
        private Vector3 _camp;
        private Quaternion _facing;
        private string _scheme;
        private bool _refresh;
        private ulong _slot, _load;

        internal void BeginTraining()
        {
            _controls = GetComponent<PlayerCharacterInput3D>();
            _input = GetComponent<PlayerInput>();
            _knight = GetComponent<CharacterActor3D>();
            _camp = transform.position;
            _facing = transform.rotation;
            _slot = GameManager.Saves.ActiveSlotRevision;
            _load = GameManager.Saves.LoadRevision;
            _lesson = Lesson.Loading;
            _controls.enabled = false;
            _controls.TrainingHint = "出発前の稽古　訓練場を準備中";
            enabled = true;
            if (!GameManager.LevelStreaming.RequestAreaLoad(k_Path)) { Leave(false); }
        }

        private void Update()
        {
            if (_controls == null) { return; }
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (streaming == null || streaming.Orchestrator == null) { return; }
            if (_slot != GameManager.Saves.ActiveSlotRevision || _load != GameManager.Saves.LoadRevision)
            {
                Leave(false);
                return;
            }
            if (_lesson == Lesson.Loading)
            {
                if (streaming.Orchestrator.IsAreaLoadPending(k_Path)) { return; }
                Scene area = streaming.GetLoadedAreaByPath(gameObject.scene, k_Path);
                if (area.isLoaded && streaming.Orchestrator.IsAvailableArea(k_Path))
                {
                    foreach (GameObject root in area.GetRootGameObjects())
                    {
                        if (root.TryGetComponent(out _course)) { break; }
                    }
                }
                if (_course == null || !_course.IsReady)
                {
                    Debug.LogWarning("訓練場を準備できないため野営地から開始します。", this);
                    Leave(false);
                    return;
                }
                ExpeditionSavePoint3D.PlaceKnight(_knight, _course.StartPosition, Quaternion.identity);
                _controls.enabled = true;
                InputSystem.onActionChange += RefreshBindings;
                Show(Lesson.Move);
                return;
            }
            if (_course == null || _course.Leaving)
            {
                Leave(_course != null);
                return;
            }
            if (_input.currentActionMap?.name != "Player") { return; }
            if (_scheme != _input.currentControlScheme || _refresh) { Show(_lesson); }

            // 課題は行動に追従する。操作を割り当てられない人も、北の門まで歩けば出発できる。
            float z = transform.position.z;
            if (z > _course.TargetZ + 8) { Show(Lesson.Departure); return; }
            if (_course.Hit) { Show(Lesson.Hit); return; }
            if (z > _course.TargetZ - 9) { Show(Lesson.Strike); return; }
            InputActionMap controls = _input.currentActionMap;
            switch (_lesson)
            {
                case Lesson.Move when z > _course.StartPosition.z + .4f:
                    Show(Lesson.Look);
                    break;
                case Lesson.Look when controls["Look"].ReadValue<Vector2>().sqrMagnitude > .04f:
                    Show(Lesson.Guard);
                    break;
                case Lesson.Guard when controls["Guard"].IsPressed():
                    Show(Lesson.Dodge);
                    break;
                case Lesson.Dodge when controls["Sprint"].WasReleasedThisFrame():
                    Show(Lesson.Strike);
                    break;
            }
        }

        private void RefreshBindings(object changed, InputActionChange change)
        {
            if (change == InputActionChange.BoundControlsChanged && ReferenceEquals(changed, _input.actions)) { _refresh = true; }
        }

        private void Show(Lesson lesson)
        {
            if (_lesson == lesson && !_refresh && _scheme == _input.currentControlScheme) { return; }
            _lesson = lesson;
            _scheme = _input.currentControlScheme;
            _refresh = false;
            string Key(string name) => ExpeditionTutorialBindings.Show(_input, name);
            _controls.TrainingHint = lesson switch
            {
                Lesson.Move => $"稽古 1/5　{Key("Move")} で青緑の矢印へ移動　左の金で省略",
                Lesson.Look => $"稽古 2/5　{Key("Look")} で視点を動かし、奥の赤い的を探そう",
                Lesson.Guard => $"稽古 3/5　{Key("Guard")} を押してガード　敵の方を向こう",
                Lesson.Dodge => $"稽古 4/5　移動中に {Key("Sprint")} を短く押して回避　長押しで疾走",
                Lesson.Strike => $"稽古 5/5　赤い的に近づいて {Key("Attack")} で弱攻撃　{Key("HeavyAttack")} で強攻撃",
                Lesson.Hit => "命中！　旅の途中でも赤い火薬を狙おう　青緑の矢印に沿って北へ",
                _ => $"門の金の菱形へ　{Key("Interact")} で調べる　野営地では {Key("Menu")} から薬をベルトへ"
            };
        }

        private void Leave(bool save)
        {
            LevelStreamingController streaming = GameManager.LevelStreaming;
            if (!streaming.Orchestrator.TryActivateLoadedArea(streaming.Orchestrator.PersistentScene)) { return; }
            ExpeditionSavePoint3D.PlaceKnight(_knight, _camp, _facing);
            if (streaming.Orchestrator.IsLoaded(k_Path)) { streaming.RequestAreaUnload(k_Path); }
            enabled = false;
            if (save) { autosave.SaveTrainingExit(); }
        }

        private void OnDisable()
        {
            InputSystem.onActionChange -= RefreshBindings;
            if (_controls != null)
            {
                _controls.TrainingHint = null;
                if (_lesson == Lesson.Loading) { _controls.enabled = true; }
            }
            _controls = null;
            _course = null;
        }
    }
}
