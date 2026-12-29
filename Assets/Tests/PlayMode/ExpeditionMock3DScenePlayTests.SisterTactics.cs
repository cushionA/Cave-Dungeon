#if UNITY_EDITOR
using System.Collections;
using System.Linq;
using UnityEngine.UIElements;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    public sealed partial class ExpeditionMock3DScenePlayTests
    {
        private static void SelectTacticsOption(VisualElement root, string text)
        {
            Button button = root.Q("dialog-layer").Children().Last().Query<Button>().ToList()
                .Single(option => option.text == text);
            Assert.IsTrue(button.enabledInHierarchy);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }

        [UnityTest]
        public IEnumerator TacticsTable_Homing_OffersNearestEnemyForAuthoredMode()
            => VerifyHomingTactic(addMode: false);

        [UnityTest]
        public IEnumerator TacticsTable_Homing_NewModeUsesExistingTargetAndNewShortcut()
            => VerifyHomingTactic(addMode: true);

        private IEnumerator VerifyHomingTactic(bool addMode)
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var controller = sister.GetComponent<CompanionController3D>();
            var editor = Find<CompanionAISettingsController>("Expedition companion AI settings");
            editor.OpenFor(controller);
            yield return null;
            var root = editor.GetComponent<UIDocument>().rootVisualElement;
            int index = addMode ? controller.GetAIConfig().modes.Length : 0;
            if (addMode)
            {
                Button add = root.Q<Button>(className: "mode-slot--add");
                using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
                submit.target = add;
                add.SendEvent(submit);
            }
            Submit(root, $"mode-edit-{index}");
            Assert.IsNull(root.Q("suggest-nearest-enemy"));
            SelectTacticsOption(root, "＋ 行動を追加");
            SelectTacticsOption(root, "詠唱/発射");
            SelectTacticsOption(root, "追尾弾");
            SelectTacticsOption(root, "保存");
            if (addMode) { Assert.IsNull(root.Q("suggest-nearest-enemy")); }
            else { Submit(root, "suggest-nearest-enemy"); }
            SelectTacticsOption(root, "保存");
            if (addMode)
            {
                Submit(root, "shortcut-tab-button");
                var choice = root.Q<DropdownField>("shortcut-dropdown-0");
                choice.index = index + 1;
                Assert.AreEqual(root.Q<Button>($"mode-edit-{index}").text, choice.value);
            }
            Submit(root, "save-button");
            Submit(root, "back-button");
            var mode = controller.GetAIConfig().modes[index];
            Assert.AreEqual(0, mode.targetRules.Single().actionIndex);
            Assert.AreEqual(TargetSortKey.Distance, mode.targetSelects.Single().sortKey);
            Assert.AreEqual(CharacterBelong.Enemy, mode.targetSelects[0].filter.belong);
            var homing = mode.actions[mode.actionRules.Single().actionIndex];
            Assert.AreEqual(ActionExecType.Cast, homing.execType);
            Assert.AreEqual(sister.GetComponent<EncounterCombatant3D>().Attack.PersistentId, homing.actionDefinitionId);
            if (addMode)
            {
                Assert.IsTrue(controller.TryActivateTacticShortcut(knight, 0));
                for (int i = 0; i < 50 && controller.ActiveModeIndex != index; i++) { yield return new WaitForFixedUpdate(); }
                Assert.AreEqual(index, controller.ActiveModeIndex);
            }
            var combat = Find<EncounterCombat3D>("East bridge battle");
            var shield = Find<CharacterActor3D>("Shield ally A");
            shield.gameObject.SetActive(true);
            var enemy = Find<CharacterActor3D>("Enemy vanguard A");
            yield return EnterSisterBattle(knight, combat, sister);
            ArrangeBridgeAttacks(combat, shield, sister, enemy, 7f);
            Assert.IsTrue(GameManager.StatusEffects.Apply(shield.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 5f }));
            bool fired = false;
            using var starts = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind == ActionSignalKind.Started && notice.execution.ownerRef == sister.Actor
                    && notice.execution.targetRef == enemy.Actor) { fired = true; }
            });
            for (int i = 0; i < 100 && !fired; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(fired, "射程内の敵を狙って追尾弾を撃つ");
        }

        [UnityTest]
        public IEnumerator BridgeSister_UneditedEscortsKnightAndFollowsTheShieldHit()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var combat = Find<EncounterCombat3D>("East bridge battle");
            var sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var shield = Find<CharacterActor3D>("Shield ally A");
            shield.gameObject.SetActive(true);
            var enemy = Find<CharacterActor3D>("Enemy vanguard A");
            Assert.IsFalse(GameManager.CompanionAISettings.TryGetConfirmed("expedition.sister", out _));
            yield return EnterSisterBattle(knight, combat, sister);

            yield return WalkNear(knight, new Vector3(17f, 0, -10.33f));
            for (int i = 0; i < 50; i++) { yield return new WaitForFixedUpdate(); }
            Assert.Less((sister.Motor.FeetPosition - knight.Motor.FeetPosition).sqrMagnitude, 3f * 3f,
                "戦術が未編集のときは、接敵するまで騎士に同行する");

            ArrangeBridgeAttacks(combat, shield, sister, enemy, 4f);
            // 攻撃枠が空いていても、先行役が動けない間は追撃しない。
            Assert.IsTrue(GameManager.StatusEffects.Apply(shield.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 3f }));
            Assert.IsTrue(combat.TryIssue(knight, BroadcastAction.FocusFire, enemy.Actor));
            var execution = GameManager.Actions.Execution;
            bool shieldHit = false;
            bool sisterHit = false;
            long shieldGroup = 0;
            bool earlyShot = false;
            using var starts = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind != ActionSignalKind.Started || notice.execution.targetRef != enemy.Actor) { return; }
                if (notice.execution.ownerRef == shield.Actor) { shieldGroup = notice.execution.groupId; }
                if (notice.execution.ownerRef == sister.Actor)
                {
                    earlyShot |= !shieldHit || shieldGroup == 0 || execution.IsGroupActive(shieldGroup);
                }
            });
            void Observe(DamageResult hit, int from, int to)
            {
                if (hit.defenderRef != enemy.Actor || hit.totalDamage <= 0) { return; }
                if (hit.attackerRef == shield.Actor) { shieldHit = true; }
                if (hit.attackerRef == sister.Actor) { sisterHit = true; }
            }
            GameManager.Events.OnDamageDealtEvent += Observe;
            try
            {
                for (int i = 0; i < 10; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsFalse(earlyShot);
                Assert.IsTrue(GameManager.StatusEffects.Remove(shield.Actor.Hash, StatusEffectId.Freeze));
                for (int i = 0; i < 150 && !sisterHit; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsTrue(shieldHit, "盾兵が集中攻撃の指定相手に命中する");
                Assert.IsFalse(earlyShot, "盾兵の命中と実行グループ終了を待ってから追撃する");
                Assert.IsTrue(sisterHit, "シスターも同じ相手に命中する");
            }
            finally { GameManager.Events.OnDamageDealtEvent -= Observe; }
        }

        [UnityTest]
        public IEnumerator BridgeSister_PreviousShotIdMapsOnlyToEquippedSuccessor()
        {
            yield return LoadMock();
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            CompanionController3D controller = sister.GetComponent<CompanionController3D>();
            const string previous = "0f499d332469dacda9f7a0237ee3f600";
            CompanionAIConfig config = new CompanionAIConfig
            {
                modes = new[] { new AIMode { actions = new[]
                {
                    new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = previous, paramId = 3 },
                    new ActionSlot { execType = ActionExecType.Cast, actionDefinitionId = "other", paramId = 0 },
                } } },
            };
            controller.SetAIConfig(config);
            ActionSlot[] slots = controller.GetAIConfig().modes[0].actions;
            Assert.AreEqual(sister.GetComponent<EncounterCombatant3D>().Attack.PersistentId, slots[0].actionDefinitionId);
            Assert.AreEqual(0, slots[0].paramId);
            Assert.AreEqual("other", slots[1].actionDefinitionId);
            Assert.AreEqual(previous, config.modes[0].actions[0].actionDefinitionId);
        }

        [UnityTest]
        public IEnumerator BridgeSister_WithoutEnoughMpFollowsKnightPastVisibleTarget()
        {
            yield return LoadMock();
            CharacterActor3D knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            EncounterCombat3D combat = Find<EncounterCombat3D>("East bridge battle");
            CharacterActor3D sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            CharacterActor3D enemy = Find<CharacterActor3D>("Enemy vanguard A");
            yield return EnterSisterBattle(knight, combat, sister);
            PlaceKnight(sister, new Vector3(14f, .04f, -10.33f));
            PlaceKnight(enemy, new Vector3(17f, .04f, -8f));
            sister.transform.rotation = Quaternion.LookRotation(Vector3.right);
            Assert.IsTrue(GameManager.StatusEffects.Apply(enemy.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 5f }));
            Physics.SyncTransforms();
            float initial = (sister.Motor.FeetPosition - knight.Motor.FeetPosition).magnitude;
            for (int i = 0; i < 16; i++)
            {
                GameManager.Data.GetResources(sister.Actor.Hash).currentMp = 5f;
                yield return new WaitForFixedUpdate();
            }
            Assert.Less((sister.Motor.FeetPosition - knight.Motor.FeetPosition).magnitude, initial - .5f);
        }

        [UnityTest]
        public IEnumerator BridgeSister_ConfirmedShotWaitsForTheAlliedAttackSlot()
        {
            yield return LoadMock();
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var combat = Find<EncounterCombat3D>("East bridge battle");
            var sister = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var shield = Find<CharacterActor3D>("Shield ally A");
            shield.gameObject.SetActive(true);
            var enemy = Find<CharacterActor3D>("Enemy vanguard A");
            yield return EnterSisterBattle(knight, combat, sister);
            ArrangeBridgeAttacks(combat, shield, sister, enemy, 7f);
            var leader = shield.GetComponent<EncounterCombatant3D>();
            Assert.IsTrue(combat.TryTacticAttack(shield, enemy.Actor, leader.Attack, leader.AttackRange, 18f, out long strike));
            var execution = GameManager.Actions.Execution;
            Assert.IsTrue(execution.TryGetGroupId(strike, out long group));

            var shot = sister.GetComponent<EncounterCombatant3D>().Attack;
            sister.GetComponent<CompanionController3D>().ConfirmAIConfig(new CompanionAIConfig
            {
                modes = new[] { new AIMode
                {
                    targetRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    targetSelects = new[] { new AITargetSelect { sortKey = TargetSortKey.Distance,
                        filter = new TargetFilter { belong = CharacterBelong.Enemy } } },
                    actions = new[] { new ActionSlot { execType = ActionExecType.Attack, actionDefinitionId = shot.PersistentId } },
                    actionRules = new[] { new AIRule { actionIndex = 0, probability = 100 } },
                    defaultActionIndex = -1, judgeInterval = new Vector2(.02f, .02f),
                } },
            });
            int waited = 0;
            bool fired = false;
            bool overlapped = false;
            using var starts = GameManager.Events.OnActionExecution.Subscribe(notice =>
            {
                if (notice.kind != ActionSignalKind.Started || notice.execution.ownerRef != sister.Actor
                    || notice.execution.targetRef != enemy.Actor) { return; }
                fired = true;
                overlapped |= execution.IsGroupActive(group);
            });
            for (int i = 0; i < 80 && !fired; i++)
            {
                yield return new WaitForFixedUpdate();
                if (execution.IsGroupActive(group)) { waited++; }
            }
            Assert.That(waited, Is.GreaterThanOrEqualTo(5), "味方の攻撃中に複数回の戦術判定を通す");
            Assert.IsFalse(overlapped, "同じ敵の攻撃枠を同時に使わない");
            Assert.IsTrue(fired, "攻撃枠が空けば確定した射撃を同じ敵へ実行する");
        }

        [UnityTest]
        public IEnumerator BridgeSister_WithdrawalAndSlotReloadRestoreGuardAndOrderPriority()
        {
            yield return LoadMock(makeActive: true);
            var knight = Find<CharacterActor3D>("[PLACEHOLDER] Knight");
            var combat = Find<EncounterCombat3D>("East bridge battle");
            var actor = Find<CharacterActor3D>("[PLACEHOLDER] Expedition sister");
            var sister = actor.GetComponent<CompanionController3D>();
            var original = sister.GetAIConfig();
            var config = sister.GetAIConfig();
            config.modes = new[] { new AIMode
            {
                modeName = "東橋の防御",
                actions = new[] { new ActionSlot { execType = ActionExecType.Sustained,
                    paramId = (int)SustainedAction.Guard, paramValue = .12f } },
                actionRules = new[] { new AIRule { probability = 100, actionIndex = 0 } },
                defaultActionIndex = -1, judgeInterval = new Vector2(.05f, .05f),
            } };
            sister.ConfirmAIConfig(config);
            bool Guarding() => GameManager.Data.GetDefenseState(actor.Actor.Hash).isGuarding;
            IEnumerator CheckGuard()
            {
                Assert.AreEqual("東橋の防御", sister.GetAIConfig().modes[0].modeName);
                for (int i = 0; i < 60 && !Guarding(); i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsTrue(Guarding());
            }
            IEnumerator DefendPoint()
            {
                Assert.IsTrue(combat.TryIssue(knight, BroadcastAction.DefendPoint,
                    position: knight.Motor.FeetPosition, surface: knight.Motor.Ground.Surface));
                for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
                Assert.AreEqual(BroadcastAction.DefendPoint, combat.ActiveOrder);
                Assert.IsFalse(Guarding(), "地点防衛を個別戦術より優先する");
            }

            yield return CheckGuard();
            yield return EnterSisterBattle(knight, combat, actor);
            yield return CheckGuard();
            yield return DefendPoint();
            yield return WalkNear(knight, new Vector3(5.7f, 0, -10.33f));
            Assert.IsFalse(combat.GetComponent<EncounterGoal3D>().IsRunning);
            Assert.IsNull(combat.ActiveOrder);
            yield return CheckGuard();

            var saves = GameManager.Saves;
            var store = new SaveDataStore(_saveDirectory);
            Assert.IsTrue(store.TryWriteToDisk(saves.Save(0)));
            sister.ConfirmAIConfig(original);
            for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(Guarding());
            saves.SetSlotData(0, store.ReadFromDisk(0));
            Assert.IsTrue(saves.Load(0));
            yield return CheckGuard();
            yield return EnterSisterBattle(knight, combat, actor);
            yield return CheckGuard();
            yield return DefendPoint();
            Assert.IsTrue(combat.TryIssue(knight, BroadcastAction.ReleaseOrder));
            yield return CheckGuard();

            yield return DefendPoint();
            var captain = Find<CharacterActor3D>("[PLACEHOLDER] Enemy caster");
            var strike = new AttackMotionData { motionValue = 100f, attackElement = Element.Slash };
            Assert.IsTrue(CombatDataHelper.TryCaptureAttack(knight.ObjectHash, strike,
                GameManager.Data, GameManager.Actors, out var context));
            var damage = CombatDataHelper.BuildDamageData(knight.ObjectHash, captain.ObjectHash, strike, context.AttackStats);
            context.ApplyTo(ref damage, captain.Actor);
            Assert.IsTrue(captain.GetComponent<DamageReceiver>().ReceiveDamage3D(damage, knight.transform.position).isKill);
            PlaceKnight(knight, Find<Transform>("Knight goal").position + Vector3.up * .04f);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(ChallengeState.Completed, combat.GetComponent<EncounterGoal3D>().Result.state);
            Assert.IsNull(combat.ActiveOrder);
            yield return CheckGuard();

            // 探索の号令は出撃した編成で受ける。騎士は旗の位置、シスターはまだ橋の手前にいる。
            var deployment = actor.GetComponent<ExpeditionSummonDeployment3D>();
            const string species = "goblin-engineer";
            const string quest = "test.mine-survey.report";
            Assert.IsTrue(GameManager.ExpeditionAid.TryComplete(quest,
                new[] { new ExpeditionAidUnlocks.Completion(quest, species) }));
            var squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection(species, 1) }));
            Assert.IsTrue(deployment.TryDeployConfirmed());
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.Rally));
            for (int i = 0; i < 12; i++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(BroadcastAction.Rally, deployment.ActiveExplorationOrder);
            Assert.IsFalse(Guarding(), "勝利後の探索でも集合を個別戦術より優先する");
            Assert.IsTrue(deployment.TryIssueExplorationOrder(knight, BroadcastAction.ReleaseOrder));
            yield return CheckGuard();
        }

        private static IEnumerator EnterSisterBattle(CharacterActor3D knight, EncounterCombat3D combat, CharacterActor3D sister)
        {
            knight.GetComponent<PlayerCharacterInput3D>().enabled = false;
            yield return WalkNear(knight, new Vector3(5.8f, 0, -10.33f));
            yield return WalkNear(knight, new Vector3(9.5f, 0, -10.33f));
            Assert.IsTrue(combat.Drives(sister));
            Assert.IsNull(combat.ActiveOrder);
        }

        private void ArrangeBridgeAttacks(EncounterCombat3D combat, CharacterActor3D shield, CharacterActor3D sister,
            CharacterActor3D enemy, float shotDistance)
        {
            // 橋の入口側で、別の敵の接近やほかの味方の割り込みだけを除く。
            foreach (var member in Find<Transform>("3D combatants").GetComponentsInChildren<EncounterCombatant3D>())
            {
                if (member.Actor != shield && member.Actor != enemy && member.Actor != sister) { combat.Unregister(member); }
            }
            Assert.IsTrue(GameManager.StatusEffects.Apply(enemy.Actor.Hash,
                new StatusEffectInfo { effect = StatusEffectId.Freeze, duration = 5f }));
            var target = new Vector3(17f, .04f, -5f);
            PlaceKnight(enemy, target);
            PlaceKnight(shield, target - Vector3.forward * 1.25f);
            PlaceKnight(sister, target - Vector3.right * shotDistance);
            shield.transform.rotation = Quaternion.identity;
            sister.transform.rotation = Quaternion.LookRotation(Vector3.right);
            foreach (var actor in new[] { enemy, shield, sister })
            {
                actor.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                Assert.IsTrue(actor.Motor.IsGrounded, actor.name);
            }
            Physics.SyncTransforms();
        }
    }
}
#endif
