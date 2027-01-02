#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.LowLevel;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class LongExpeditionPlayTests
    {
        [UnityTest]
        public IEnumerator DawnBattlefield_SealBattleIsOptionalAndResetsOnWithdrawal()
        {
            TotalWarPurificationEncounter3D battle = All<TotalWarPurificationEncounter3D>(_entrance).SingleOrDefault();
            Assert.IsNotNull(battle, "野営地から任意で挑戦できる封印戦");
            Assert.IsFalse(battle.IsRunning);
            CharacterActor3D source = CourtActor("Blight source");
            Assert.IsFalse(source.gameObject.activeInHierarchy);
            PlaceAt(-27f);
            yield return SettleParty();
            Assert.IsTrue(battle.IsRunning);
            Assert.IsTrue(source.IsAlive);
            ActorRef initial = source.Actor;
            DawnPurificationCourt3D court = battle.GetComponent<DawnPurificationCourt3D>();
            Assert.IsFalse(court.IsBreached);
            Assert.AreEqual(0, court.ReinforcementCount);
            PlaceAt(-18f);
            yield return SettleParty();
            Assert.IsFalse(battle.IsRunning);
            Assert.IsFalse(source.gameObject.activeInHierarchy);
            PlaceAt(-27f);
            yield return SettleParty();
            Assert.IsTrue(battle.IsRunning);
            Assert.AreNotEqual(initial, source.Actor);
            Assert.AreEqual(0f, battle.PurificationProgress);
        }

        private CharacterActor3D CourtActor(string name) =>
            All<CharacterActor3D>(_entrance).Single(a => a.name == name);

        private IEnumerator HoldCourt(int ticks)
        {
            for (int i = 0; i < ticks; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
        }

        private void TakePerch()
        {
            Vector3 position = new Vector3(10f, 2.44f, -56f);
            ExpeditionSavePoint3D.PlaceKnight(_knight, position, Quaternion.LookRotation(new Vector3(-10, 0, -7)));
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_PerchExchangesFireWhileTheEnemyBreaksTheSeal()
        {
            DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(_entrance).Single();
            CharacterActor3D source = CourtActor("Blight source");
            CharacterActor3D shooter = CourtActor("Perch archer");
            PlayerCombatLoadout3D loadout = _knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsTrue(loadout.TryEquipWeapon(4202));
            bool incoming = false, outgoing = false;
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                DamageResult hit = change.result;
                if (hit.hpLost <= 0) { return; }
                incoming |= hit.attackerRef == shooter.Actor && hit.defenderRef == _knight.Actor;
                outgoing |= hit.attackerRef == _knight.Actor && hit.defenderRef == source.Actor;
            });
            TakePerch();
            yield return SettleParty();
            Assert.IsTrue(court.Battle.IsRunning);
            Assert.AreEqual("East perch", _knight.Motor.Ground.Surface.name);
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, loadout.ResolveWeaponAttack(), source.Actor, out _));
            double firedAt = Time.fixedTimeAsDouble;
            for (int i = 0; i < 500 && !court.IsLosingSeal; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(court.IsLosingSeal);
            TestContext.WriteLine($"高台の射撃開始後、敵の単独占拠まで {Time.fixedTimeAsDouble - firedAt:F2} s");
            yield return null;
            Assert.That(Root<ExpeditionHud3D>().Q<Label>("hud-purification").text, Does.Contain("封印崩壊まで"));
            Assert.IsTrue(outgoing && incoming, $"核に命中 {outgoing}　敵射手から被弾 {incoming}");
            Assert.IsTrue(source.IsAlive);
            Assert.AreEqual(0, court.ReinforcementCount);
            for (int i = 0; i < 11 && !court.IsBreached; i++) { yield return HoldCourt(50); }
            Assert.IsTrue(court.IsBreached);
            yield return null;
            Assert.That(Root<ExpeditionHud3D>().Q<Label>("hud-purification").text, Does.Contain("核破壊で勝利"));
            Assert.IsFalse(All<Transform>(_entrance).Single(t => t.name == "Seal lattice").gameObject.activeSelf);
            Assert.AreEqual(2, court.ReinforcementCount);
            Assert.IsTrue(CourtActor("Seal reserve 1").IsAlive);
            Assert.IsTrue(CourtActor("Seal reserve 2").IsAlive);
            Assert.IsFalse(CourtActor("Seal reserve 3").gameObject.activeInHierarchy);
            PlaceAt(-16f);
            yield return SettleParty();
            Assert.IsFalse(court.IsBreached);
            Assert.AreEqual(0, court.ReinforcementCount);
            PlaceAt(-27f);
            yield return SettleParty();
            Assert.IsFalse(CourtActor("Seal reserve 1").gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_SisterFollowsIntoBattleCooperatesAndAttacks()
        {
            CompanionController3D companion = All<CompanionController3D>(_entrance).Single();
            CharacterActor3D sister = companion.GetComponent<CharacterActor3D>();
            DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(_entrance).Single();
            bool hit = false;
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (change.result.attackerRef == sister.Actor && change.result.hpLost > 0) { hit = true; }
            });
            PlaceAt(-27f);
            for (int i = 0; i < 300 && Vector3.Distance(sister.transform.position, _knight.transform.position) > 3; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(court.Battle.IsRunning);
            Assert.Less(Vector3.Distance(sister.transform.position, _knight.transform.position), 3f);
            Assert.IsTrue(companion.TryCooperate(_knight));
            Assert.IsTrue(companion.IsCooperating);
            Assert.Greater(GameManager.Data.GetStatusEffects(_knight.Actor.Hash).DefenseMultiplier, 1f);
            int attempts = 0;
            using System.IDisposable signals = GameManager.Events.OnActionExecution.Subscribe(e =>
            {
                if (e.kind == ActionSignalKind.Started && e.execution.ownerRef == sister.Actor) { attempts++; }
            });
            PlaceAt(-41f, 2f);
            for (int i = 0; i < 10 && !hit; i++) { yield return HoldCourt(50); }
            Assert.IsTrue(hit, $"シスター {sister.transform.position} 試行 {attempts} 騎士 {_knight.transform.position}");
            Assert.IsTrue(court.Battle.IsRunning);
        }

        private List<ExpeditionSummonDeployment3D.DeployedSummon> DeployCourtEngineers(bool split = false)
        {
            ExpeditionSummonLifecycleProfile.PrepareTwoEngineers();
            if (split)
            {
                const string engineer = ExpeditionSummonLifecycleProfile.Species;
                ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
                Assert.IsTrue(squad.TryConfirm(new[]
                {
                    new ExpeditionSquad.Selection(engineer, 2, 0),
                    new ExpeditionSquad.Selection(engineer, 2, 1),
                }));
            }
            ExpeditionSummonDeployment3D party = All<ExpeditionSummonDeployment3D>(_entrance).Single();
            Assert.IsTrue(party.TryDeployConfirmed());
            List<ExpeditionSummonDeployment3D.DeployedSummon> units = new();
            party.CopyActiveSummons(units);
            Assert.AreEqual(split ? 4 : 2, units.Count);
            Assert.AreEqual(2, units.Count(unit => unit.Team == 0));
            Assert.AreEqual(split ? 2 : 0, units.Count(unit => unit.Team == 1));
            return units;
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_LockedCoreReceivesSquadFocusFromPerch()
            => IssueFocusFromPerch(false);

        [UnityTest]
        public IEnumerator DawnBattlefield_LockedCoreDrawsGuardsFromHomeSeal()
            => IssueFocusFromPerch(true);

        [UnityTest]
        public IEnumerator DawnTeams_EngineersHoldSealWhileSecondTeamAttacksLockedCore()
            => IssueFocusFromPerch(true, true);

        [UnityTest]
        public IEnumerator DawnTeams_ExplorationOrdersAreIndependentUntilExplicitAll()
        {
            List<ExpeditionSummonDeployment3D.DeployedSummon> units = DeployCourtEngineers(true);
            ExpeditionSummonDeployment3D party = All<ExpeditionSummonDeployment3D>(_entrance).Single();
            PlaceAt(-12f);
            yield return SettleParty();
            BattlefieldSituationTracker tracker = new();
            using System.IDisposable listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipt =>
            {
                if (receipt.Status == FieldOrderReceiptStatus.Accepted)
                {
                    tracker.RecordFieldOrderReceipt(receipt, Time.unscaledTimeAsDouble);
                }
            });
            Assert.IsTrue(party.TryIssueExplorationOrder(_knight, BroadcastAction.DefendPoint,
                position: _knight.Motor.FeetPosition, surface: _knight.Motor.Ground.Surface));
            yield return new WaitForFixedUpdate();
            yield return new WaitForFixedUpdate();
            Assert.IsTrue(units.All(unit => party.IsFollowingExplorationOrder(unit.Actor)));
            Assert.AreEqual(4, tracker.OrderNotice.Count, "両隊で受理した4体を1つの号令として数える");
            Assert.IsFalse(party.TryIssueExplorationOrder(_knight, BroadcastAction.ReleaseOrder, team: 3));
            Assert.IsTrue(party.TryIssueExplorationOrder(_knight, BroadcastAction.ReleaseOrder, team: 1));
            Assert.IsTrue(units.All(unit => party.IsFollowingExplorationOrder(unit.Actor) == (unit.Team == 0)));
            Assert.IsTrue(party.TryIssueExplorationOrder(_knight, BroadcastAction.ReleaseOrder));
            Assert.IsFalse(units.Any(unit => party.IsFollowingExplorationOrder(unit.Actor)));
        }

        [UnityTest]
        public IEnumerator DawnTeams_KeyboardPreparesOneAllTeamsCommandThenReturnsToIndividual()
        {
            DeployCourtEngineers(true);
            PlaceAt(-12f);
            yield return SettleParty();
            PlayerCharacterInput3D controls = _knight.GetComponent<PlayerCharacterInput3D>();
            ExpeditionSummonDeployment3D party = All<ExpeditionSummonDeployment3D>(_entrance).Single();
            Assert.IsTrue(party.TryIssueExplorationOrder(_knight, BroadcastAction.DefendPoint,
                position: _knight.Motor.FeetPosition, surface: _knight.Motor.Ground.Surface));
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new();
            Keyboard keys = InputSystem.AddDevice<Keyboard>();
            Mouse mouse = InputSystem.AddDevice<Mouse>();
            try
            {
                _knight.GetComponent<PlayerInput>().SwitchCurrentControlScheme("Keyboard&Mouse", keys, mouse);
                controls.enabled = true;
                yield return null;
                Assert.IsTrue(GameManager.CombatLoadout.TryAssignFieldOrder(0, BroadcastAction.ReleaseOrder));
                Assert.AreEqual(0, controls.SelectedTeam);
                Send(Key.F);
                yield return new WaitForSecondsRealtime(.4f);
                Send(Key.F, Key.UpArrow);
                Send(Key.F);
                Send();
                Assert.AreEqual(-1, controls.SelectedTeam);
                Assert.IsTrue(party.TryReadExplorationOrder(_knight.Actor, out _, out _, 0));
                Assert.IsTrue(party.TryReadExplorationOrder(_knight.Actor, out _, out _, 1));
                Send(Key.F);
                Send();
                Assert.AreEqual(0, controls.SelectedTeam);
                Assert.IsFalse(party.TryReadExplorationOrder(_knight.Actor, out _, out _, 0));
                Assert.IsFalse(party.TryReadExplorationOrder(_knight.Actor, out _, out _, 1));
            }
            finally
            {
                controls.enabled = false;
                InputSystem.RemoveDevice(mouse);
                InputSystem.RemoveDevice(keys);
            }

            void Send(params Key[] pressed)
            {
                InputSystem.QueueStateEvent(keys, new KeyboardState(pressed));
                InputSystem.Update();
            }
        }

        private IEnumerator ApproachPerch(EncounterCombat3D battle, Transform seal, int? guardTeam)
        {
            PlaceAt(-23f);
            yield return HoldCourt(200);
            PlaceAt(-26f, 2f);
            yield return SettleParty();
            if (guardTeam.HasValue)
            {
                Assert.IsTrue(battle.TryIssue(_knight, BroadcastAction.DefendPoint, position: seal.position,
                    surface: _knight.Motor.Ground.Surface, team: guardTeam.Value));
                yield return HoldCourt(90);
            }
            TakePerch();
            yield return SettleParty();
        }

        [UnityTest]
        public IEnumerator DawnTeams_TwentyEngineersAttackInThreeTeams() => AttackWithBlessing(5);

        [UnityTest]
        public IEnumerator DawnTeams_FortyEngineersAttackInThreeTeams() => AttackWithBlessing(10);

        private IEnumerator AttackWithBlessing(int perTeam)
        {
            ExpeditionSummonDeployment3D party = DeployBlessedEngineers(perTeam);
            List<ExpeditionSummonDeployment3D.DeployedSummon> units = new();
            party.CopyActiveSummons(units);
            Assert.AreEqual(4 * perTeam, units.Count);
            DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(_entrance).Single();
            EncounterCombat3D battle = court.GetComponent<EncounterCombat3D>();
            Transform seal = All<Transform>(_entrance).Single(t => t.name == "Purification circle");
            yield return ApproachPerch(battle, seal, guardTeam: 0);
            ActorRef target = CourtActor("Blight source").Actor;
            double start = Time.fixedTimeAsDouble;
            double? firstHit = null;
            int damageTotal = 0;
            HashSet<ActorRef> attackers = new();
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                DamageResult hit = change.result;
                if (hit.defenderRef != target || hit.hpLost <= 0
                    || !units.Any(u => u.Team != 0 && u.Actor == hit.attackerRef)) { return; }
                firstHit ??= Time.fixedTimeAsDouble - start;
                damageTotal += hit.hpLost;
                attackers.Add(hit.attackerRef);
            });
            for (int team = 1; team < 4; team++)
            {
                Assert.IsTrue(battle.TryIssue(_knight, BroadcastAction.FocusFire, target, team: team));
            }
            int ticks = Mathf.RoundToInt(15f / Time.fixedDeltaTime);
            for (int i = 0; i < ticks && court.Battle.IsRunning; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            TestContext.WriteLine($"工兵{units.Count}体　守備{perTeam}体　核への初撃 {firstHit:F2}秒"
                + $"　命中した個体 {attackers.Count}/{perTeam * 3}　核へのダメージ {damageTotal}"
                + $"　経過 {Time.fixedTimeAsDouble - start:F2}秒　封印崩壊 {court.IsBreached}");
            Assert.Greater(damageTotal, 0, "第2〜4隊への集中攻撃で核に到達する");
        }

        private IEnumerator IssueFocusFromPerch(bool defendFirst, bool split = false)
        {
            List<ExpeditionSummonDeployment3D.DeployedSummon> units = DeployCourtEngineers(split);
            DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(_entrance).Single();
            EncounterCombat3D battle = court.GetComponent<EncounterCombat3D>();
            Transform seal = All<Transform>(_entrance).Single(t => t.name == "Purification circle");
            yield return ApproachPerch(battle, seal, defendFirst ? (split ? 0 : -1) : null);
            CharacterActor3D core = CourtActor("Blight source");
            ActorRef target = core.Actor;
            PlayerCharacterInput3D controls = _knight.GetComponent<PlayerCharacterInput3D>();
            using ExpeditionMock3DScenePlayTests.ModalTestInput routing = new();
            Gamepad pad = InputSystem.AddDevice<Gamepad>();
            try
            {
                PlayerInput input = _knight.GetComponent<PlayerInput>();
                input.SwitchCurrentControlScheme("Gamepad", pad);
                controls.enabled = true;
                yield return null;
                Assert.IsTrue(GameManager.CombatLoadout.TryAssignFieldOrder(0, BroadcastAction.FocusFire));
                Assert.AreEqual(BroadcastAction.FocusFire, controls.ActiveFieldOrder);
                Assert.AreEqual(battle, controls.FindOrderEncounter());
                Camera camera = controls.GameplayCamera;
                camera.transform.position = _knight.Body.bounds.center + Vector3.up;
                camera.transform.LookAt(core.Body.bounds.center);
                Send(GamepadButton.RightStick);
                Send();
                Assert.AreEqual(target, controls.CameraLockTarget, "高台から核をロックオン");
                if (defendFirst)
                {
                    Assert.AreEqual(BroadcastAction.DefendPoint, TeamOrder(split ? 0 : -1), "ロックオンだけでは防衛を解除しない");
                    Assert.IsTrue(units.Any(u => GameManager.Data.GetManaged(u.Actor.Hash) is CharacterActor3D guard
                        && (guard.Motor.FeetPosition - seal.position).sqrMagnitude < 16f), "魔法陣から出発");
                }
                if (split)
                {
                    Assert.AreEqual(0, controls.SelectedTeam);
                    Send(GamepadButton.DpadUp);
                    yield return new WaitForSecondsRealtime(0.4f);
                    Send(GamepadButton.DpadUp, Vector2.down);
                    Send(GamepadButton.DpadUp);
                    Send();
                    Assert.AreEqual(1, controls.SelectedTeam);
                    Assert.AreEqual(target, controls.CameraLockTarget);
                    Assert.IsNull(TeamOrder(1), "宛先の選択だけでは発令しない");
                    Assert.AreEqual(BroadcastAction.DefendPoint, TeamOrder(0));
                }
                Send(GamepadButton.DpadUp);
                Send();
                Assert.AreEqual(BroadcastAction.FocusFire, TeamOrder(split ? 1 : -1), "右スティックの追加入力なしで指示");
                int hits = 0;
                using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
                {
                    if (change.result.defenderRef == target && change.result.hpLost > 0
                        && units.Any(u => (!split || u.Team == 1) && u.Actor == change.result.attackerRef)) { hits++; }
                });
                double start = Time.fixedTimeAsDouble;
                bool climbed = false;
                for (int i = 0; i < 1200 && hits == 0 && court.Battle.IsRunning; i++)
                {
                    foreach (ExpeditionSummonDeployment3D.DeployedSummon unit in units)
                    {
                        if (GameManager.Data.GetManaged(unit.Actor.Hash) is CharacterActor3D soldier
                            && soldier.Motor.Ground.Surface != null && soldier.Motor.Ground.Surface.name == "West breach")
                        {
                            climbed = true;
                        }
                    }
                    yield return new WaitForFixedUpdate();
                }
                TestContext.WriteLine($"高台の号令から {Time.fixedTimeAsDouble - start:F2}秒　騎士 {_knight.Motor.FeetPosition}　工兵命中 {hits}");
                foreach (ExpeditionSummonDeployment3D.DeployedSummon unit in units)
                {
                    CharacterActor3D actor = GameManager.Data.GetManaged(unit.Actor.Hash) as CharacterActor3D;
                    Assert.IsNotNull(actor);
                    TestContext.WriteLine($"工兵 {actor.Motor.FeetPosition}");
                }
                Assert.IsTrue(climbed, "工兵が西坂を上る");
                Assert.Greater(hits, 0, "騎士が高台に残っても工兵は核に命中させる");
                Assert.AreEqual("East perch", _knight.Motor.Ground.Surface.name);
                if (split)
                {
                    Assert.AreEqual(BroadcastAction.DefendPoint, TeamOrder(0));
                    Assert.IsTrue(units.Any(u => u.Team == 0 && battle.HasAcceptedPlayerOrder(u.Actor)
                        && GameManager.Data.GetManaged(u.Actor.Hash) is CharacterActor3D guard
                        && (guard.Motor.FeetPosition - seal.position).sqrMagnitude < 16f), "核に当たった時にも第1隊は魔法陣を守る");
                    Assert.IsTrue(battle.TryIssue(_knight, BroadcastAction.ReleaseOrder, team: 1));
                    Assert.IsNull(TeamOrder(1));
                    Assert.AreEqual(BroadcastAction.DefendPoint, TeamOrder(0));
                }
            }
            finally
            {
                controls.enabled = false;
                InputSystem.RemoveDevice(pad);
            }

            BroadcastAction? TeamOrder(int team)
            {
                battle.TryGetPlayerOrderInfo(out BroadcastAction? action, out _, out _, team);
                return action;
            }

            void Send(GamepadButton? button = null, Vector2 stick = default)
            {
                GamepadState state = new GamepadState { rightStick = stick };
                if (button.HasValue) { state = state.WithButton(button.Value); }
                InputSystem.QueueStateEvent(pad, state);
                InputSystem.Update();
            }
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_GateOrderReachesHomeSealBeforeEnemyAssault()
        {
            List<ExpeditionSummonDeployment3D.DeployedSummon> guards = DeployCourtEngineers();
            PlaceAt(-23f);
            yield return HoldCourt(200);
            PlaceAt(-26f, 2f);
            yield return SettleParty();
            DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(_entrance).Single();
            EncounterCombat3D combat = court.GetComponent<EncounterCombat3D>();
            Transform seal = All<Transform>(_entrance).Single(t => t.name == "Purification circle");
            Assert.IsTrue(combat.TryIssue(_knight, BroadcastAction.DefendPoint, position: seal.position,
                surface: _knight.Motor.Ground.Surface));
            double orderedAt = Time.fixedTimeAsDouble;
            int arrival = -1, invasion = -1;
            for (int i = 1; i <= 400; i++)
            {
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
                if (arrival < 0 && guards.Any(g => combat.HasAcceptedPlayerOrder(g.Actor)
                    && GameManager.Data.GetManaged(g.Actor.Hash) is CharacterActor3D guard
                    && (guard.Motor.FeetPosition - seal.position).sqrMagnitude < 16f)) { arrival = i; }
                if (invasion < 0 && court.Battle.IsPurificationZoneContested) { invasion = i; }
                if (arrival >= 0 && invasion >= 0) { break; }
            }
            string intrusion = invasion < 0 ? "8秒間なし" : $"{invasion * Time.fixedDeltaTime:F2} s";
            TestContext.WriteLine($"南門から魔法陣まで {court.transform.position.z - seal.position.z:F1} m　号令後の守備到着 {arrival * Time.fixedDeltaTime:F2} s　敵侵入 {intrusion}");
            Assert.GreaterOrEqual(arrival, 0, "指示を受けた工兵が魔法陣内に入る");
            Assert.IsTrue(invasion == -1 || arrival < invasion, "開戦時に守備を指示すれば敵の侵入より先に配置できる");
            Assert.That(court.transform.position.z - seal.position.z, Is.InRange(5f, 8f), "撤退境界の手前に出撃の余白を取る");
            yield return WalkWestFlank();
            TestContext.WriteLine($"工兵を残して西坂へ　増援 {court.ReinforcementCount}　封印崩壊まで {court.SecondsToBreach:F2} s");
            Assert.AreEqual(0, court.ReinforcementCount, "工兵が自陣を守る間に騎士が西坂へ到達");
            Assert.IsFalse(court.IsBreached);
            yield return AttackCoreFromWest(court, guards, orderedAt, focusFire: false);
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_GuardsCanRetakeTheCircleButOnlyCoreDestructionWins()
        {
            ExpeditionSummonLifecycleProfile.PrepareTwoEngineers();
            ExpeditionSquad squad = GameManager.GetSubManager<ExpeditionSquadManager>().Squad;
            Assert.IsTrue(squad.TryConfirm(new[] { new ExpeditionSquad.Selection("goblin-engineer", 16) }));
            ExpeditionSummonDeployment3D party = All<ExpeditionSummonDeployment3D>(_entrance).Single();
            DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(_entrance).Single();
            List<ExpeditionSummonDeployment3D.DeployedSummon> summons = new();
            int hits = 0;
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (summons.Any(m => m.Actor == change.result.attackerRef) && change.result.hpLost > 0) { hits++; }
            });
            // 西側に進んで自陣を空け、封印が破れてから部隊を呼んで陣内に戻る。
            PlaceAt(-28f, -13f);
            for (int i = 0; i < 15 && !court.IsBreached; i++) { yield return HoldCourt(50); }
            Assert.IsTrue(court.IsBreached);
            Assert.GreaterOrEqual(court.ReinforcementCount, 2);
            PlaceAt(-26f, 2f);
            yield return SettleParty();
            Assert.IsTrue(party.TryDeployConfirmed());
            party.CopyActiveSummons(summons);
            EncounterCombat3D combat = All<EncounterCombat3D>(_entrance).Single();
            Transform seal = All<Transform>(_entrance).Single(t => t.name == "Purification circle");
            Assert.IsTrue(combat.TryIssue(_knight, BroadcastAction.DefendPoint, position: seal.position,
                surface: _knight.Motor.Ground.Surface));
            yield return HoldCourt(200);
            Assert.IsTrue(summons.Any(m => combat.HasAcceptedPlayerOrder(m.Actor)));
            Assert.IsFalse(combat.HasAcceptedPlayerOrder(All<CompanionController3D>(_entrance).Single().Caster));
            PlayerCombatLoadout3D loadout = _knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsTrue(loadout.TryEquipWeapon(4202));
            AttackInfo bolt = loadout.ResolveWeaponAttack();
            CharacterActor3D[] enemies = All<Transform>(_entrance).Single(t => t.name == "South garrison")
                .GetComponentsInChildren<CharacterActor3D>(true);
            PlaceAt(seal.position.z + 3f, 1f);
            for (int i = 0; i < 950 && (hits == 0 || court.Battle.IsPurificationZoneContested || court.IsBreached); i++)
            {
                if (!GameManager.Actions.IsPrimaryExecuting(_knight.Actor.Hash))
                {
                    CharacterActor3D invader = enemies.FirstOrDefault(e => e.isActiveAndEnabled && e.IsAlive
                        && (e.Motor.FeetPosition - seal.position).sqrMagnitude <= 16f);
                    if (invader != null) { GameManager.Actions.Execute3D(_knight, bolt, invader.Actor, out _); }
                }
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            TestContext.WriteLine($"奪還　工兵の命中 {hits}　増援 {court.ReinforcementCount}　敵侵入 {court.Battle.IsPurificationZoneContested}　再封印 {!court.IsBreached}");
            Assert.Greater(hits, 0, "召喚部隊が自陣で交戦する");
            Assert.IsFalse(court.Battle.IsPurificationZoneContested);
            Assert.IsFalse(court.IsBreached);
            Assert.IsTrue(All<Transform>(_entrance).Single(t => t.name == "Seal lattice").gameObject.activeInHierarchy);
            int total = court.ReinforcementCount;
            yield return HoldCourt(250);
            Assert.AreEqual(total, court.ReinforcementCount);
            Assert.AreEqual(0f, court.Battle.PurificationProgress);
            Assert.IsTrue(court.Battle.IsRunning);
            TakePerch();
            yield return SettleParty();
            CharacterActor3D source = CourtActor("Blight source");
            GameManager.Data.GetResources(source.Actor.Hash).currentHp = 1;
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, loadout.ResolveWeaponAttack(), source.Actor, out _));
            yield return HoldCourt(120);
            Assert.AreEqual(TotalWarVictoryKind.SourceDestroyed, court.Battle.AchievedVictory);
            Assert.Greater(court.Battle.LastRoutedEnemyCount, 0);
            Assert.IsFalse(CourtActor("Perch archer").gameObject.activeInHierarchy);
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_EastRampCanBeClimbedWithTheSister()
        {
            CompanionController3D companion = All<CompanionController3D>(_entrance).Single();
            CharacterActor3D sister = companion.GetComponent<CharacterActor3D>();
            PlaceAt(-27f);
            yield return HoldCourt(140);
            yield return WalkCourt(new Vector3(10, 0, -39));
            yield return WalkCourt(new Vector3(10, 0, -56));
            Assert.AreEqual("East perch", _knight.Motor.Ground.Surface.name);
            for (int i = 0; i < 8 && sister.Motor.FeetPosition.y < 2f; i++) { yield return HoldCourt(25); }
            Assert.That(sister.Motor.FeetPosition.y, Is.GreaterThan(2f), $"シスター {sister.Motor.FeetPosition}");
            Assert.Less(Vector3.Distance(sister.Motor.FeetPosition, _knight.Motor.FeetPosition), 6f);
            yield return WalkCourt(new Vector3(10, 0, -42));
            Assert.AreEqual("Court", _knight.Motor.Ground.Surface.name);
        }

        private IEnumerator WalkWestFlank()
        {
            ActorRef sister = All<CompanionController3D>(_entrance).Single().Caster;
            int dealt = 0;
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                if (change.result.attackerRef == sister) { dealt += change.result.hpLost; }
            });
            yield return WalkCourt(new Vector3(-13f, 0, -34f));
            yield return WalkCourt(new Vector3(-14f, 0, -63f));
            TestContext.WriteLine($"西坂までのシスターの与ダメージ {dealt}");
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_WestRampReachesTheCoreOnFootWithAnUnguardedSeal()
        {
            List<ExpeditionSummonDeployment3D.DeployedSummon> attackers = DeployCourtEngineers();
            CharacterActor3D sister = All<CompanionController3D>(_entrance).Single().GetComponent<CharacterActor3D>();
            DawnPurificationCourt3D court = All<DawnPurificationCourt3D>(_entrance).Single();
            PlaceAt(-23f);
            yield return HoldCourt(200);
            PlaceAt(-26f, 2f);
            yield return SettleParty();
            EncounterCombat3D combat = court.GetComponent<EncounterCombat3D>();
            Assert.IsTrue(combat.TryIssue(_knight, BroadcastAction.Rally));
            double orderedAt = Time.fixedTimeAsDouble;
            yield return WalkWestFlank();
            TestContext.WriteLine($"全員で西坂へ {Time.fixedTimeAsDouble - orderedAt:F2} s　シスター {sister.Motor.FeetPosition}　封印崩壊 {court.IsBreached}");
            Assert.Less(sister.Motor.FeetPosition.z, -36f);
            foreach (ExpeditionSummonDeployment3D.DeployedSummon unit in attackers)
            {
                CharacterActor3D ally = GameManager.Data.GetManaged(unit.Actor.Hash) as CharacterActor3D;
                Assert.IsNotNull(ally);
                TestContext.WriteLine($"工兵 {ally.Motor.FeetPosition}");
                Assert.Less(ally.Motor.FeetPosition.z, -36f, "全員が魔法陣を離れて進軍できる");
            }
            Assert.IsTrue(court.IsLosingSeal || court.IsBreached, "西から攻める間に敵が無人の魔法陣を占拠");
            yield return AttackCoreFromWest(court, attackers, orderedAt, focusFire: true);
        }

        private IEnumerator AttackCoreFromWest(DawnPurificationCourt3D court,
            List<ExpeditionSummonDeployment3D.DeployedSummon> units, double orderedAt, bool focusFire)
        {
            CharacterActor3D sister = All<CompanionController3D>(_entrance).Single().GetComponent<CharacterActor3D>();
            CharacterActor3D source = CourtActor("Blight source");
            ActorRef core = source.Actor;
            int knightDamage = 0, sisterDamage = 0, troopDamage = 0, sisterOther = 0;
            using System.IDisposable damage = GameManager.Events.OnDamageDealt.Subscribe(change =>
            {
                DamageResult hit = change.result;
                if (hit.attackerRef == sister.Actor && hit.defenderRef != core) { sisterOther += hit.hpLost; }
                if (hit.defenderRef != core || hit.hpLost <= 0) { return; }
                if (hit.attackerRef == _knight.Actor) { knightDamage += hit.hpLost; }
                if (hit.attackerRef == sister.Actor) { sisterDamage += hit.hpLost; }
                if (units.Any(unit => unit.Actor == hit.attackerRef)) { troopDamage += hit.hpLost; }
            });
            yield return WalkCourt(new Vector3(-1.5f, 0, -63));
            Assert.AreEqual("Source dais", _knight.Motor.Ground.Surface.name);
            if (focusFire)
            {
                Assert.IsTrue(court.GetComponent<EncounterCombat3D>().TryIssue(_knight, BroadcastAction.FocusFire, core));
            }
            int before = GameManager.Data.GetResources(source.Actor.Hash).currentHp;
            AttackInfo slash = _knight.GetComponent<PlayerCombatLoadout3D>().ResolveWeaponAttack();
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, slash, source.Actor, out _));
            yield return HoldCourt(65);
            Assert.Less(GameManager.Data.GetResources(source.Actor.Hash).currentHp, before);
            int strikes = 1;
            int tick;
            for (tick = 0; tick < 1800 && court.Battle.IsRunning && _knight.IsAlive; tick++)
            {
                if (source.IsAlive && !GameManager.Actions.IsPrimaryExecuting(_knight.Actor.Hash)
                    && GameManager.Actions.Execute3D(_knight, slash, source.Actor, out _)) { strikes++; }
                _knight.Motor.Simulate(Vector3.zero, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            TestContext.WriteLine($"西坂 号令から{Time.fixedTimeAsDouble - orderedAt:F2}秒 接近後{(tick + 65) * Time.fixedDeltaTime:F1}秒 行動{strikes} 核残り{court.Battle.SourceHp} 増援{court.ReinforcementCount}");
            TestContext.WriteLine($"核へのダメージ　騎士 {knightDamage}　シスター {sisterDamage}　工兵 {troopDamage}　シスターの対雑兵ダメージ {sisterOther}　位置 {sister.Motor.FeetPosition}");
            Assert.Greater(knightDamage, 0);
            if (focusFire)
            {
                Assert.Greater(troopDamage, 0, "集合で西を回った工兵が集中攻撃で核を攻撃できる");
                Assert.Greater(sisterDamage, 0, "騎士の集中攻撃命令で工兵とシスターが同じ核を攻撃する");
                Assert.Greater(court.ReinforcementCount, 0, "自陣を奪還せず増援を受けても核破壊で勝てる");
            }
            else
            {
                Assert.AreEqual(0, troopDamage, "工兵は守備を続ける");
            }
            Assert.AreEqual(TotalWarVictoryKind.SourceDestroyed, court.Battle.AchievedVictory);
        }

        private IEnumerator WalkCourt(Vector3 target)
        {
            for (int i = 0; i < 360; i++)
            {
                Vector3 offset = Vector3.ProjectOnPlane(target - _knight.transform.position, Vector3.up);
                if (offset.sqrMagnitude < .16f) { yield break; }
                _knight.Motor.Simulate(offset.normalized, false, Time.fixedDeltaTime);
                yield return new WaitForFixedUpdate();
            }
            Assert.Fail($"目的地 {target} に着けない。騎士 {_knight.transform.position} 床 {_knight.Motor.Ground.Surface?.name}");
        }

        [UnityTest]
        public IEnumerator DawnBattlefield_WallProtectsTheSourceFromThePlaza()
        {
            PlayerCombatLoadout3D loadout = _knight.GetComponent<PlayerCombatLoadout3D>();
            Assert.IsTrue(loadout.TryEquipWeapon(4202));
            ExpeditionSavePoint3D.PlaceKnight(_knight, new Vector3(0, .04f, -40f), Quaternion.LookRotation(Vector3.back));
            yield return SettleParty();
            CharacterActor3D source = CourtActor("Blight source");
            Vector3 muzzle = _knight.transform.position + Vector3.up;
            Vector3 ray = source.transform.position + Vector3.up - muzzle;
            Assert.IsTrue(Physics.Raycast(muzzle, ray, out RaycastHit block, ray.magnitude, LayerMask.GetMask("Ground")));
            Assert.AreEqual("Source screen", block.collider.name);
            int hp = GameManager.Data.GetResources(source.Actor.Hash).currentHp;
            Assert.IsTrue(GameManager.Actions.Execute3D(_knight, loadout.ResolveWeaponAttack(), source.Actor, out _));
            yield return HoldCourt(135);
            Assert.AreEqual(hp, GameManager.Data.GetResources(source.Actor.Hash).currentHp);
        }
    }
}
#endif
