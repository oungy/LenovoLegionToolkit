"""Exercise the real 83DG protocol validator without loading a kernel module."""
import ctypes
import subprocess
import tempfile
import unittest
from pathlib import Path

DRIVER = Path(__file__).resolve().parents[1] / 'Driver'


class Firmware(unittest.TestCase):
    @classmethod
    def setUpClass(cls):
        with tempfile.TemporaryDirectory() as tmp:
            so = Path(tmp) / 'probe.so'
            subprocess.run(['cc', '-std=c11', '-shared', '-fPIC', '-nostdlib', '-Werror', '-Wall',
                            '-I', DRIVER, '-o', so, '-x', 'c', '-'], input="""
#include "protocol.h"
int encode(unsigned int *levels, unsigned char *out) { return llt_encode(levels, out); }
int accept(unsigned int key, unsigned int n) { return llt_allowed(key, n); }
int decode(const unsigned char *in, unsigned int size, unsigned int *out) {
    return llt_decode(in, size, out);
}
""", text=True, check=True)
            cls.lib = ctypes.CDLL(str(so))

    def test_custom_payload(self):
        out = (ctypes.c_ubyte * 64)(*[255] * 64)
        self.assertTrue(self.lib.encode((ctypes.c_uint * 10)(1, 2, 3, 4, 5, 6, 7, 8, 8, 8), out))
        self.assertEqual(bytes(out), bytes.fromhex(
            'ff00 0a000000 0100 0200 0300 0400 0500 0600 0700 0800 0800 0800') + bytes(38))

    def test_invalid_fan_indices_and_decreasing_curve(self):
        for v in ([0] + list(range(2, 11)), [1]*10, [1, 3, 2, 4, 5, 6, 7, 8, 9, 10],
                  list(range(1, 10)) + [11], [50] * 10, [1, 2, 3, 4, 5, 6, 7, 7, 8, 9]):
            self.assertFalse(self.lib.encode((ctypes.c_uint * 10)(*v), (ctypes.c_ubyte * 64)()))

    def test_truncated_wrong_size_and_corrupt_firmware_table(self):
        table = (ctypes.c_uint * 22)(10, *range(1, 11), 10, *range(1, 11))
        read = (ctypes.c_uint * 10)()
        self.assertTrue(self.lib.decode(table, 88, read))
        self.assertEqual(list(read), list(range(1, 11)))
        for size in (0, 42, 87, 89):
            self.assertFalse(self.lib.decode(table, size, read))
        table[0] = 9
        self.assertFalse(self.lib.decode(table, 88, read))
        table[0], table[2] = 10, 256
        self.assertFalse(self.lib.decode(table, 88, read))

    def test_fixed_features_and_discrete_values_only(self):
        for key, good, bad in [(0x0202ff00, [55, 60, 80, 90, 115], [5, 56, 70, 100, 116]),
                               (0x0201ff00, [10, 15, 20, 25], [5, 17, 30]),
                               (0x0107ff00, [20, 28, 56], [0, 31, 160]),
                               (0x04020000, [0, 1], [2]), (0x04030001, [], [0, 1, 2000]),
                               (0x0104ff00, [85, 97], [84, 98]), (0x0203ff00, [75, 87], [74, 88]),
                               (0x0106ff00, [30, 65, 75], [29, 76]), (0xffffffff, [], [0, 1])]:
            for value in good:
                self.assertTrue(self.lib.accept(key, value))
            for value in bad:
                self.assertFalse(self.lib.accept(key, value))


if __name__ == '__main__':
    unittest.main()
