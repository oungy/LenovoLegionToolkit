"""D-Bus activated privileged helper for fixed switches on the Y7000P IRX9."""
from pathlib import Path

import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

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


class Switches(dbus.service.Object):
    def __init__(self, bus, loop):
        self.bus = bus
        self.loop = loop
        self.timer = None
        super().__init__(dbus.service.BusName(BUS, bus=bus, do_not_queue=True), PATH)
        self.expire()

    def expire(self):
        if self.timer:
            GLib.source_remove(self.timer)
        self.timer = GLib.timeout_add_seconds(45, self.loop.quit)

    def change(self, sender, operation, value):
        authority = self.bus.get_object('org.freedesktop.PolicyKit1',
                                        '/org/freedesktop/PolicyKit1/Authority')
        subject = ('system-bus-name', {'name': dbus.String(sender, variant_level=1)})
        ok, _, _ = authority.CheckAuthorization(
            subject, 'org.legionlinux.toolkit.' + operation, dbus.Dictionary({}, signature='ss'),
            dbus.UInt32(1), '', dbus_interface='org.freedesktop.PolicyKit1.Authority', timeout=65)
        if not ok:
            raise dbus.exceptions.DBusException('未授权', name=BUS + '.Denied')
        self.expire()
        try:
            write_value(Path('/sys'), operation, value)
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
