"""UI Toolkit の参照・型・アドレスを実ファイル形式に近い小さなサンプルで検証する。"""

import importlib.util
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

SPEC = importlib.util.spec_from_file_location("check_ui", Path(__file__).with_name("check_ui.py"))
check_ui = importlib.util.module_from_spec(SPEC)
SPEC.loader.exec_module(check_ui)


def uxml(elements):
    return f'<ui:UXML xmlns:ui="UnityEngine.UIElements">{elements}</ui:UXML>'


class UiChecks(unittest.TestCase):
    def setUp(self):
        temporary = tempfile.TemporaryDirectory()
        self.addCleanup(temporary.cleanup)
        self.root = Path(temporary.name)
        self.ui = self.root / "Assets/MyAsset/UI"
        self.ui.mkdir(parents=True)
        self.code = self.root / "Assets/MyAsset/Runtime/UI"
        self.code.mkdir(parents=True)
        self.group = self.root / "Assets/AddressableAssetsData/AssetGroups/Core.asset"
        self.group.parent.mkdir(parents=True)
        self.settings = self.group.parent.parent / "AddressableAssetSettings.asset"
        self.settings.write_text("  m_GroupAssets:\n  - {fileID: 11400000, guid: " + "c" * 32 + ", type: 2}\n"
                                 "  m_BuildSettings:\n")
        self.group.with_suffix(".asset.meta").write_text("guid: " + "c" * 32)
        self.group.write_text("  - m_GUID: " + "a" * 32 + "\n    m_Address: ui/settings\n"
                              "  m_SchemaSet:\n    m_Schemas:\n"
                              "    - {fileID: 11400000, guid: " + "d" * 32 + ", type: 2}\n")
        self.schema = self.group.parent / "Schemas/Core_BundledAssetGroupSchema.asset"
        self.schema.parent.mkdir()
        self.schema.with_suffix(".asset.meta").write_text("guid: " + "d" * 32)
        self.schema.write_text("  m_IncludeAddressInCatalog: 1\n  m_IncludeInBuild: 1\n")
        (self.ui / "GameRuntimeTheme.tss").write_text('@import url("unity-theme://default");')
        (self.ui / "GameRuntimeTheme.tss.meta").write_text("guid: " + "b" * 32)
        (self.ui / "GamePanelSettings.asset").write_text("  themeUss: {fileID: 1234, guid: " + "b" * 32 + ", type: 3}")
        self.view = self.ui / "Settings.uxml"
        self.view.with_suffix(".uxml.meta").write_text("guid: " + "a" * 32)
        self.view.write_text(uxml("""
            <ui:Style src="project://database/Assets/MyAsset/UI/Screen.uss" />
            <ui:Template name="row" src="Row.uxml" />
            <ui:Instance template="row" name="template" />
            <ui:Button name="save" />
        """))
        (self.ui / "Row.uxml").write_text(uxml('<ui:Label name="description" />'))
        (self.ui / "Screen.uss").write_text('/* url("missing.png") */ @import url("Common.uss");')
        (self.ui / "Common.uss").write_text('.icon { background-image: url("Icon%20A.png"); }')
        (self.ui / "Icon A.png").touch()
        (self.code / "Settings.cs").write_text('const string Address = "ui/settings";\n'
                                                'view.Q<TemplateContainer>("template");\n'
                                                'view.Q<Button>(name: "save").clicked += Save;\n'
                                                'view.Q<Label>("description");\n')
        self.real_screens = check_ui.SCREENS
        bindings = patch.object(check_ui, "SCREENS", {"Address": ("UI/Settings.cs", ("Settings",))})
        bindings.start()
        self.addCleanup(bindings.stop)

    def errors(self):
        return "\n".join(check_ui.check(self.root)["errors"])

    def test_item_sprite_checks_file_id_inside_the_referenced_sheet(self):
        data = self.ui.parent / "Data"
        data.mkdir()
        catalog = data / "ExpeditionItemPresentation3D.asset"
        sheet = data / "Items.png"
        sheet.touch()
        sheet.with_suffix(".png.meta").write_text(
            "guid: " + "8" * 32 + "\nTextureImporter:\n  spriteMode: 2\n  spriteSheet:\n"
            "    sprites:\n    - serializedVersion: 2\n      name: Potion\n      internalID: -1022334455667788\n")
        catalog.write_text("    itemId: 4101\n    icon: {fileID: 21300000, guid: " + "8" * 32 + ", type: 3}\n")
        self.assertIn("21300000", self.errors())
        catalog.write_text(catalog.read_text().replace("21300000", "-1022334455667788"))
        self.assertEqual(self.errors(), "")
        self.assertIn("Potion", str(check_ui.check(self.root)["itemSprites"]))

    def test_valid_templates_partial_and_dynamic_calls(self):
        (self.code / "Settings.Input.cs").write_text('''// root.Q<Label>("no");
            /* root.Q<Button>("other"); */ var code = @"root.Q(""test"")";
            root?.Q<VisualElement>("save");
            root.Q<Label>("prefix-" + key);
            root.Q<Label>(className: "title");''')
        report = check_ui.check(self.root)
        self.assertEqual(report["errors"], [])
        self.assertEqual(report["queries"], 4)

    def test_type_and_name_scoped_to_bound_tree(self):
        (self.ui / "Other.uxml").write_text(uxml('<ui:Button name="save" />'))
        self.view.write_text(self.view.read_text().replace('ui:Button name="save"', 'ui:Label name="save"'))
        (self.code / "Settings.Input.cs").write_text('root?.Q<Button>("cancel");')
        errors = self.errors()
        self.assertIn("Settings.cs:3", errors)
        self.assertIn("Button", errors)
        self.assertIn("Label", errors)
        self.assertIn("Settings.Input.cs:1", errors)
        self.assertIn("cancel", errors)

    def test_button_needs_a_live_registration_in_its_controller(self):
        code = self.code / "Settings.cs"
        source = code.read_text()
        for binding in ["", ".Focus()", ".clicked -= Save", ".clicked += null"]:
            with self.subTest(binding=binding):
                code.write_text(source.replace(".clicked += Save", binding)
                                + '// view.Q<Button>("save").clicked += Save;\n'
                                + 'string example = "button.clicked += Save;";')
                self.assertIn("save", self.errors())
        code.write_text(source.replace(".clicked += Save", ".RegisterCallback<ClickEvent>(OnClick)"))
        self.assertEqual("", self.errors())

    def test_local_handler_in_another_method_does_not_connect_the_button(self):
        code = self.code / "Settings.cs"
        code.write_text(code.read_text().replace('view.Q<Button>(name: "save").clicked += Save;',
            'void Show() { var b = view.Q<Button>("save"); } void Other(Button b) { b.clicked += Save; }'))
        self.assertIn("save", self.errors())

    def test_fields_can_be_wired_in_another_partial_but_not_another_class(self):
        code = self.code / "Settings.cs"
        code.write_text(code.read_text().replace('view.Q<Button>(name: "save").clicked += Save',
                                                 '_save = view?.Q<Button>("save")'))
        (self.code / "Other.cs").write_text('_save.clicked += Save;')
        self.assertIn("save", self.errors())
        (self.code / "Settings.Input.cs").write_text('_save.clicked += Save;')
        self.assertEqual("", self.errors())

    def test_unbound_button_in_template_excludes_noninteractive_controls(self):
        row = self.ui / "Row.uxml"
        row.write_text(uxml('<ui:Label name="description"/><ui:Button name="delete"/>'
                            '<ui:Button name="decoration" picking-mode="Ignore" focusable="false"/>'
                            '<ui:Button name="locked" enabled="false"/>'))
        errors = self.errors()
        self.assertIn("delete", errors)
        self.assertNotIn("decoration", errors)
        self.assertNotIn("locked", errors)

    def test_real_screens_match_including_separate_inventory_row_and_page(self):
        with patch.object(check_ui, "SCREENS", self.real_screens):
            report = check_ui.check(Path(check_ui.__file__).resolve().parents[1])
        self.assertEqual([], report["errors"])
        self.assertGreater(report["buttons"], 0)

    def test_button_overwritten_before_registration(self):
        read = check_ui.read

        def overwrite(path):
            text = read(path)
            if path.name == "ExpeditionSquadPanel.cs":
                return text.replace('_close = _panel?.Q<Button>("expedition-close")',
                                    '_confirm = _panel?.Q<Button>("expedition-close")')
            return text

        with patch.object(check_ui, "SCREENS", self.real_screens), patch.object(check_ui, "read", overwrite):
            report = check_ui.check(Path(check_ui.__file__).resolve().parents[1])
        self.assertIn("expedition-confirm", "\n".join(report["errors"]))

    def test_dynamic_button_names_must_be_unique(self):
        parse = check_ui.ET.parse

        def duplicate(path):
            tree = parse(path)
            for node in tree.iter():
                if node.get("name") == button:
                    tree.getroot().append(node)
                    break
            return tree

        with patch.object(check_ui, "SCREENS", self.real_screens), patch.object(check_ui.ET, "parse", duplicate):
            for button in ("prep-tab-items", "config-fps-60"):
                with self.subTest(button=button):
                    report = check_ui.check(Path(check_ui.__file__).resolve().parents[1])
                    self.assertIn(button, "\n".join(report["errors"]))

    def test_real_screens_lose_a_button_handler(self):
        root = Path(check_ui.__file__).resolve().parents[1]
        read = check_ui.read
        with patch.object(check_ui, "SCREENS", self.real_screens):
            for filename, registration, button in (
                ("ExpeditionLoadoutPanel3D.Preparation.cs", 'close.clicked += Close;', "loadout-close"),
                ("ExpeditionLoadoutPanel3D.Preparation.cs", "_mapButton.clicked += OpenMap;", "pause-map"),
                ("ExpeditionConfigPanel.cs", "Bind(button, action);", "config-back"),
                ("ExpeditionConfigPanel.cs", "Button button = _view.Q<Button>(id);", "config-audio"),
                ("ExpeditionWorldMap3D.cs", "close.clicked += Close;", "map-close"),
                ("ExpeditionSquadPanel.cs", "_confirm.clicked += Confirm;", "expedition-confirm"),
                ("ExpeditionConfigPanel.cs", "button.clicked += action;", "config-close"),
                ("CompanionAISettingsController.cs", "RegisterClick(_backButton, OnBackClicked);", "back-button"),
                ("ExpeditionLoadoutPanel3D.Preparation.cs", "tab.clicked +=", "prep-tab-settings"),
                ("ExpeditionConfigPanel.DeviceSettings.cs", "Bind(choice.id,", "config-fps-60"),
                ("ExpeditionItemDisplay.cs", "button.clicked +=", "item-display-mode"),
            ):
                with self.subTest(button=button):
                    def edited(path):
                        text = read(path)
                        if path.name == filename:
                            self.assertIn(registration, text)
                            return text.replace(registration, "//" + registration)
                        return text
                    with patch.object(check_ui, "read", edited):
                        report = check_ui.check(root)
                    self.assertIn(button, "\n".join(report["errors"]))

    def test_missing_images_imports_and_uxml_style(self):
        (self.ui / "Icon A.png").unlink()
        (self.ui / "Other.tss").write_text('@import url("unity-theme://default"); @import "Missing.uss";')
        self.view.write_text(self.view.read_text().replace("Screen.uss", "MissingStyles.uss"))
        errors = self.errors()
        for key in ("Icon%20A.png", "Missing.uss", "MissingStyles.uss"):
            self.assertIn(key, errors)
        self.assertNotIn("unity-theme://default", errors)

    def test_template_cycle_and_bad_instance(self):
        (self.ui / "Row.uxml").write_text(uxml('<ui:Template name="recurse" src="Settings.uxml"/>'
                                             '<ui:Instance template="recurse"/><ui:Instance template="typo"/>'))
        errors = self.errors()
        self.assertIn("循環", errors)
        self.assertIn("typo", errors)

    def test_broken_style_uri_reports_the_owning_uxml(self):
        self.view.write_text(uxml('<ui:Style src="project://[bad/Screen.uss"/>'))
        self.assertIn("project://[bad/", self.errors())

    def test_malformed_or_missing_template_and_duplicate_lookup(self):
        (self.ui / "Row.uxml").unlink()
        self.view.write_text(self.view.read_text().replace('<ui:Button name="save" />', '<ui:Button name="save" />' * 2))
        (self.ui / "Invalid.uxml").write_text("<ui:UXML")
        (self.ui / "NoRoot.uxml").write_text('<ui:Label xmlns:ui="UnityEngine.UIElements" />')
        errors = self.errors()
        self.assertIn("NoRoot.uxml", errors)
        self.assertIn("Row.uxml", errors)
        self.assertIn("Invalid.uxml", errors)
        self.assertIn("save", errors)

    def test_dropped_address_or_stale_meta(self):
        self.group.write_text(self.group.read_text().replace("a" * 32, "b" * 32))
        self.assertIn("ui/settings", self.errors())
        self.group.unlink()
        self.assertIn("ui/settings", self.errors())

    def test_duplicate_address(self):
        self.group.write_text(self.group.read_text() * 2)
        self.assertIn("ui/settings", self.errors())

    def test_only_groups_linked_from_settings_count(self):
        orphan = self.group.with_name("Old.asset")
        orphan.write_text(self.group.read_text())
        orphan.with_suffix(".asset.meta").write_text("guid: " + "e" * 32)
        self.assertEqual("", self.errors())
        self.settings.write_text("  m_GroupAssets: []\n  m_Other:\n  - {fileID: 11400000, guid: " + "c" * 32 + ", type: 2}\n")
        self.assertIn("ui/settings", self.errors())
        self.settings.unlink()
        self.assertIn("ui/settings", self.errors())

    def test_group_needs_a_linked_schema_that_includes_addresses_in_build(self):
        original = self.schema.read_text()
        for field in ("m_IncludeAddressInCatalog", "m_IncludeInBuild"):
            with self.subTest(field=field):
                self.schema.write_text(original.replace(field + ": 1", field + ": 0"))
                self.assertIn("ui/settings", self.errors())
        self.schema.write_text(original)
        self.group.write_text(self.group.read_text().replace("d" * 32, "e" * 32))
        self.assertIn("ui/settings", self.errors())

    def test_lookup_finds_template_users_and_source_location(self):
        report = check_ui.check(self.root, "description")
        self.assertEqual(len(report["matches"]), 1)
        match = report["matches"][0]
        self.assertEqual(match["address"], "ui/settings")
        self.assertEqual(match["line"], 4)
        self.assertTrue(match["script"].endswith("Settings.cs"))

    def test_missing_theme_reference_or_wrong_uss_import(self):
        (self.ui / "GamePanelSettings.asset").write_text("  themeUss: {fileID: 0}")
        (self.ui / "GameRuntimeTheme.tss").write_text('@import url("Row.uxml");')
        errors = self.errors()
        self.assertIn("GamePanelSettings", errors)
        self.assertIn("Row.uxml", errors)

    def test_theme_with_valid_guid_still_needs_nonzero_file_id(self):
        panel = self.ui / "GamePanelSettings.asset"
        panel.write_text(panel.read_text().replace("fileID: 1234", "fileID: 0"))
        self.assertIn("GamePanelSettings", self.errors())

    def test_template_guid_mismatch(self):
        uri = "Row.uxml?fileID=123&amp;guid=" + "e" * 32
        self.view.write_text(self.view.read_text().replace("Row.uxml", uri))
        (self.ui / "Row.uxml.meta").write_text("guid: " + "a" * 32)
        self.assertIn("GUID", self.errors())


if __name__ == "__main__":
    unittest.main()
