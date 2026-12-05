#if UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using Game.Core;
using Game.Runtime;
using NUnit.Framework;
using R3;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;

namespace Game.Tests.PlayMode
{
    public sealed partial class PlayerFieldOrderInput3DPlayTests
    {
        [UnityTest]
        public IEnumerator FieldOrderLoadout_SwappingFromPreparationDirectsIdleAndEngagedAlliesThroughKeyboard()
        {
            var engaged = CreateActor("Fighting ally", new Vector3(3f, 0f, 0f), CharacterBelong.Ally, CharacterFeature.Minion);
            var combatant = engaged.gameObject.AddComponent<EncounterCombatant3D>();
            SetField(combatant, "attack", AssetDatabase.LoadAssetAtPath<AttackInfo>("Assets/MyAsset/Data/PLACEHOLDER_KnightSword3D.asset"));
            engaged.gameObject.SetActive(true);
            Assert.IsTrue(_encounter.Register(combatant));
            Assert.IsTrue(_encounter.ReportContact(engaged, _enemy));

            var loadout = _adapter.gameObject.AddComponent<PlayerCombatLoadout3D>();
            var hud = new GameObject("Field order preparation");
            hud.SetActive(false);
            var document = hud.AddComponent<UIDocument>();
            document.panelSettings = AssetDatabase.LoadAssetAtPath<PanelSettings>("Assets/MyAsset/UI/GamePanelSettings.asset");
            var panel = hud.AddComponent<ExpeditionLoadoutPanel3D>();
            SetField(panel, "loadout", loadout);
            SetField(panel, "preparationTemplate", AssetDatabase.LoadAssetAtPath<VisualTreeAsset>("Assets/MyAsset/UI/ExpeditionPreparationTabs.uxml"));
            hud.SetActive(true);
            yield return new WaitForFixedUpdate();
            panel.Open();
            VisualElement root = document.rootVisualElement;
            SubmitOrderButton(root, "loadout-tab-field-orders");
            Assert.IsNull(root.Q<Button>("loadout-field-order-Taunt"));
            SubmitOrderButton(root, "loadout-field-order-slot-2");
            SubmitOrderButton(root, "loadout-field-order-DesignateTarget");
            SubmitOrderButton(root, "loadout-field-order-slot-0");
            SubmitOrderButton(root, "loadout-field-order-DesignateTarget");
            Assert.That(root.Q<Button>("loadout-field-order-slot-0").text, Does.Contain("ターゲット指示"));
            Assert.That(root.Q<Button>("loadout-field-order-slot-2").text, Does.Contain("集合"));
            SubmitOrderButton(root, "loadout-close");
            Assert.AreEqual("Player", _input.currentActionMap?.name);

            List<FieldOrderReceipt> receipts = new();
            using var listener = GameManager.Events.OnFieldOrderReceipt.Subscribe(receipts.Add);
            Physics.SyncTransforms();
            AimPointer(_enemy.Body.bounds.center);
            Assert.AreEqual(BroadcastAction.DesignateTarget, _adapter.ActiveFieldOrder);
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(BroadcastAction.DesignateTarget, _encounter.ActiveOrder);
            Assert.IsTrue(receipts.Exists(r => r.Recipient == _ally.Actor && r.Action == BroadcastAction.DesignateTarget
                && r.Status == FieldOrderReceiptStatus.Accepted));
            Assert.IsFalse(receipts.Exists(r => r.Recipient == engaged.Actor && r.Action == BroadcastAction.DesignateTarget));

            HoldKeyboard();
            Assert.AreEqual(BroadcastAction.FocusFire, _adapter.ActiveFieldOrder);
            TapKeyboard();
            yield return new WaitForFixedUpdate();
            Assert.AreEqual(BroadcastAction.FocusFire, _encounter.ActiveOrder);
            Assert.That(_encounter.AssignedOrderCount, Is.EqualTo(2));
            Assert.IsTrue(receipts.Exists(r => r.Recipient == engaged.Actor && r.Action == BroadcastAction.FocusFire));
            HoldKeyboard();
            Assert.AreEqual(BroadcastAction.Rally, _adapter.ActiveFieldOrder);
        }

        private static void SubmitOrderButton(VisualElement root, string name)
        {
            Button button = root.Q<Button>(name);
            Assert.IsNotNull(button, name);
            Assert.IsTrue(button.enabledInHierarchy, name);
            using NavigationSubmitEvent submit = NavigationSubmitEvent.GetPooled();
            submit.target = button;
            button.SendEvent(submit);
        }
    }
}
#endif
