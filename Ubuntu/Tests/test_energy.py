"""Package power calculations on fake RAPL domains. No real sensor access."""
import sys
import tempfile
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Platform'))
import service


class EnergyTests(unittest.TestCase):
    def setUp(self):
        tmp = tempfile.TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.pkg = self.root / 'class/powercap/intel-rapl:0'
        self.pkg.mkdir(parents=True)
        (self.pkg / 'name').write_text('package-0')
        (self.pkg / 'max_energy_range_uj').write_text('1000000000')
        self.counter = self.pkg / 'energy_uj'
        self.assertTrue(hasattr(service, 'PackagePower'), 'missing read-only RAPL sampler')
        self.meter = service.PackagePower(self.root)

    def sample(self, at, microjoules):
        self.counter.write_text(str(microjoules))
        return self.meter.read(at)

    def test_interval_and_rate_limit(self):
        self.assertEqual(self.sample(3, 1000000), -1)
        self.assertEqual(self.sample(3.1, 7000000), -1)
        self.assertEqual(self.sample(5, 26000000), 12.5)
        self.assertEqual(self.sample(5.4, 36000000), 12.5)
        self.assertEqual(self.sample(7, 46000000), 10.0)
        self.assertEqual(self.counter.read_text(), '46000000')

    def test_wraparound_and_resume(self):
        self.assertEqual(self.sample(1, 990000000), -1)
        self.assertEqual(self.sample(3, 10000000), 10.0)
        self.assertEqual(self.sample(123, 20000000), -1)
        self.assertEqual(self.sample(125, 60000000), 20.0)

    def test_missing_invalid_or_wrong_domain_not_power(self):
        self.assertEqual(self.meter.read(1), -1)
        self.assertEqual(self.sample(3, 1100000000), -1)
        (self.pkg / 'name').write_text('psys')
        self.assertEqual(self.sample(5, 50000000), -1)
        self.assertEqual(self.sample(7, 80000000), -1)

    def test_ignores_duplicate_mmio_and_core_domains(self):
        for name in ('intel-rapl-mmio:0', 'intel-rapl:0:0'):
            other = self.pkg.parent / name
            other.mkdir()
            (other / 'name').write_text('core' if name.endswith(':0:0') else 'package-0')
            (other / 'energy_uj').write_text('50000000')
            (other / 'max_energy_range_uj').write_text('1000000000')
        self.sample(1, 70000000)
        self.assertEqual(self.sample(3, 93000000), 11.5)


if __name__ == '__main__':
    unittest.main()
