"""Two fixed Lenovo CPU limits, with a durable journal before any hardware write."""
import json
import os
import tempfile
import time
from pathlib import Path


def point(pair):
    return dict(pl1=pair[0], pl2=pair[1], time=int(time.time()))


def values(record):
    return record['pl1'], record['pl2']


class CpuPower:
    def __init__(self, root, directory):
        self.root = root
        self.directory = directory
        self.file = directory / 'cpu-limits.json'
        self.trial = None

    def records(self):
        try:
            data = json.loads(self.file.read_text())
        except FileNotFoundError:
            return {}
        except ValueError as error:
            raise ValueError('功耗备份损坏，已停止写入') from error
        if not isinstance(data, dict) or any(
                key not in ('manual', 'previous', 'pending') or not isinstance(rec, dict)
                or set(rec) != {'pl1', 'pl2', 'time'}
                or not all(type(x) is int and 0 < x < 2**63 for x in rec.values())
                or not rec['pl1'] <= rec['pl2'] <= 1000
                for key, rec in data.items()):
            raise ValueError('无法校验功耗备份，已停止写入')
        return data

    def _save(self, data):
        self.save_journal(self.file, data)

    def save_journal(self, file, data):
        self.directory.mkdir(mode=0o700, exist_ok=True)
        if self.directory.is_symlink() or self.directory.stat().st_uid != os.geteuid() or \
                self.directory.stat().st_mode & 0o077:
            raise ValueError('功耗备份目录权限不正确')
        fd, name = tempfile.mkstemp(dir=self.directory)
        try:
            with os.fdopen(fd, 'w') as stream:
                json.dump(data, stream)
                stream.flush()
                os.fsync(stream.fileno())
            os.replace(name, file)
            directory = os.open(self.directory, os.O_DIRECTORY)
            try:
                os.fsync(directory)
            finally:
                os.close(directory)
        finally:
            Path(name).unlink(missing_ok=True)

    def guard(self):
        if (self.root / 'class/dmi/id/product_name').read_text().strip() != '83DG':
            raise ValueError('仅支持联想 83DG')
        drivers = [d for d in self.root.glob('class/platform-profile/platform-profile-*')
                   if (d / 'name').read_text().strip() == 'lenovo-wmi-gamezone']
        if len(drivers) != 1 or (drivers[0] / 'profile').read_text().strip() != 'custom' or \
                'custom' not in (drivers[0] / 'choices').read_text().split():
            raise ValueError('请先切换到联想自定义模式')
        if not any(path.read_text().strip() == 'Mains' and
                   (path.parent / 'online').read_text().strip() == '1'
                   for path in self.root.glob('class/power_supply/*/type')):
            raise ValueError('请连接电源适配器')

    def _read(self):
        self.guard()
        roots = list(self.root.glob('class/firmware-attributes/lenovo-wmi-other-*'))
        if len(roots) != 1:
            raise ValueError('无法唯一识别联想功耗接口')
        paths = tuple(roots[0] / 'attributes' / key for key in ('ppt_pl1_spl', 'ppt_pl2_sppt'))
        return paths, tuple(int((p / 'current_value').read_text()) for p in paths)

    @staticmethod
    def _validate(paths, pair):
        if len(pair) != 2 or not all(type(n) is int for n in pair) or pair[0] > pair[1]:
            raise ValueError('PL1 不能超过 PL2')
        for path, value in zip(paths, pair):
            lo, hi, step = (int((path / k).read_text()) for k in ('min_value', 'max_value', 'scalar_increment'))
            if (path / 'type').read_text().strip() != 'integer' or not 0 < lo <= value <= hi <= 1000 \
                    or step <= 0 or (value - lo) % step:
                raise ValueError('不符合固件提供的功耗范围或步进')

    @staticmethod
    def write(path, value):
        path.write_text(f'{value}\n', encoding='ascii')

    def _apply(self, expected, target):
        # Raise the short limit first if the new sustained limit would exceed it.
        order = (1, 0) if target[0] > expected[1] else (0, 1)
        for i in order:
            if expected[i] == target[i]:
                continue
            paths, actual = self._read()
            if actual != expected:
                raise ValueError('功耗参数已变化，请重新读取')
            self._validate(paths, target)
            self.guard()
            self.write(paths[i] / 'current_value', target[i])
            expected = tuple(target[j] if i == j else expected[j] for j in (0, 1))
            for delay in (0, .05, .15, .3):
                if delay:
                    time.sleep(delay)
                if self._read()[1] == expected:
                    break
            else:
                raise ValueError('写入后功耗回读不一致')
        if self._read()[1] != target:
            raise ValueError('最终功耗回读不一致')

    def _current(self, expected):
        paths, actual = self._read()
        if actual != expected:
            raise ValueError('当前值与确认时不同，请刷新后重试')
        self._validate(paths, actual)
        return paths

    def backup(self, expected):
        data = self.records()
        if 'pending' in data or self.trial:
            raise ValueError('请先处理未完成的功耗调整')
        self._current(expected)
        self._save({**data, 'manual': point(expected)})

    def begin(self, source, expected, target):
        if self.trial:
            raise ValueError('正在试用另一组功耗参数')
        data = self.records()
        if 'pending' in data and source != 'pending':
            raise ValueError('上次调整未完成，请先恢复中断前的参数')
        if source != 'edit' and (source not in data or values(data[source]) != target):
            raise ValueError('备份已变化，请重新确认')
        self._validate(self._current(expected), target)
        if source == 'pending':
            # Replaying a journal is idempotent. Keep it until fully verified.
            self._apply(expected, target)
            del data['pending']
            self._save(data)
            return False
        if target == expected:
            raise ValueError('当前功耗与目标相同')
        self._save({**data, 'pending': point(expected)})
        self.trial = (expected, target)
        try:
            self._apply(expected, target)
            return True
        except (OSError, ValueError) as error:
            self.finish(False)
            raise ValueError(f'{error}，原值已恢复') from error

    def finish(self, keep):
        if self.trial is None:
            raise ValueError('没有进行中的功耗试用，请刷新状态')
        original, target = self.trial
        self.trial = None
        data = self.records()
        if 'pending' not in data or values(data['pending']) != original:
            raise ValueError('中断记录异常，已停止写入')
        try:
            if keep:
                self._current(target)
                data['previous'] = data['pending']
            else:
                self._apply(self._read()[1], original)
            del data['pending']
            self._save(data)
        except (OSError, ValueError) as error:
            # A failed commit must not leave an unconfirmed trial active.
            if keep:
                try:
                    self._apply(self._read()[1], original)
                    self._save({k: v for k, v in self.records().items() if k != 'pending'})
                except (OSError, ValueError):
                    pass
                else:
                    raise ValueError(f'{error}，原值已恢复') from error
            raise ValueError(f'{error}。未确认恢复，请接电并在自定义模式中恢复中断记录') from error
