"""NVIDIA P0 offsets. Do not load NVML for a sleeping or unrelated PCI device."""
import ctypes
from contextlib import contextmanager


class ClockOffset(ctypes.Structure):
    # nvmlClockOffset_v1_t in nvml.h
    _fields_ = [('version', ctypes.c_uint), ('domain', ctypes.c_int), ('pstate', ctypes.c_int),
                ('offset', ctypes.c_int), ('minimum', ctypes.c_int), ('maximum', ctypes.c_int)]


# Additional application limits, not a claim about stable operating frequencies.
DOMAINS = {'core_offset': (0, 200), 'memory_offset': (2, 1000)}
PCI = '0000:01:00.0'


def check(code):
    if code:
        description = {3: '不支持此操作', 4: '驱动拒绝授权', 15: '设备已断开'}.get(code, '操作失败')
        raise ValueError(f'NVIDIA 驱动{description}（NVML {code}）')


class Nvidia:
    def __init__(self, root):
        self.pci = root / 'bus/pci/devices' / PCI

    @contextmanager
    def device(self, key):
        if key not in DOMAINS or any((self.pci / p).read_text().strip() != expected for p, expected in (
                ('vendor', '0x10de'), ('subsystem_vendor', '0x17aa'), ('power/runtime_status', 'active'))):
            raise ValueError('内置 NVIDIA 独显未就绪或正在休眠')
        domain, cap = DOMAINS[key]
        try:
            lib = ctypes.CDLL('libnvidia-ml.so.1')
            check(lib.nvmlInit_v2())
            try:
                handle = ctypes.c_void_p()
                check(lib.nvmlDeviceGetHandleByPciBusId_v2(PCI.encode('ascii'), ctypes.byref(handle)))
                info = ClockOffset(ctypes.sizeof(ClockOffset) | (1 << 24), domain, 0)
                check(lib.nvmlDeviceGetClockOffsets(handle, ctypes.byref(info)))
                low = max(info.minimum, -cap)
                high = min(info.maximum, cap)
                if not low <= info.offset <= high or not low <= 0 <= high or low == high:
                    raise ValueError('当前频偏或驱动范围超出应用限制，无法保证恢复')
                yield lib, handle, info, range(low, high + 1)
            finally:
                lib.nvmlShutdown()
        except AttributeError as exc:
            raise ValueError('当前 NVIDIA 驱动缺少频偏接口') from exc

    def read(self, key):
        with self.device(key) as (_, _, info, choices):
            return dict(current=[info.offset], choices=list(choices), default=[0])

    def write(self, key, values):
        with self.device(key) as (lib, handle, info, choices):
            if len(values) != 1 or type(values[0]) is not int or values[0] not in choices:
                raise ValueError('频偏不符合驱动范围')
            info.offset = values[0]
            check(lib.nvmlDeviceSetClockOffsets(handle, ctypes.byref(info)))
