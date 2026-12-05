using System.Collections.Generic;
using Game.Core;
using NUnit.Framework;
using UnityEngine;

namespace Game.Tests.EditMode
{
    /// <summary>
    /// 場の指示の検証と受け手への受け渡しを確かめる。
    /// 判断ループから敵の指揮官が指示を出す旧2Dの経路は #271 で撤去した。
    /// </summary>
    public class FieldOrderDispatchTests
    {
        private ActorRegistry _actors;
        private GameEvents _events;
        private ActorRef _player;
        private ActorRef _enemy;
        private readonly List<FieldOrder> _accepted = new List<FieldOrder>();

        [SetUp]
        public void SetUp()
        {
            _actors = new ActorRegistry();
            _player = _actors.Register(1);
            _enemy = _actors.Register(2);
            _events = new GameEvents(_actors);
            _accepted.Clear();
            _events.SetFieldOrderReceiver(actor => actor.Hash == _player.Hash ? FieldOrderIssuer.Player : FieldOrderIssuer.EnemyCommander,
                order => { _accepted.Add(order); return true; });
        }

        [TearDown]
        public void TearDown() => _events.Dispose();

        [Test]
        public void PayloadAndIssuerAreValidatedBeforeDelivery()
        {
            FieldOrderIssuer source = FieldOrderIssuer.Player;
            Assert.IsTrue(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.DesignateTarget, source, _player, _enemy)));
            Assert.IsTrue(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.DefendPoint, source, _player, position: Vector2.zero)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.DefendPoint, source, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.DefendPoint, source, _player, position: new Vector2(float.NaN, 1f))));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.FocusFire, source, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.FocusFire, source, _player, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Rally, source, _player, _enemy)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.ReleaseOrder, source, _player, position: Vector2.zero)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder((BroadcastAction)255, source, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Rally, FieldOrderIssuer.None, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Rally, (FieldOrderIssuer)128, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Rally, source | FieldOrderIssuer.EnemyCommander, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Taunt, source, _player)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Taunt, FieldOrderIssuer.EnemyCommander, _player)));
            Assert.IsTrue(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Taunt, FieldOrderIssuer.EnemyCommander, _enemy)));
            Assert.AreEqual(3, _accepted.Count);
        }

        [Test]
        public void RecycledActorAndMissingOrRejectingReceiverCannotAccept()
        {
            _actors.Unregister(_enemy.Hash);
            ActorRef replacement = _actors.Register(_enemy.Hash);
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.FocusFire, FieldOrderIssuer.Player, _player, _enemy)));
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Rally, FieldOrderIssuer.EnemyCommander, _enemy)));
            Assert.IsTrue(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.FocusFire, FieldOrderIssuer.Player, _player, replacement)));
            _events.SetFieldOrderReceiver(_ => FieldOrderIssuer.Player, _ => false);
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Rally, FieldOrderIssuer.Player, _player)));
            _events.SetFieldOrderReceiver(null, null);
            Assert.IsFalse(_events.TryIssueFieldOrder(new FieldOrder(BroadcastAction.Rally, FieldOrderIssuer.Player, _player)));
            Assert.AreEqual(1, _accepted.Count);
        }
    }
}
