"""Exercise only a private, disposable imitation of the kernel attributes."""
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Platform'))
from cpu_power import CpuPower


def fixture(root):
    def put(name, value):
        path = root / name
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(str(value))
    put('class/dmi/id/product_name', '83DG')
    put('class/power_supply/ACAD/type', 'Mains')
    put('class/power_supply/ACAD/online', 1)
    for k, v in [('name', 'lenovo-wmi-gamezone'), ('profile', 'custom'), ('choices', 'balanced custom')]:
        put('class/platform-profile/platform-profile-0/' + k, v)
    for key, current, low, high in [('ppt_pl1_spl', 60, 50, 115), ('ppt_pl2_sppt', 85, 60, 167)]:
        for k, v in [('type', 'integer'), ('current_value', current), ('min_value', low),
                     ('max_value', high), ('scalar_increment', 1)]:
            put('class/firmware-attributes/lenovo-wmi-other-0/attributes/' + key + '/' + k, v)


class PowerTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name) / 'sys'
        self.state = self.root.parent / 'private'
        fixture(self.root)
        self.profile = self.root / 'class/platform-profile/platform-profile-0/profile'
        self.ac = self.root / 'class/power_supply/ACAD/online'
        self.attrs = sorted(self.root.rglob('current_value'))
        self.cpu = CpuPower(self.root, self.state)
        self.base = (60, 85)
        self.new = (59, 84)
        self.writes = []
        self.write = self.cpu.write
        def record(file, value):
            self.writes.append((self.attrs.index(file), value))
            self.write(file, value)
        self.cpu.write = record

    def actual(self):
        return tuple(int(p.read_text()) for p in self.attrs)

    def test_guards(self):
        for target in [(49, 85), (60, 168), (86, 85), (115, 60), (60, 0), (True, 85)]:
            with self.assertRaises(ValueError):
                self.cpu.begin('edit', self.base, target)
        with self.assertRaises(ValueError):
            self.cpu.begin('edit', (61, 85), self.new)
        for p, bad in [(self.ac, '0'), (self.profile, 'balanced'),
                       (self.root / 'class/dmi/id/product_name', 'other'),
                       (self.attrs[0].parent / 'scalar_increment', '2'),
                       (self.attrs[0].parent / 'scalar_increment', '0')]:
            old = p.read_text()
            p.write_text(bad)
            with self.assertRaises(ValueError):
                self.cpu.begin('edit', self.base, self.new)
            p.write_text(old)
        (self.attrs[0].parents[2].parent / 'lenovo-wmi-other-2').mkdir()
        with self.assertRaises(ValueError):
            self.cpu.begin('edit', self.base, self.new)
        self.assertEqual(self.writes, [])

    def test_save_and_confirm_restore(self):
        self.cpu.backup(self.base)
        self.assertEqual(self.writes, [])
        self.assertTrue(self.cpu.begin('edit', self.base, self.new))
        self.assertEqual(self.actual(), self.new)
        self.cpu.finish(True)
        records = self.cpu.records()
        self.assertNotIn('pending', records)
        self.assertEqual(records['previous']['pl1'], 60)
        with self.assertRaises(ValueError):
            self.cpu.begin('manual', self.new, (60, 86))
        self.cpu.begin('manual', self.new, self.base)
        self.cpu.finish(True)
        self.assertEqual(self.actual(), self.base)
        self.assertEqual(self.cpu.records()['manual']['pl1'], 60)
        self.assertEqual(self.cpu.records()['previous']['pl1'], 59)
        self.assertEqual(self.state.stat().st_mode & 0o777, 0o700)

    def test_write_order_and_cancel(self):
        self.cpu.begin('edit', self.base, (100, 110))
        self.assertEqual(self.writes, [(1, 110), (0, 100)])
        self.cpu.finish(False)
        self.assertEqual(self.writes[2:], [(0, 60), (1, 85)])
        self.assertEqual(self.actual(), self.base)
        self.assertNotIn('pending', self.cpu.records())

    def test_skip_unchanged_and_detect_wrong_readback(self):
        self.cpu.begin('edit', self.base, (59, 85))
        self.assertEqual(self.writes, [(0, 59)])
        self.cpu.finish(False)
        self.cpu.write = lambda p, v: None
        with self.assertRaisesRegex(ValueError, '回读'):
            self.cpu.begin('edit', self.base, self.new)
        self.assertNotIn('pending', self.cpu.records())

    def test_second_write_fails_and_rolls_back(self):
        def fail(file, value):
            if file == self.attrs[1]:
                raise OSError('simulated fault')
            self.write(file, value)
        self.cpu.write = fail
        with self.assertRaisesRegex(ValueError, '恢复'):
            self.cpu.begin('edit', self.base, self.new)
        self.assertEqual(self.actual(), self.base)
        self.assertNotIn('pending', self.cpu.records())

    def test_lost_ac_or_profile_keeps_journal_across_restart(self):
        for path, bad, good in [(self.ac, '0', '1'), (self.profile, 'balanced', 'custom')]:
            self.cpu.begin('edit', self.base, self.new)
            path.write_text(bad)
            with self.assertRaises(ValueError):
                self.cpu.finish(False)
            self.assertEqual(self.actual(), self.new)
            reopened = CpuPower(self.root, self.state)
            self.assertIn('pending', reopened.records())
            path.write_text(good)
            with self.assertRaises(ValueError):
                reopened.begin('edit', self.new, (55, 80))
            with self.assertRaises(ValueError):
                reopened.backup(self.new)
            self.assertFalse(reopened.begin('pending', self.new, self.base))
            self.assertEqual(self.actual(), self.base)
            self.assertNotIn('pending', reopened.records())

    def test_commit_requires_the_target_is_still_active(self):
        self.cpu.begin('edit', self.base, self.new)
        self.attrs[1].write_text('83')
        with self.assertRaisesRegex(ValueError, '恢复'):
            self.cpu.finish(True)
        self.assertEqual(self.actual(), self.base)
        self.assertNotIn('pending', self.cpu.records())

    def test_failure_in_a_later_trial_keeps_both_older_backups(self):
        self.cpu.backup(self.base)
        self.cpu.begin('edit', self.base, self.new)
        self.cpu.finish(True)
        saved = self.cpu.records()
        self.cpu.begin('edit', self.new, (58, 83))
        self.cpu.finish(False)
        self.assertEqual(self.cpu.records(), saved)
        self.assertEqual(self.actual(), self.new)

    def test_no_mutation_on_corrupt_state_or_failed_journal(self):
        self.cpu.backup(self.base)
        next(self.state.glob('*.json')).write_text('{')
        with self.assertRaises(ValueError):
            self.cpu.begin('edit', self.base, self.new)
        self.assertEqual(self.writes, [])

    def test_unavailable_storage_never_writes(self):
        self.state.write_text('blocked')
        with self.assertRaises(OSError):
            self.cpu.begin('edit', self.base, self.new)
        self.assertEqual(self.writes, [])

    def test_mid_transaction_power_loss_stops_next_write(self):
        def disconnect(file, value):
            self.write(file, value)
            self.ac.write_text('0')
        self.cpu.write = disconnect
        with self.assertRaises(ValueError):
            self.cpu.begin('edit', self.base, self.new)
        self.assertEqual(self.actual(), (59, 85))
        self.assertEqual(self.cpu.records()['pending']['pl1'], 60)

    def test_recovery_when_already_restored_does_not_rewrite(self):
        self.cpu.begin('edit', self.base, self.new)
        for path, v in zip(self.attrs, self.base):
            path.write_text(str(v))
        self.cpu = CpuPower(self.root, self.state)  # simulate a previous process dying during rollback
        def unexpected(path, value):
            self.fail("unexpected write")
        self.cpu.write = unexpected
        self.writes.clear()
        self.assertFalse(self.cpu.begin('pending', self.base, self.base))
        self.assertEqual(self.writes, [])


if __name__ == '__main__':
    unittest.main()
