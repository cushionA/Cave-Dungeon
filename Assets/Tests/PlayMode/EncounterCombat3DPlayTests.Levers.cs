using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace Game.Tests.PlayMode
{
    /// <summary>レバーの操作と、許可された味方が上下移動を経てレバーを引く動作（#327）。</summary>
    public sealed partial class EncounterCombat3DPlayTests
    {
        private const float k_UpperHeight = 0.625f;

        [UnityTest]
        public IEnumerator Lever_WhenPlayerInteracts_TogglesDoorDetonatesAndRespectsCooldown()
        {
            Surface("Lever floor", new Vector3(0f, -0.25f, 0f), new Vector3(10f, 0.5f, 10f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            CharacterActor3D enemy = Actor("Enemy near barrel", new Vector3(3f, 0.04f, 3f), CharacterBelong.Enemy, CharacterFeature.Minion);
            ExplosiveProp3D barrel = Barrel("Barrel", new Vector3(3f, 0.55f, 2.2f));
            GameObject door = new GameObject("Door");
            Lever3D lever = Lever("Lever", new Vector3(0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f), barrel);
            Set(lever, "toggledObjects", new[] { door });
            Set(lever, "cooldownSeconds", 60f);
            NpcInteraction3D interaction = lever.GetComponent<NpcInteraction3D>();
            int enemyHp = GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp;
            int knightHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;
            yield return null;

            float nearest = float.PositiveInfinity;
            Assert.IsTrue(Lever3D.TryFindInteraction(knight, ref nearest, out NpcInteraction3D found));
            Assert.AreSame(interaction, found);
            Assert.IsTrue(interaction.TryInteract(knight));

            Assert.IsTrue(lever.HasBeenPulled);
            Assert.IsFalse(door.activeSelf, "扉が閉じた状態から開いた（無効になった）");
            Assert.IsTrue(barrel.HasDetonated);
            Assert.That(GameManager.Data.GetVitals(enemy.Actor.Hash).currentHp, Is.LessThan(enemyHp));
            Assert.AreEqual(knightHp, GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, "引いた騎士の陣営には当たらない");

            // 間隔の間は引けず、調べる候補にも出ない。
            nearest = float.PositiveInfinity;
            Assert.IsFalse(Lever3D.TryFindInteraction(knight, ref nearest, out _));
            Assert.IsFalse(interaction.TryInteract(knight));
            Assert.IsFalse(door.activeSelf);
            Assert.AreEqual(1, lever.PullCount);

            Set(lever, "_nextPullTime", 0d);
            Assert.IsTrue(interaction.TryInteract(knight));
            Assert.IsTrue(door.activeSelf, "もう一度引くと扉が戻る");
            Assert.AreEqual(2, lever.PullCount);

            Set(lever, "singleUse", true);
            Set(lever, "_nextPullTime", 0d);
            Assert.IsFalse(interaction.TryInteract(knight), "使い切りで引き済みなら引けない");
        }

        [UnityTest]
        public IEnumerator ConfirmedTactic_ReturnsReservedLeverToEncounter()
        {
            Surface("Floor", Vector3.down * 0.5f, new Vector3(24f, 1f, 24f), Quaternion.identity);
            var knight = Actor("Knight", Vector3.left * 2f, CharacterBelong.Ally, CharacterFeature.Player);
            var sister = Actor("Sister", Vector3.zero, CharacterBelong.Ally, CharacterFeature.Companion);
            var enemy = Actor("Enemy", Vector3.forward * 7f, CharacterBelong.Enemy, CharacterFeature.Minion);
            var lever = Lever("Lever", Vector3.right * 5f, Vector3.right * 5f, Barrel("Barrel", new Vector3(0.5f, 0.55f, 7f)));
            Set(lever, "allowAllyAI", true);
            var encounter = new GameObject("Encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Set(encounter, "approachGroundLayers", (LayerMask)LayerMask.GetMask("Ground"));
            Set(encounter, "levers", new[] { lever });
            var controller = sister.gameObject.AddComponent<CompanionController3D>();
            controller.ConfigureForTest(knight);
            Set(controller, "groupCombat", encounter);
            Assert.IsTrue(encounter.Register(Member(sister, 0)));
            Assert.IsTrue(encounter.Register(Member(enemy, 0)));
            encounter.ReportContact(sister, enemy);
            var reservations = Field<Dictionary<ActorRef, Lever3D>>(encounter, "_reservedLevers");
            for (int i = 0; i < 10 && !reservations.ContainsKey(sister.Actor); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(reservations.TryGetValue(sister.Actor, out Lever3D reserved));
            Assert.AreSame(lever, reserved);
            controller.SetAIConfig(CompanionController3DPlayTests.DodgeTactic(fallbackGuard: true));
            for (int i = 0; i < 12 && !GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding; i++)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(GameManager.Data.GetDefenseState(sister.Actor.Hash).isGuarding);
            Assert.IsFalse(reservations.ContainsKey(sister.Actor));
            Assert.IsFalse(lever.HasBeenPulled);
        }

        [UnityTest]
        public IEnumerator Lever_UnreachableOperatorResumesChaseAndRetriesAfterOneSecond()
        {
            var (knight, fighter, _, _, lever, encounter) = LeverStage();
            var member = fighter.GetComponent<EncounterCombatant3D>();
            Set(member, "canUseJumpLinks", false);
            Set(fighter.Motor, "moveSpeed", 2f);
            var retries = Field<System.Collections.Generic.Dictionary<ActorRef, float>>(encounter, "_leverRetryAt");
            var reservations = Field<System.Collections.ICollection>(encounter, "_reservedLevers");
            float start = Time.fixedTime;
            float distance = Vector3.Distance(knight.transform.position, fighter.transform.position);
            while (!retries.ContainsKey(fighter.Actor) && Time.fixedTime < start + 1f)
            {
                yield return new WaitForFixedUpdate();
            }
            Assert.IsTrue(retries.TryGetValue(fighter.Actor, out float retryAt));
            Assert.That(retryAt - Time.fixedTime, Is.GreaterThanOrEqualTo(1f - 0.0001f));
            while (Time.fixedTime + Time.fixedDeltaTime < retryAt - 0.0001f)
            {
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(0, reservations.Count);
                Assert.AreEqual(retryAt, retries[fighter.Actor]);
            }
            Assert.Less(Vector3.Distance(knight.transform.position, fighter.transform.position), distance - .2f);
            Assert.IsFalse(lever.HasBeenPulled);
            for (int i = 0; i < 10 && retries[fighter.Actor] == retryAt; i++) { yield return new WaitForFixedUpdate(); }
            Assert.That(retries[fighter.Actor] - retryAt, Is.GreaterThanOrEqualTo(1f - .0001f));
            Assert.GreaterOrEqual(Time.fixedTime, retryAt);
        }

        [UnityTest]
        public IEnumerator Lever_EnemyNeverReservesExplosiveLeverEvenAfterOrderIsReleased()
        {
            var (_, fighter, _, barrel, lever, encounter) = LeverStage(enemyOperator: true);
            Set(lever, "operationPoint", At("Enemy handle", fighter.transform.position));
            Set(lever, "singleUse", true);
            var commander = Actor("Commander", new Vector3(-2f, .04f, -2.8f), CharacterBelong.Enemy, CharacterFeature.Boss);
            Set(encounter, "enemyCommander", commander);
            Assert.IsTrue(encounter.Register(Member(commander, 0)));
            var reservations = Field<System.Collections.ICollection>(encounter, "_reservedLevers");
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.Rally));
            for (int i = 0; i < 8; i++)
            {
                yield return new WaitForFixedUpdate();
                Assert.AreEqual(0, reservations.Count);
                Assert.IsFalse(lever.HasBeenPulled);
            }
            Assert.IsTrue(encounter.TryIssue(commander, FieldOrderIssuer.EnemyCommander, BroadcastAction.ReleaseOrder));
            for (int i = 0; i < 50 && reservations.Count == 0; i++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(0, reservations.Count, fighter.name);
            Assert.IsFalse(lever.HasBeenPulled);
            Assert.IsFalse(barrel.HasDetonated);
            Assert.IsFalse(lever.TryPull(fighter, requireOperationPoint: false));
            Assert.Zero(lever.PullCount);
        }

        [UnityTest]
        public IEnumerator GeneratedLink_ReachesLeverAndTriggersLinkedDevices()
        {
            var stage = LeverStage();
            Set(stage.encounter, "generateTraversalLinks", true);
            Set(stage.encounter, "approachJumpLinks", null);
            GameObject gate = At("Gate", Vector3.right * 8f).gameObject;
            Set(stage.lever, "toggledObjects", new[] { gate });
            for (int i = 0; i < 180 && !stage.lever.HasBeenPulled; i++) { yield return new WaitForFixedUpdate(); }
            Assert.AreSame(stage.upperBank, stage.fighter.Motor.Ground.Surface);
            Assert.IsTrue(stage.barrel.HasDetonated);
            Assert.IsFalse(gate.activeSelf);
            Assert.AreEqual(1, stage.lever.PullCount);
        }

        [UnityTest]
        public IEnumerator TrapDecision_OpponentLeavesDuringSameStep_CancelsPull()
            => CheckBlastBoundary(false);

        [UnityTest]
        public IEnumerator TrapDecision_AllyEntersDuringSameStep_CancelsPull()
            => CheckBlastBoundary(true);

        private IEnumerator CheckBlastBoundary(bool friendly)
        {
            var stage = LeverStage();
            Set(stage.lever, "operationPoint", At("Near handle", new Vector3(-3.45f, 0f, -3f)));
            if (!friendly) { stage.knight.transform.position = new Vector3(-3.45f, 0.04f, 0f); }
            CharacterActor3D mover = Actor("First mover", new Vector3(-2.6f, 0.04f, friendly ? 1.55f : 1.75f),
                friendly ? CharacterBelong.Ally : CharacterBelong.Enemy, CharacterFeature.Minion);
            EncounterCombatant3D first = Member(mover, -10);
            Set(mover.Motor, "moveSpeed", 12f);
            Set(first, "home", At("Move across edge", new Vector3(-2.6f, 0f, friendly ? 3.6f : -1f)));
            if (friendly) { Set(first, "escortTarget", stage.fighter); }
            Assert.IsTrue(stage.encounter.Register(first));
            Physics.SyncTransforms();
            Assert.IsTrue(stage.encounter.ReportContact(stage.fighter, stage.knight));
            if (!friendly) { Assert.IsTrue(stage.encounter.ReportContact(stage.fighter, mover)); }
            var areas = new List<(Vector3, float)>();
            stage.lever.CopyBlastAreas(areas);
            Assert.AreEqual(!friendly, LeverUseLogic.IsInsideAny(mover.Body.bounds.center, areas));
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(friendly, LeverUseLogic.IsInsideAny(mover.Body.bounds.center, areas));
            Assert.IsFalse(stage.lever.HasBeenPulled, "The blast area changed after the encounter snapshot");
            Assert.IsFalse(stage.barrel.HasDetonated);
        }

        public enum TrapResult { AllyLeaves, Timeout, OpponentLeaves }

        private static readonly TrapResult[] TrapResults =
            { TrapResult.AllyLeaves, TrapResult.Timeout, TrapResult.OpponentLeaves };

        [UnityTest]
        public IEnumerator TrapDecision_WaitsForClearBlastOrAbandons([ValueSource(nameof(TrapResults))] TrapResult result)
        {
            var stage = LeverStage();
            Set(stage.lever, "operationPoint", At("Near handle", new Vector3(-3.45f, 0f, -3f)));
            Set(stage.lever, "trapWaitSeconds", 0.3f);
            if (result == TrapResult.Timeout) { Set(stage.fighter.Motor, "moveSpeed", 0.1f); }
            CharacterActor3D ally = Actor("Friendly", new Vector3(-2.4f, 0.04f, 2.65f),
                CharacterBelong.Ally, CharacterFeature.Minion);
            Physics.SyncTransforms();
            var reservations = Field<Dictionary<ActorRef, Lever3D>>(stage.encounter, "_reservedLevers");
            for (int i = 0; i < 5; i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(reservations.ContainsKey(stage.fighter.Actor));
            Assert.IsFalse(stage.lever.HasBeenPulled);
            if (result == TrapResult.Timeout)
            {
                for (int i = 0; i < 17; i++) { yield return new WaitForFixedUpdate(); }
                Assert.IsFalse(reservations.ContainsKey(stage.fighter.Actor));
            }
            if (result == TrapResult.OpponentLeaves)
            {
                stage.knight.transform.position = new Vector3(-3.45f, 0.04f, 0f);
            }
            ally.transform.position = new Vector3(-1.5f, 0.04f, -2f);
            Physics.SyncTransforms();
            for (int i = 0; i < (result == TrapResult.Timeout ? 70 : 12); i++) { yield return new WaitForFixedUpdate(); }
            Assert.IsFalse(reservations.ContainsKey(stage.fighter.Actor));
            Assert.AreEqual(result == TrapResult.AllyLeaves ? 1 : 0, stage.lever.PullCount);
            Assert.AreEqual(result == TrapResult.AllyLeaves, stage.barrel.HasDetonated);
        }

        [UnityTest]
        public IEnumerator Lever_WhenOnlyOpponentIsInBlast_AllyJumpsToUpperOperationPointAndPulls()
        {
            (CharacterActor3D knight, CharacterActor3D fighter, BoxCollider upperBank, ExplosiveProp3D barrel, Lever3D lever,
                EncounterCombat3D encounter) = LeverStage();
            int fullHp = GameManager.Data.GetVitals(knight.Actor.Hash).currentHp;

            bool jumped = false;
            for (int step = 0; step < 300 && !lever.HasBeenPulled; step++)
            {
                yield return new WaitForFixedUpdate();
                jumped |= !fighter.Motor.IsGrounded && fighter.Motor.FeetPosition.y > 0.2f;
            }

            Assert.IsTrue(jumped, "下段から上段へジャンプリンクで上がる");
            Assert.IsTrue(lever.HasBeenPulled, $"Fighter feet {fighter.Motor.FeetPosition}.");
            Assert.AreSame(upperBank, fighter.Motor.Ground.Surface);
            Assert.IsTrue(LeverUseLogic.IsWithinReach(fighter.Motor.FeetPosition, lever.OperationPosition, lever.OperationReach));
            Assert.IsTrue(barrel.HasDetonated);
            Assert.That(GameManager.Data.GetVitals(knight.Actor.Hash).currentHp, Is.LessThan(fullHp));
            Assert.AreEqual(1, lever.PullCount);
            Assert.IsNotNull(encounter);
        }

        [UnityTest]
        public IEnumerator Lever_WhenAnAllyOfTheOperatorIsInBlast_AllyDoesNotPull()
        {
            (CharacterActor3D knight, CharacterActor3D fighter, BoxCollider _, ExplosiveProp3D barrel, Lever3D lever,
                EncounterCombat3D _) = LeverStage();
            // 遭遇に参加していない同じ陣営の個体も、巻き込むなら引かない。
            Actor("Bystander", new Vector3(-2.5f, 0.04f, 2.8f), CharacterBelong.Ally, CharacterFeature.Minion);

            for (int step = 0; step < 150; step++)
            {
                yield return new WaitForFixedUpdate();
                Assert.IsFalse(lever.HasBeenPulled);
            }
            Assert.IsFalse(barrel.HasDetonated);
            Assert.That(fighter.Motor.FeetPosition.y, Is.LessThan(0.3f), "レバーへ向かわない");
            Assert.IsNotNull(knight);
        }

        [UnityTest]
        public IEnumerator Lever_WhenPlayerPulls_NotifiesOnPulledOnceAndSkipsInteractedEvent()
        {
            Surface("Lever floor", new Vector3(0f, -0.25f, 0f), new Vector3(10f, 0.5f, 10f), Quaternion.identity);
            CharacterActor3D knight = Actor("Knight", new Vector3(0f, 0.04f, 0f), CharacterBelong.Ally, CharacterFeature.Player);
            Lever3D lever = Lever("Lever", new Vector3(0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f));
            NpcInteraction3D interaction = lever.GetComponent<NpcInteraction3D>();
            int pulled = 0;
            int interacted = 0;
            lever.OnPulled.AddListener(() => pulled++);
            UnityEngine.Events.UnityEvent onInteracted = new UnityEngine.Events.UnityEvent();
            onInteracted.AddListener(() => interacted++);
            Set(interaction, "onInteracted", onInteracted);
            yield return null;

            Assert.IsTrue(interaction.TryInteract(knight));
            Assert.AreEqual(1, pulled);
            Assert.AreEqual(0, interacted, "レバーの通知は onPulled だけにまとめる");

            // 調べる種類がスイッチでないレバーは、調べる候補に出ない。
            Set(lever, "_nextPullTime", 0d);
            Set(interaction, "interactionType", InteractionType.NpcDialog);
            float nearest = float.PositiveInfinity;
            Assert.IsFalse(Lever3D.TryFindInteraction(knight, ref nearest, out _));
        }

        [UnityTest]
        public IEnumerator Lever_WhenOperatorLeavesEncounter_ReleasesReservationAndOtherCanReserve()
        {
            (CharacterActor3D knight, CharacterActor3D fighter, BoxCollider _, ExplosiveProp3D _, Lever3D lever,
                EncounterCombat3D encounter) = LeverStage();
            System.Collections.ICollection operators = Field<System.Collections.ICollection>(encounter, "_leverOperators");
            System.Collections.ICollection reserved = Field<System.Collections.ICollection>(encounter, "_reservedLevers");

            for (int step = 0; step < 60 && operators.Count == 0; step++) { yield return new WaitForFixedUpdate(); }
            Assert.AreEqual(1, operators.Count, "向かう個体がレバーを予約する");
            Assert.AreEqual(1, reserved.Count);
            Assert.IsFalse(lever.HasBeenPulled);

            encounter.Unregister(fighter.GetComponent<EncounterCombatant3D>());
            Assert.AreEqual(0, operators.Count, "遭遇から外れた個体の予約は残らない");
            Assert.AreEqual(0, reserved.Count);

            // 外れた個体と入れ替わった個体が、同じレバーを予約して引ける。
            Assert.IsTrue(encounter.Register(fighter.GetComponent<EncounterCombatant3D>()));
            encounter.ReportContact(fighter, knight);
            for (int step = 0; step < 300 && !lever.HasBeenPulled; step++) { yield return new WaitForFixedUpdate(); }
            Assert.IsTrue(lever.HasBeenPulled);
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(0, operators.Count, "引いた後は予約が残らない");
            Assert.AreEqual(0, reserved.Count);
        }

        private static T Field<T>(object target, string name)
            => (T)target.GetType().GetField(name, System.Reflection.BindingFlags.Instance
                | System.Reflection.BindingFlags.NonPublic).GetValue(target);

        private (CharacterActor3D knight, CharacterActor3D fighter, BoxCollider upperBank, ExplosiveProp3D barrel,
            Lever3D lever, EncounterCombat3D encounter) LeverStage(bool enemyOperator = false)
        {
            Surface("Lower bank", new Vector3(-2.75f, -0.25f, 0f), new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            BoxCollider upperBank = Surface("Upper bank", new Vector3(2.75f, k_UpperHeight - 0.25f, 0f),
                new Vector3(4f, 0.5f, 8f), Quaternion.identity);
            Transform takeoff = At("Lower takeoff", new Vector3(-1.25f, 0f, 0f));
            Transform landing = At("Upper landing", new Vector3(1.25f, k_UpperHeight, 0f));

            // 下段の樽の横に操作役の相手を置く。攻撃の間合いの外から始める。
            var targetFaction = enemyOperator ? CharacterBelong.Ally : CharacterBelong.Enemy;
            var operatorFaction = enemyOperator ? CharacterBelong.Enemy : CharacterBelong.Ally;
            CharacterActor3D knight = Actor("Target", new Vector3(-3.45f, 0.04f, 3.4f), targetFaction,
                enemyOperator ? CharacterFeature.Player : CharacterFeature.Minion);
            CharacterActor3D fighter = Actor("Fighter", new Vector3(-3.45f, 0.04f, -3f), operatorFaction, CharacterFeature.Minion);
            knight.gameObject.layer = LayerMask.NameToLayer(enemyOperator ? "Player" : "Enemy");
            fighter.gameObject.layer = LayerMask.NameToLayer(enemyOperator ? "Enemy" : "Companion");
            Set(fighter.Motor, "moveSpeed", 6f);
            ExplosiveProp3D barrel = Barrel("Barrel", new Vector3(-2.6f, 0.55f, 3.4f));
            Lever3D lever = Lever("Upper lever", new Vector3(3.2f, k_UpperHeight, 0f), new Vector3(3f, k_UpperHeight, 0f), barrel);

            Set(lever, "allowAllyAI", true);
            LayerMask ground = LayerMask.GetMask("Ground");
            EncounterCombat3D encounter = new GameObject("Lever encounter").AddComponent<EncounterCombat3D>();
            Set(encounter, "knight", knight);
            Set(encounter, "obstructionLayers", (LayerMask)0);
            Set(encounter, "approachGroundLayers", ground);
            Set(encounter, "approachWaypoints", new[] { takeoff, landing });
            Set(encounter, "approachJumpLinks", new[] { new EncounterJumpLink3D(takeoff, landing, upperBank, maxAscent: 0.75f) });
            Set(encounter, "levers", new[] { lever });
            EncounterCombatant3D member = fighter.gameObject.AddComponent<EncounterCombatant3D>();
            Set(member, "attack", CreateMeleeAttack());
            Set(member, "attackRange", 1.6f);
            Set(member, "canUseJumpLinks", true);
            Assert.IsTrue(encounter.Register(member));
            encounter.ReportContact(fighter, knight);
            Physics.SyncTransforms();
            _room.GetPhysicsScene().Simulate(Time.fixedDeltaTime);
            return (knight, fighter, upperBank, barrel, lever, encounter);
        }

        private static ExplosiveProp3D Barrel(string name, Vector3 position)
        {
            Transform body = At(name, position);
            BoxCollider hit = body.gameObject.AddComponent<BoxCollider>();
            hit.size = new Vector3(0.45f, 1.1f, 0.5f);
            ExplosiveProp3D prop = body.gameObject.AddComponent<ExplosiveProp3D>();
            Set(prop, "hitCollider", hit);
            Set(prop, "blastRadius", 1.8f);
            Set(prop, "blastDamage", 60);
            return prop;
        }

        private static Lever3D Lever(string name, Vector3 position, Vector3 operationPoint, params ExplosiveProp3D[] explosives)
        {
            GameObject body = At(name, position).gameObject;
            body.SetActive(false);
            Lever3D lever = body.AddComponent<Lever3D>();
            NpcInteraction3D interaction = body.GetComponent<NpcInteraction3D>();
            Set(interaction, "interactionType", InteractionType.Switch);
            Set(interaction, "interactionRadius", 1.5f);
            Set(lever, "operationPoint", At(name + " operation point", operationPoint));
            Set(lever, "linkedExplosives", explosives);
            body.SetActive(true);
            return lever;
        }
    }
}
