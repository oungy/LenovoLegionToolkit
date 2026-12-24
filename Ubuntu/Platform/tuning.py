"""Reversible single-setting trials for Legion WMI controls and NVIDIA P0."""
import json
import time

from gpu_clock import DOMAINS, Nvidia

BRIDGE = 'bus/wmi/devices/92549549-4BDE-4F06-AC04-CE8BF898DBAA/llt'
SECTIONS = {
    'advanced': ('cpu_cross', 'cpu_tau', 'cpu_temp'),
    'gpu': ('gpu_tgp', 'gpu_boost', 'gpu_temp', 'gpu_tpp'),
    'fan': ('fan_full', 'fan_curve'),
    'clock': tuple(DOMAINS),
}
KEYS = {key for group in SECTIONS.values() for key in group}
BOUNDS = {
    'cpu_temp': (85, 97), 'cpu_cross': (30, 75), 'cpu_tau': (0, 56),
    'gpu_tgp': (55, 115), 'gpu_boost': (10, 25), 'gpu_temp': (75, 87),
    'gpu_tpp': (10, 100), 'fan_full': (0, 1),
}
DISCRETE = {
    'cpu_tau': [20, 24, 28, 32, 40, 48, 56],
    'gpu_tgp': [55, 60, 80, 90, 115],
    'gpu_boost': [10, 15, 20, 25],
}
MINIMUM = [1, 2, 2, 3, 4, 5, 6, 8, 8, 8]


def validate(key, values, item=None):
    if key not in KEYS or not isinstance(values, list) or not all(type(n) is int for n in values):
        raise ValueError('参数名称或格式不正确')
    if key == 'fan_curve':
        if len(values) != 10 or values != sorted(values) or any(
                not low <= n <= 10 for low, n in zip(MINIMUM, values)):
            raise ValueError('风扇曲线必须为十档非递减等级，并符合各点下限')
        return
    if len(values) != 1:
        raise ValueError('仅接受一个数值')
    n = values[0]
    if key in DOMAINS:
        if abs(n) > DOMAINS[key][1]:
            raise ValueError('超出频偏限制')
    else:
        lo, hi = BOUNDS[key]
        if not lo <= n <= hi or key in DISCRETE and n not in DISCRETE[key]:
            raise ValueError('超出机型限制')
    if item is not None and n not in item['choices']:
        raise ValueError('不符合当前驱动提供的可选值')


class Hardware:
    def __init__(self, root):
        self.root = root
        self.bridge = root / BRIDGE
        self.nvidia = Nvidia(root)

    def path(self, key):
        if key not in SECTIONS['advanced'] + SECTIONS['gpu'] + SECTIONS['fan']:
            raise ValueError('不支持的固件参数')
        if (self.root / 'class/dmi/id/bios_version').read_text().strip() != 'NMCN28WW':
            raise ValueError('未验证此 BIOS 的 WMI 协议')
        return self.bridge / key

    def read(self, key):
        if key in DOMAINS:
            return self.nvidia.read(key)
        fields = [int(n) for n in self.path(key).read_text().split()]
        if key == 'fan_curve':
            validate(key, fields)
            return dict(current=fields, choices=[], default=list(range(1, 11)))
        current, default, lo, hi, step = fields
        low, high = BOUNDS[key]
        if not low <= lo < hi <= high or not 0 <= step <= hi - lo or not step and key not in DISCRETE:
            raise ValueError('固件范围或步长无效')
        options = DISCRETE[key] if key in DISCRETE else range(lo, hi + 1, step)
        choices = [n for n in options if lo <= n <= hi and (not step or (n - lo) % step == 0)]
        item = dict(current=[current], choices=choices, default=[default])
        validate(key, [current], item)
        validate(key, [default], item)
        return item

    def write(self, key, values):
        validate(key, values)
        if key in DOMAINS:
            self.nvidia.write(key, values)
        else:
            self.path(key).write_text(' '.join(map(str, values)) + '\n', encoding='ascii')


class Tuning:
    def __init__(self, cpu, hardware=None):
        self.cpu = cpu
        self.file = cpu.directory / 'tuning.json'
        self.hardware = hardware or Hardware(cpu.root)
        self.trial = None

    def records(self):
        try:
            data = json.loads(self.file.read_text())
        except FileNotFoundError:
            return {}
        if not isinstance(data, dict) or data.keys() - {'pending', 'previous'}:
            raise ValueError('无法校验调节记录')
        for group, records in data.items():
            if not isinstance(records, dict) or (group == 'pending' and len(records) != 1):
                raise ValueError('调节记录损坏，已停止写入')
            for key, values in records.items():
                validate(key, values)
        return data

    def state(self, section):
        if section not in SECTIONS and section != 'status':
            raise ValueError('不支持的参数分组')
        data = self.records()
        ready = (self.cpu.root / BRIDGE).is_dir()
        items, errors = {}, {}
        if section != 'status':
            if (self.cpu.root / 'class/dmi/id/product_name').read_text().strip() != '83DG':
                raise ValueError('仅支持联想 83DG')
            if section != 'clock':
                # Some firmware getters initialise an empty table. Only query
                # in custom mode, in response to an explicit Load request.
                self.cpu.guard()
            for key in SECTIONS[section]:
                try:
                    items[key] = self.hardware.read(key)
                except (OSError, ValueError) as exc:
                    errors[key] = str(exc)
        return dict(items=items, errors=errors, driver=ready,
                    pending=data.get('pending', {}), previous=data.get('previous', {}))

    def _current(self, key):
        self.cpu.guard()
        return self.hardware.read(key)

    def _apply(self, key, expected, target):
        current = self._current(key)
        validate(key, target, current)
        if current['current'] != expected:
            raise ValueError('参数已变化，请重新读取')
        if target == expected:
            return
        if key == 'fan_curve' and self._current('fan_full')['current'] != [0]:
            raise ValueError('请先关闭风扇全速')
        self.cpu.guard()
        self.hardware.write(key, target)
        # Firmware can acknowledge before committing. Require two successful
        # reads, spaced out for the comparatively slow EC fan table.
        matched = False
        for delay in (0, .08, .16, .3, .4):
            if delay:
                time.sleep(delay)
            same = self._current(key)['current'] == target
            if matched and same:
                return
            matched = same
        raise ValueError('驱动回读与目标值不一致')

    def begin(self, source, key, expected, target):
        validate(key, expected)
        validate(key, target)
        data = self.records()
        if self.trial or 'pending' in self.cpu.records():
            raise ValueError('请先结束试用或恢复 CPU 中断记录')
        if 'pending' in data and source != 'pending':
            raise ValueError('请先恢复中断记录')
        if source not in ('edit', 'pending', 'previous') or (
                source != 'edit' and data.get(source, {}).get(key) != target):
            raise ValueError('恢复记录已变化，请重新确认')
        current = self._current(key)
        validate(key, expected, current)
        validate(key, target, current)
        if current['current'] != expected:
            raise ValueError('当前值与确认时不同，请重新读取')
        if source == 'pending':
            self._apply(key, expected, target)
            del data['pending']
            self.cpu.save_journal(self.file, data)
            return False
        if expected == target:
            raise ValueError('参数没有变化')
        self.cpu.save_journal(self.file, {**data, 'pending': {key: expected}})
        self.trial = key, expected, target
        try:
            self._apply(key, expected, target)
        except (OSError, ValueError) as exc:
            self.finish(False)
            raise ValueError(f'{exc}，已核对原值') from exc
        return True

    def finish(self, keep):
        if not self.trial:
            raise ValueError('没有进行中的试用')
        key, original, target = self.trial
        self.trial = None
        data = self.records()
        if data.get('pending') != {key: original}:
            raise ValueError('中断记录已变化，停止写入')
        if keep:
            try:
                if self._current(key)['current'] != target:
                    raise ValueError('保留时参数回读不同')
                previous = {**data.get('previous', {}), key: original}
                self.cpu.save_journal(self.file, {'previous': previous})
                return
            except (ValueError, OSError) as exc:
                failed = exc
        try:
            actual = self._current(key)['current']
            if actual != original:
                if actual != target:
                    raise ValueError('检测到外部更改，未自动覆盖')
                self._apply(key, target, original)
            del data['pending']
            self.cpu.save_journal(self.file, data)
        except (ValueError, OSError) as exc:
            raise ValueError(f'{exc}。请接电、进入自定义模式后恢复中断记录') from exc
        if keep:
            raise ValueError(f'{failed}，已恢复原值') from failed
