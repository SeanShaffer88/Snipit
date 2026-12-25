"""Synthetic row tests for Snipit's exact installed-shortcut migration."""
from copy import deepcopy
from pathlib import Path
import sys
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'packaging' / 'msi-poc'))
from verify_msi import OWNERSHIP_TABLES, shortcut_remainder


def rows(renamed):
    result = {table: [] for table in OWNERSHIP_TABLES}
    suffix = 'Named' if renamed else ''
    display = 'Snipit' if renamed else 'Snipit (Installed)'
    specs = (
        ('Start', 'ProgramMenuFolder', 'Snipit', '{CF71AE16-5B66-419A-945E-5A2497693DC4}', '{F97ADA50-24E8-4492-9B56-37BF78FC5157}'),
        ('Desktop', 'DesktopFolder', 'DesktopShortcut', '{D71CF10A-B4E1-4414-A39E-F7351FA64D04}', '{7C424018-B3A9-49C4-A841-890C209B485D}'),
    )
    for name, directory, feature, old, new in specs:
        component = f'Snipit{name}Link{suffix}'
        marker = f'reg{name}{suffix}'
        result['Component'].append([component, new if renamed else old, directory, '260', '', marker])
        result['Registry'].append([marker, '1', r'Software\Snipit\WindowsInstaller', f'{name}Shortcut{suffix}', '#1', component])
        result['FeatureComponents'].append([feature, component])
        result['Shortcut'].append([f'Snipit{name}', directory, f'abcd|{display}', component, '[SnipitMsiRoot]Snipit.exe'])
    result['Directory'].append(['SnipitMsiRoot', 'LocalAppDataFolder', 'Snipit-Installed'])
    return result


class ShortcutOwnershipTests(unittest.TestCase):
    def test_exact_migration_preserves_other_rows(self):
        old, new = rows(False), rows(True)
        snapshot = deepcopy(new)
        self.assertEqual(shortcut_remainder(old, renamed=False), shortcut_remainder(new, renamed=True))
        self.assertEqual(new, snapshot)
        self.assertEqual(shortcut_remainder(new, renamed=True)['Directory'], new['Directory'])

    def test_wrong_rows_refused(self):
        for table, column, value in (
            ('Component', 1, '{CF71AE16-5B66-419A-945E-5A2497693DC4}'),
            ('Component', 2, 'DesktopFolder'),
            ('Component', 5, ''),
            ('Registry', 3, 'StartShortcut'),
            ('Registry', 2, 'Software\\Unrelated'),
            ('Shortcut', 2, 'Snipit (Installed)'),
            ('Shortcut', 4, '[SystemFolder]cmd.exe'),
            ('FeatureComponents', 0, 'DesktopShortcut'),
        ):
            with self.subTest(table=table, column=column):
                wrong = rows(True)
                wrong[table][0][column] = value
                with self.assertRaises(ValueError):
                    shortcut_remainder(wrong, renamed=True)

    def test_extra_shortcut_and_file_refused(self):
        for table, row in (
            ('Shortcut', ['Extra', 'DesktopFolder', 'Extra', 'Foreign', 'foreign.exe']),
            ('File', ['extra', 'SnipitStartLinkNamed', 'extra.txt', '0']),
        ):
            with self.subTest(table=table):
                wrong = rows(True)
                wrong[table].append(row)
                with self.assertRaises(ValueError):
                    shortcut_remainder(wrong, renamed=True)

    def test_legacy_is_not_current(self):
        with self.assertRaises(ValueError):
            shortcut_remainder(rows(False), renamed=True)


if __name__ == '__main__':
    unittest.main(verbosity=2)
