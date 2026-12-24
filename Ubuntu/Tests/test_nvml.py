"""Exercise NVML's v1 ABI using a stand-in driver, never the host GPU."""
import ctypes
from pathlib import Path
import sys
import unittest
from tempfile import TemporaryDirectory
from unittest.mock import patch

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Platform'))
from gpu_clock import Nvidia


class Driver:
    def __init__(self):
        self.offsets = {0: -12, 2: 70}
        self.exit = 0
        self.fail = 0

    def nvmlInit_v2(self):
        return 0

    def nvmlDeviceGetHandleByPciBusId_v2(self, address, ptr):
        assert address == b'0000:01:00.0'
        ctypes.cast(ptr, ctypes.POINTER(ctypes.c_void_p))[0] = 23
        return 0

    def nvmlDeviceGetClockOffsets(self, handle, data):
        v = ctypes.cast(data, ctypes.POINTER(ctypes.c_int))
        assert handle.value == 23 and v[0] == 0x1000018 and v[2] == 0
        v[3], v[4], v[5] = self.offsets[v[1]], -150, 3000
        return self.fail

    def nvmlDeviceSetClockOffsets(self, handle, data):
        v = ctypes.cast(data, ctypes.POINTER(ctypes.c_int))
        assert handle.value == 23 and v[0] == 0x1000018 and v[2] == 0
        self.offsets[v[1]] = v[3]
        return 0

    def nvmlShutdown(self):
        self.exit += 1
        return 0


class ClockTests(unittest.TestCase):
    def setUp(self):
        tmp = TemporaryDirectory()
        self.addCleanup(tmp.cleanup)
        self.root = Path(tmp.name)
        self.pci = self.root / 'bus/pci/devices/0000:01:00.0'
        (self.pci / 'power').mkdir(parents=True)
        for f, val in [('vendor', '0x10de'), ('subsystem_vendor', '0x17aa'), ('power/runtime_status', 'active')]:
            (self.pci / f).write_text(val)
        self.driver = Driver()
        patcher = patch('ctypes.CDLL', return_value=self.driver)
        self.lib = patcher.start()
        self.addCleanup(patcher.stop)
        self.gpu = Nvidia(self.root)

    def test_p0_signed_offsets_and_range_intersection(self):
        core = self.gpu.read('core_offset')
        self.assertEqual(core['current'], [-12])
        self.assertEqual((min(core['choices']), max(core['choices'])), (-150, 200))
        self.assertEqual(self.gpu.read('memory_offset')['current'], [70])
        self.gpu.write('memory_offset', [-135])
        self.assertEqual(self.driver.offsets, {0: -12, 2: -135})
        self.assertEqual(self.driver.exit, 3)

    def test_does_not_wake_or_target_foreign_device(self):
        for key in ['power/runtime_status', 'vendor', 'subsystem_vendor']:
            p = self.pci / key
            old = p.read_text()
            p.write_text('other')
            with self.assertRaises(ValueError):
                self.gpu.read('core_offset')
            p.write_text(old)
        self.lib.assert_not_called()

    def test_unsupported_or_driver_limits_must_not_be_bypassed(self):
        for bad in [201, -151]:
            with self.assertRaises(ValueError):
                self.gpu.write('core_offset', [bad])
        self.driver.fail = 3
        with self.assertRaises(ValueError):
            self.gpu.write('memory_offset', [100])
        self.assertEqual(self.driver.offsets, {0: -12, 2: 70})
        self.assertEqual(self.driver.exit, 3)


if __name__ == '__main__':
    unittest.main()
