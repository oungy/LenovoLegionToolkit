"""The only devices touched here are temporary attributes and an in-memory NVML endpoint."""
import json
from pathlib import Path
import sys
from tempfile import TemporaryDirectory
import unittest

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Platform'))
sys.path.insert(0, str(Path(__file__).resolve().parent))
from test_cpu import fixture, CpuPower
from tuning import Tuning, Hardware

BRIDGE = 'bus/wmi/devices/92549549-4BDE-4F06-AC04-CE8BF898DBAA/llt'
BASE = [1, 2, 3, 4, 5, 6, 7, 8, 8, 8]
TARGET = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10]


def bridge_fixture(root):
    (root / 'class/dmi/id/bios_version').write_text('NMCN28WW')
    folder = root / BRIDGE
    folder.mkdir(parents=True)
    for name, data in {'cpu_cross': '55 55 30 65 1', 'cpu_temp': '97 97 85 97 1',
                       'cpu_tau': '56 56 0 56 0', 'gpu_temp': '87 87 75 87 1',
                       'gpu_tgp': '60 60 55 115 0', 'gpu_boost': '20 20 10 25 0',
                       'gpu_tpp': '55 55 10 90 1', 'fan_full': '0 0 0 1 1',
                       'fan_curve': '1 2 3 4 5 6 7 8 8 8'}.items():
        (folder / name).write_text(data)
    return folder


class VirtualHardware:
    """Kernel scalar stores update just the current-value column."""
    def __init__(self, root):
        self.real = Hardware(root)
        self.folder = root / BRIDGE
        self.writes = []
        self.offset = [0]
        self.memory_offset = [0]
        self.ignore = False

    def read(self, key):
        if key == 'core_offset':
            return dict(current=self.offset, choices=list(range(-100, 201)), default=[0])
        if key == 'memory_offset':
            return dict(current=self.memory_offset, choices=list(range(-1000, 1001)), default=[0])
        return self.real.read(key)

    def write(self, key, values):
        self.writes.append((key, values))
        if self.ignore:
            return
        if key == 'core_offset':
            self.offset = values
        elif key == 'memory_offset':
            self.memory_offset = values
        else:
            path = self.folder / key
            tail = path.read_text().split()[len(values):]
            self.real.write(key, values)
            if tail:
                path.write_text(path.read_text().strip() + ' ' + ' '.join(tail))


class TuneTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name) / 'sys'
        fixture(self.root)
        self.folder = bridge_fixture(self.root)
        self.cpu = CpuPower(self.root, self.root.parent / 'state')
        self.hw = VirtualHardware(self.root)
        self.session = Tuning(self.cpu, self.hw)
        self.ac = self.root / 'class/power_supply/ACAD/online'
        self.profile = self.root / 'class/platform-profile/platform-profile-0/profile'

    def begin(self, key='gpu_tgp', old=60, new=80, source='edit'):
        return self.session.begin(source, key, [old], [new])

    def test_discrete_gpu_steps_and_restricted_cpu_tau(self):
        gpu = self.session.state('gpu')['items']
        self.assertEqual(gpu['gpu_tgp']['choices'], [55, 60, 80, 90, 115])
        self.assertEqual(gpu['gpu_boost']['choices'], [10, 15, 20, 25])
        self.assertEqual(gpu['gpu_tpp']['choices'][-1], 90)
        cpu = self.session.state('advanced')['items']
        self.assertEqual(cpu['cpu_tau']['choices'], [20, 24, 28, 32, 40, 48, 56])
        self.assertEqual(cpu['cpu_cross']['choices'][-1], 65)
        self.assertEqual(self.hw.writes, [])

    def test_bad_values_and_untrusted_keys_never_written(self):
        for key, old, new in [('gpu_tgp', 60, 70), ('gpu_tgp', 55, 60), ('gpu_boost', 20, 17),
                              ('cpu_tau', 56, 64), ('cpu_temp', 97, 98), ('cpu_cross', 55, 66),
                              ('gpu_temp', 87, 74), ('gpu_tpp', 55, 91), ('fan_full', 0, 2),
                              ('../fan_full', 0, 1), ('fan1_input', 0, 1), ('gpu_tgp', 60, 60),
                              ('core_offset', 0, 201), ('core_offset', 0, True)]:
            with self.assertRaises(ValueError, msg=key):
                self.begin(key, old, new)
        with self.assertRaises(ValueError):
            self.begin(source='previous')
        self.assertEqual(self.hw.writes, [])

    def test_ac_machine_profile_and_corrupt_capabilities(self):
        for path, invalid in [(self.ac, '0'), (self.profile, 'performance'),
                              (self.root / 'class/dmi/id/product_name', '83DF'),
                              (self.root / 'class/dmi/id/bios_version', 'NMCN99WW'),
                              (self.folder / 'gpu_tgp', '60 60 50 9999 0'),
                              (self.folder / 'gpu_tgp', '60 60 55 115')]:
            original = path.read_text()
            path.write_text(invalid)
            with self.assertRaises(ValueError):
                self.begin()
            path.write_text(original)
        self.assertEqual(self.hw.writes, [])

    def test_curve_raw_indices_and_full_speed_are_mutually_exclusive(self):
        for bad in [BASE[:-1], [0]*10, [1]*10, [8]*9+[11], [10]*9+[8], [50]*10, [5600]*10]:
            with self.assertRaises(ValueError):
                self.session.begin('edit', 'fan_curve', BASE, bad)
        self.assertFalse(self.hw.writes)
        self.session.begin('edit', 'fan_curve', BASE, TARGET)
        self.assertEqual(self.hw.read('fan_curve')['current'], TARGET)
        self.session.finish(False)
        self.assertEqual(self.hw.read('fan_curve')['current'], BASE)
        self.begin('fan_full', 0, 1)
        self.session.finish(True)
        with self.assertRaises(ValueError):
            self.session.begin('edit', 'fan_curve', BASE, TARGET)

    def test_previous_is_per_control_and_cancel_reverts(self):
        self.begin()
        self.assertIn('gpu_tgp', self.session.records()['pending'])
        self.session.finish(True)
        self.begin('gpu_boost', 20, 15)
        self.session.finish(True)
        self.begin('gpu_tgp', 80, 60, 'previous')
        self.session.finish(False)
        self.assertEqual(self.hw.read('gpu_tgp')['current'], [80])
        self.assertEqual(self.session.records()['previous'], {'gpu_tgp': [60], 'gpu_boost': [20]})
        self.assertEqual(self.cpu.records(), {})

    def test_interrupted_recovery_cannot_be_redirected(self):
        self.begin()
        self.ac.write_text('0')
        with self.assertRaises(ValueError):
            self.session.finish(False)
        self.ac.write_text('1')
        self.session = Tuning(self.cpu, self.hw)
        with self.assertRaises(ValueError):
            self.begin('gpu_boost', 20, 15)
        with self.assertRaises(ValueError):
            self.begin('gpu_tgp', 80, 55, 'pending')
        self.assertFalse(self.begin('gpu_tgp', 80, 60, 'pending'))
        self.assertEqual(self.hw.read('gpu_tgp')['current'], [60])
        self.assertFalse(self.session.records().get('pending'))

    def test_clock_uses_signed_values_and_lost_or_ignored_write_is_not_success(self):
        self.hw.ignore = True
        with self.assertRaisesRegex(ValueError, '回读'):
            self.begin('core_offset', 0, -50)
        self.assertFalse(self.session.records().get('pending'))
        self.hw.ignore = False
        self.begin('core_offset', 0, -50)
        self.session.finish(False)
        self.assertEqual(self.hw.offset, [0])

    def test_unexpected_external_write_blocks_automatic_overwrite(self):
        self.begin()
        (self.folder / 'gpu_tgp').write_text('90 60 55 115 0')
        with self.assertRaises(ValueError):
            self.session.finish(True)
        self.assertEqual(self.hw.read('gpu_tgp')['current'], [90])
        self.assertTrue(self.session.records()['pending'])

    def test_corrupt_journal_or_changed_cpu_state_blocks_new_trials(self):
        self.cpu._save({'pending': {'pl1': 60, 'pl2': 85, 'time': 100}})
        with self.assertRaises(ValueError):
            self.begin()
        self.cpu._save({})
        self.session.file.write_text(json.dumps({'pending': {'../../bad': [1]}}))
        with self.assertRaises(ValueError):
            self.begin()
        self.assertFalse(self.hw.writes)


if __name__ == '__main__':
    unittest.main()
