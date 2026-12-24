"""D-Bus activated privileged helper for fixed switches on the Y7000P IRX9."""
import json
import sys
import time
from pathlib import Path

import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

# The D-Bus activation command uses Python isolated mode. Import only from
# the package directory, never the caller's working directory.
sys.path.insert(0, str(Path(__file__).resolve().parent))
from cpu_power import CpuPower
from tuning import Tuning, SECTIONS, KEYS

TRIAL_MS = 30_000
BUS = 'org.legionlinux.Toolkit'
PATH = '/org/legionlinux/Toolkit'


def write_value(root, name, value):
    if (root / 'class/dmi/id/product_name').read_text().strip() != '83DG':
        raise ValueError('仅支持联想 83DG')
    if name == 'custom' and value in ('0', '1'):
        # Only select a Lenovo firmware profile. Never write any power limits.
        drivers = [d for d in root.glob('class/platform-profile/platform-profile-*')
                   if (d / 'name').read_text().strip() == 'lenovo-wmi-gamezone']
        if len(drivers) != 1:
            raise ValueError('无法唯一识别联想平台驱动')
        driver = drivers[0]
        dest = 'custom' if value == '1' else 'balanced'
        if dest not in (driver / 'choices').read_text().split():
            raise ValueError('固件未提供该档位')
        if value == '1' and not any(path.read_text().strip() == 'Mains'
                                    and (path.parent / 'online').read_text().strip() == '1'
                                    for path in root.glob('class/power_supply/*/type')):
            raise ValueError('进入自定义模式需要接通电源')
        profile = driver / 'profile'
        current = profile.read_text().strip()
        if current == dest:
            return
        if value == '0' and current != 'custom':
            raise ValueError('当前已退出自定义模式，请刷新')
        profile.write_text(dest + '\n', encoding='ascii')
        return
    if name == 'charge' and value in ('Standard', 'Long_Life', 'Fast'):
        candidates = list(root.glob('class/power_supply/BAT[0-9]*/charge_types'))
    elif name in ('fnlock', 'usb') and value in ('0', '1'):
        attr = 'fn_lock' if name == 'fnlock' else 'usb_charging'
        candidates = list(root.glob('bus/platform/drivers/ideapad_acpi/VPC2004:*/' + attr))
    else:
        raise ValueError('不支持的选项')
    if len(candidates) != 1:
        raise ValueError('设备不可用或无法唯一识别')
    path = candidates[0]
    if name == 'charge' and value not in [v.strip('[]') for v in path.read_text().split()]:
        raise ValueError('电池不支持该充电模式')
    path.write_text(value + '\n', encoding='ascii')


class PackagePower:
    """Expose a slow, rounded package average, never raw energy counters."""
    def __init__(self, root):
        self.domain = root / 'class/powercap/intel-rapl:0'
        self.previous = None
        self.watts = -1.0

    def read(self, now):
        old = self.previous
        if old and 0 <= now - old[0] < 1:
            return self.watts
        self.previous = None
        self.watts = -1.0
        try:
            if (self.domain / 'name').read_text().strip() != 'package-0':
                return self.watts
            maximum = int((self.domain / 'max_energy_range_uj').read_text())
            current = int((self.domain / 'energy_uj').read_text())
            if not 0 <= current <= maximum or maximum <= 0:
                return self.watts
        except (OSError, ValueError):
            return self.watts
        self.previous = (now, current, maximum)
        if old and old[2] == maximum and 1 <= now - old[0] <= 6:
            delta = current - old[1]
            if delta < 0:
                delta += maximum
            power = delta / (now - old[0]) / 1_000_000
            if 0 <= power <= 500:
                self.watts = round(power, 1)
        return self.watts


class Switches(dbus.service.Object):
    def __init__(self, bus, loop, cpu=None):
        self.cpu = cpu or CpuPower(Path('/sys'), Path('/var/lib/legion-toolkit'))
        self.tuning = Tuning(self.cpu)
        self.energy = PackagePower(self.cpu.root)
        self.owner = None
        self.bus = bus
        self.loop = loop
        self.timer = None
        super().__init__(dbus.service.BusName(BUS, bus=bus, do_not_queue=True), PATH)
        self.expire()

    def expire(self):
        if self.timer:
            GLib.source_remove(self.timer)
        self.timer = GLib.timeout_add_seconds(45, self.loop.quit)

    def authorize(self, sender, operation):
        authority = self.bus.get_object('org.freedesktop.PolicyKit1',
                                        '/org/freedesktop/PolicyKit1/Authority')
        subject = ('system-bus-name', {'name': dbus.String(sender, variant_level=1)})
        ok, _, _ = authority.CheckAuthorization(
            subject, 'org.legionlinux.toolkit.' + operation, dbus.Dictionary({}, signature='ss'),
            dbus.UInt32(0 if operation == 'monitor' else 1), '',
            dbus_interface='org.freedesktop.PolicyKit1.Authority', timeout=65)
        if not ok:
            raise dbus.exceptions.DBusException('未授权', name=BUS + '.Denied')
        self.expire()

    @dbus.service.method(BUS, in_signature='', out_signature='d', sender_keyword='sender')
    def GetPackageWatts(self, sender=None):
        self.authorize(sender, 'monitor')
        return self.energy.read(time.clock_gettime(time.CLOCK_BOOTTIME))

    def check_idle(self):
        if self.owner:
            raise dbus.exceptions.DBusException('请先完成或取消参数试用', name=BUS + '.Busy')

    def change(self, sender, operation, value):
        self.check_idle()
        self.authorize(sender, operation)
        try:
            write_value(Path('/sys'), operation, value)
        except (ValueError, OSError) as error:
            raise dbus.exceptions.DBusException(str(error), name=BUS + '.Failed') from error

    @dbus.service.method(BUS, in_signature='', out_signature='s')
    def GetCpuBackups(self):
        try:
            return json.dumps(self.cpu.records())
        except (ValueError, OSError) as error:
            raise dbus.exceptions.DBusException(str(error), name=BUS + '.Failed') from error

    @dbus.service.method(BUS, in_signature='uu', out_signature='', sender_keyword='sender')
    def SaveCpuBackup(self, first, second, sender=None):
        self.check_idle()
        self.authorize(sender, 'backup')
        try:
            self.cpu.backup((int(first), int(second)))
        except (ValueError, OSError) as error:
            raise dbus.exceptions.DBusException(str(error), name=BUS + '.Failed') from error

    @dbus.service.method(BUS, in_signature='suuuu', out_signature='b', sender_keyword='sender')
    def BeginCpuTrial(self, source, old1, old2, new1, new2, sender=None):
        self.check_idle()
        if source not in ('edit', 'manual', 'previous', 'pending'):
            raise dbus.exceptions.DBusException('未知的功耗来源', name=BUS + '.Failed')
        self.authorize(sender, 'cpu')
        try:
            if source != 'pending' and self.tuning.records().get('pending'):
                raise ValueError('请先恢复中断的显卡、风扇或高级参数')
            started = self.cpu.begin(str(source), (int(old1), int(old2)), (int(new1), int(new2)))
        except (ValueError, OSError) as error:
            raise dbus.exceptions.DBusException(str(error), name=BUS + '.Failed') from error
        return self.start_trial(self.cpu, sender, started)

    @dbus.service.method(BUS, in_signature='s', out_signature='s', sender_keyword='sender')
    def GetTuning(self, section, sender=None):
        self.authorize(sender, 'monitor')
        try:
            return json.dumps(self.tuning.state(str(section)))
        except (ValueError, OSError) as error:
            raise dbus.exceptions.DBusException(str(error), name=BUS + '.Failed') from error

    @dbus.service.method(BUS, in_signature='ssaiai', out_signature='b', sender_keyword='sender')
    def BeginTuneTrial(self, source, key, original, target, sender=None):
        self.check_idle()
        if key not in KEYS or source not in ('edit', 'previous', 'pending') or max(len(original), len(target)) > 10:
            raise dbus.exceptions.DBusException('不支持该参数', name=BUS + '.Failed')
        operation = 'cooling' if key in SECTIONS['fan'] else 'clock' if key in SECTIONS['clock'] else 'limits'
        self.authorize(sender, operation)
        try:
            started = self.tuning.begin(str(source), str(key), list(map(int, original)), list(map(int, target)))
        except (ValueError, OSError) as error:
            raise dbus.exceptions.DBusException(str(error), name=BUS + '.Failed') from error
        return self.start_trial(self.tuning, sender, started)

    def start_trial(self, controller, sender, started):
        if started:
            self.controller = controller
            self.owner = sender
            self.deadline = time.clock_gettime(time.CLOCK_BOOTTIME) + TRIAL_MS / 1000
            self.watchdog = GLib.timeout_add(min(TRIAL_MS, 500), self.check_deadline)
            self.watch = self.bus.watch_name_owner(sender, self.owner_changed)
        return started

    def check_deadline(self):
        if time.clock_gettime(time.CLOCK_BOOTTIME) >= self.deadline:
            return self.cancel_trial()
        return True

    def owner_changed(self, owner):
        if self.owner and not owner:
            self.cancel_trial()

    def cancel_trial(self):
        if self.owner:
            try:
                self.finish_trial(False)
            except (ValueError, OSError) as error:
                print(f'Hardware recovery pending: {error}', file=sys.stderr)
        return False

    def finish_trial(self, keep):
        self.owner = None
        GLib.source_remove(self.watchdog)
        self.watch.cancel()
        self.expire()
        self.controller.finish(keep)

    @dbus.service.method(BUS, in_signature='b', out_signature='', sender_keyword='sender')
    def FinishCpuTrial(self, keep, sender=None):
        self.complete(self.cpu, keep, sender)

    @dbus.service.method(BUS, in_signature='b', out_signature='', sender_keyword='sender')
    def FinishTuneTrial(self, keep, sender=None):
        self.complete(self.tuning, keep, sender)

    def complete(self, controller, keep, sender):
        if not self.owner or sender != self.owner or controller is not self.controller:
            raise dbus.exceptions.DBusException('参数试用已结束或来自其他会话，请刷新', name=BUS + '.Denied')
        try:
            late = keep and time.clock_gettime(time.CLOCK_BOOTTIME) >= self.deadline
            self.finish_trial(bool(keep) and not late)
            if late:
                raise ValueError('确认超时，已恢复原值')
        except (ValueError, OSError) as error:
            raise dbus.exceptions.DBusException(str(error), name=BUS + '.Failed') from error

    @dbus.service.method(BUS, in_signature='s', out_signature='', sender_keyword='sender')
    def SetCharge(self, value, sender=None):
        self.change(sender, 'charge', str(value))

    @dbus.service.method(BUS, in_signature='b', out_signature='', sender_keyword='sender')
    def SetFnLock(self, value, sender=None):
        self.change(sender, 'fnlock', '1' if value else '0')

    @dbus.service.method(BUS, in_signature='b', out_signature='', sender_keyword='sender')
    def SetUsb(self, value, sender=None):
        self.change(sender, 'usb', '1' if value else '0')

    @dbus.service.method(BUS, in_signature='b', out_signature='', sender_keyword='sender')
    def SetCustom(self, value, sender=None):
        self.change(sender, 'custom', '1' if value else '0')


if __name__ == '__main__':
    DBusGMainLoop(set_as_default=True)
    main_loop = GLib.MainLoop()
    switches = Switches(dbus.SystemBus(), main_loop)
    main_loop.run()
