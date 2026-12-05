"""Small adversarial catalogs for regressions the shipped dictionaries cannot exercise."""
import json
import tempfile
import unittest
from pathlib import Path

from check import Audit


class CatalogRegression(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.write('scripts/Loc.cs', 'string[] LocaleSections = { "", "tutorial/", "z/", "a/" };')
        for group in ('', 'tutorial/', 'z/', 'a/'):
            for lang in ('en', 'zh'):
                self.write('locales/' + group + lang + '.json', {})
        self.write('locales/studio_menu.json', {'zh': {}, 'en': {}})
        self.write('locales/thanks.json', {'zh': [], 'en': []})
        for lang in ('en', 'zh'):
            self.write('encyclopedia/' + lang + '.json', {})

    def write(self, path, value):
        dest = self.root / path
        dest.parent.mkdir(exist_ok=True, parents=True)
        dest.write_text(value if isinstance(value, str) else json.dumps(value, ensure_ascii=False), 'utf-8')

    def audit(self):
        audit = Audit(self.root)
        audit.run()
        return '\n'.join(audit.errors)

    def test_dlc_regional_percent_position_and_indonesian_record_id(self):
        folder = 'DLC/test/'
        self.write(folder + 'dlc.json', {})
        self.write(folder + 'ui_en.json', {'reach': '%d releases · %.0f%% reach'})
        self.write(folder + 'ui_tr.json', {'reach': '%d oyun · %%%.0f erişim'})
        self.write(folder + 'catalog_v1.json', [{'id': 'P01', 'en': 'Lamp', 'tr': 'Lamba', 'id_ID': 'Lampu'}])
        audit = Audit(self.root)
        audit.dlc_catalogs(['tr', 'id'], available_only=True)
        self.assertFalse(audit.errors, audit.errors)
        self.write(folder + 'ui_tr.json', {'reach': '%.0f%% erişim · %d oyun'})
        self.write(folder + 'catalog_v1.json', [{'id': 'P01', 'en': 'Lamp', 'tr': 'Lamba'}])
        audit = Audit(self.root)
        audit.dlc_catalogs(['tr', 'id'], available_only=False)
        self.assertTrue(any('format mismatch' in error for error in audit.errors))
        self.assertTrue(any('P01/id' in error for error in audit.errors))

    def test_broken_braces_report_each_affected_translation(self):
        audit = Audit(self.root)
        audit.translation({'minimum': 'Min {0}', 'maximum': 'Max {0}'},
                          {'minimum': 'Min }', 'maximum': 'Max {'}, 'locales/fr.json')
        self.assertEqual(len(audit.errors), 2)
        for key in ('minimum', 'maximum'):
            self.assertTrue(any(f'locales/fr.json {key}:' in error for error in audit.errors))

    def test_earnings_map_rejects_joined_or_empty_steps(self):
        file = 'locales/tutorial/earnings_map/ko.json'
        key = 'tut.money_map.game.flow'
        for text, valid in [('A → B → C', True), ('A→B → C', False),
                            ('A →  → C', False), ('A→ → B → C', False)]:
            with self.subTest(text=text):
                self.write(file, {key: text})
                audit = Audit(self.root)
                audit.read(self.root / file)
                self.assertEqual(not audit.errors, valid)

    def test_regional_resources_inline_and_overlay(self):
        source = self.root / 'scripts/Loc.cs'
        source.write_text(source.read_text() + 'Language[] Languages = { new("zh"), new("en"), new("pt_BR") };')
        for section in ('', 'tutorial/', 'z/', 'a/'):
            self.write('locales/' + section + 'pt_BR.json', {})
        self.write('locales/inline_pt_BR.json', {'Cost {0}': 'Preço {1}'})
        self.write('encyclopedia/pt_BR.json', {})
        self.write('locales/thanks.json', {'zh': [], 'en': [], 'pt_BR': []})
        errors = self.audit()
        self.assertIn('inline_pt_BR.json Cost {0}: format mismatch', errors)
        self.assertIn('studio_menu.json: missing pt_BR section', errors)
        self.assertEqual(len(errors.splitlines()), 2, errors)

    def test_last_wins_in_file_and_runtime_section_order(self):
        self.write('locales/zh.json', {'row': '{1} / {0:F1} {1}', 'evt.demo.optC': ''})
        self.write('locales/z/en.json', {'row': '被后续领域覆盖'})
        self.write('locales/a/en.json', '{"row":"错误", "row":"{{units}} {0:F1} / {1}"}')
        self.write('locales/tutorial/en.json', {'evt.demo.optC': ''})
        self.assertEqual(self.audit(), '')

    def test_missing_keys_bad_formats_empty_option_and_english_leak(self):
        self.write('locales/zh.json', {'money': '{0:N0}', 'desc': '{1}', 'zh_only': '', 'evt.demo.optC': ''})
        self.write('locales/en.json', {'money': '{0:P0}', 'desc': '{x}', 'en_only': '仅中文', 'evt.demo.optC': 'Ignore'})
        errors = self.audit()
        for fragment in ('money: placeholders', 'desc: en: unexpected brace', 'zh_only: missing en',
                         'en_only: missing zh', 'en_only: Han in en', 'evt.demo.optC: empty option'):
            self.assertIn(fragment, errors)

    def test_credit_exception_is_exact_and_limited_to_display_name(self):
        row = {'name': '砍补亲品木', 'role': 'Tester'}
        self.write('locales/thanks.json', {'zh': [row], 'en': [row]})
        self.assertEqual(self.audit(), '')
        self.write('locales/thanks.json', {'zh': [row], 'en': [{'name': '砍补亲品木 测试', 'role': '砍补亲品木'}]})
        errors = self.audit()
        for field in ('name', 'role'):
            self.assertIn(f'thanks[0].{field}: Han in en', errors)

    def test_about_author_is_not_allowlisted(self):
        self.write('locales/zh.json', {'about.dev': '开发：王大爷工作室'})
        self.write('locales/en.json', {'about.dev': 'Developer: 小坚来了'})
        self.assertIn('game about.dev: Han in en', self.audit())

    def test_menu_does_not_mask_game_and_unregistered_pair_cannot_fill_key(self):
        self.write('locales/en.json', {'about.dev': '开发'})
        self.write('locales/studio_menu.json', {'zh': {'about.dev': '开发'}, 'en': {'about.dev': 'Developer'}})
        self.write('locales/new/zh.json', {'about.dev': '开发'})
        errors = self.audit()
        for fragment in ('game about.dev: missing zh', 'game about.dev: Han in en', 'unregistered in Loc.LocaleSections', 'new/en.json'):
            self.assertIn(fragment, errors.replace('\\', '/'))
        self.assertNotIn('menu about.dev:', errors)

    def test_invalid_json_fails_even_if_later_layer_replaces_it(self):
        self.write('locales/z/en.json', '{"row": NaN}')
        self.write('locales/a/en.json', {'row': 'Fine'})
        self.assertIn('invalid JSON constant NaN', self.audit())
        self.write('locales/z/en.json', '{"row": "bad",}')
        self.assertIn('z/en.json', self.audit().replace('\\', '/'))

    def test_both_missing_reported_at_real_call_even_in_interpolation(self):
        self.write('scripts/UI.cs', '''// Loc.Tr("doc.only")
/* Loc.TrF("doc.block", 9) */
string help = @"Loc.Tr(""help.only"")";
string text = $"{{not a call}} {Loc.TrF(
    "brand.new_key", Loc.Tr("nested.key"))}";
Loc /* note */ . Tr( @"verbatim.key" );
Loc.Tr("evt.prefix" + suffix);
Loc.Tr(flag ? "choice.left" : "choice.right");
''')
        self.write('locales/z/zh.json', {'nested.key': '嵌套', 'choice.right': '右'})
        self.write('locales/z/en.json', {'nested.key': 'Nested', 'choice.right': 'Right'})
        self.write('locales/studio_menu.json', {l: {'brand.new_key': 'menu only'} for l in ('en', 'zh')})
        errors = self.audit()
        self.assertIn('scripts/UI.cs:4: brand.new_key: source reference missing zh, en', errors)
        self.assertIn('verbatim.key: source reference missing zh, en', errors)
        self.assertIn('choice.left: source reference missing zh, en', errors)
        self.assertEqual(len(errors.splitlines()), 3, errors)

    def test_dynamic_inputs_come_from_source_not_existing_translation_prefix(self):
        self.write('scripts/TutorialManager.cs', 'string[] ChapterKeys = { "plan", /*old*/ "ship" };')
        self.write('scripts/GameData.cs', 'enum SkillType : int { Program = 1, Audio }')
        self.write('scripts/StoryEvents.cs', 'Choice("C", log); Loc.Tr("evt.streamer_meme.opt" + suffix);')
        keys = ('tut.plan.title', 'tut.plan.body', 'tut.ship.title', 'skill.Program', 'skill.Audio',
                *(f'workui.contract.{s}.{i}' for s in ('Audio', 'Program') for i in range(3)))
        for lang in ('zh', 'en'):
            catalog = dict.fromkeys(keys, 'OK')
            if lang == 'en':
                del catalog['workui.contract.Audio.2']
            self.write(f'locales/z/{lang}.json', catalog)
        errors = self.audit()
        self.assertIn('tut.ship.body: source reference missing zh, en', errors)
        self.assertIn('evt.streamer_meme.optC: source reference missing zh, en', errors)
        self.assertIn('workui.contract.Audio.2: source reference missing en', errors)
        self.assertNotIn('evt.streamer_meme.opt:', errors)

    def test_builtin_cashbook_reason_even_when_both_languages_have_generic_fallback(self):
        self.write('scripts/SoftwareStudio.cs', 'res.SpendMoney(Math.Min(limit, price), "software_service", "custom.title"); '
                   'res.EarnMoney(1, modCategory);')
        self.write('scripts/ModTestRunner.cs', 'res.EarnMoney(1, "test_negative");')
        for lang in ('zh', 'en'):
            self.write(f'locales/{lang}.json', {'cashbook.other_expense': 'Other expenses'})
        self.assertEqual(self.audit(), 'scripts/SoftwareStudio.cs:1: cashbook.tx.software_service: source reference missing zh, en')

    def test_playtest_in_code_provider_is_scoped_to_its_wrapper(self):
        self.write('scripts/PlaytestText.cs', 'string[] Entries = { ("ok", "确定", "Okay") };')
        self.write('scripts/Screen.cs', 'PlaytestText.Get("ok"); PlaytestText.Get("typo"); Loc.Tr("playtest.ok");')
        errors = self.audit()
        self.assertIn('playtest.typo: missing from PlaytestText.Entries', errors)
        self.assertIn('playtest.ok: source reference missing zh, en', errors)
        self.assertEqual(len(errors.splitlines()), 2, errors)

    def test_optional_mod_args_and_user_ids_remain_optional(self):
        self.write('scripts/ModConsole.cs', 'RegisterBuiltin("demo", run); Loc.Tr($"modui.command.{Name}"); '
                   'if (Loc.HasKey($"modui.args.{Name}")) Loc.Tr($"modui.args.{Name}");')
        self.write('scripts/VictoryManager.cs', 'const string Known = "secret"; '
                   'EndingDefinition[] Endings = { new(Known, true), new("display") };')
        self.write('scripts/GameDevManager.cs', 'Enumerable.Range(1, 2).Select(index => Loc.Tr($"review.outlet_{index}"));')
        errors = self.audit()
        for expected in ('modui.command.demo', 'ending.secret.title', 'ending.display.scene', 'review.outlet_2'):
            self.assertIn(expected + ': source reference missing zh, en', errors)
        self.assertNotIn('modui.args.', errors)
        self.assertNotIn('review.outlet_0', errors)


if __name__ == '__main__':
    unittest.main()
