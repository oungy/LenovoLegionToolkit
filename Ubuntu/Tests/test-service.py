"""Run through a private bus. Replace the physical write function with a recorder."""
import os
import subprocess
import sys
import tempfile
import time
from pathlib import Path

import dbus
import dbus.service
from dbus.mainloop.glib import DBusGMainLoop
from gi.repository import GLib

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Platform'))
import service

AUTH = 'org.freedesktop.PolicyKit1'
A_PATH = '/org/freedesktop/PolicyKit1/Authority'


class Policy(dbus.service.Object):
    @dbus.service.method(AUTH + '.Authority', in_signature='(sa{sv})sa{ss}us',
                         out_signature='(bba{ss})')
    def CheckAuthorization(self, subject, action, details, flags, cancellation):
        assert subject[0] == "system-bus-name" and subject[1]["name"].startswith(':')
        assert flags == 1 and not details
        return (action in ('org.legionlinux.toolkit.charge', 'org.legionlinux.toolkit.usb', 'org.legionlinux.toolkit.custom'), False, {})


def server(kind, log):
    DBusGMainLoop(set_as_default=True)
    bus = dbus.SessionBus()
    loop = GLib.MainLoop()
    if kind == 'mock-policy':
        instance = Policy(dbus.service.BusName(AUTH, bus=bus), A_PATH)
    else:
        def record(root, name, value):
            with open(log, 'a') as stream:
                print(name, value, file=stream)
        service.write_value = record
        instance = service.Switches(bus, loop)
    assert instance
    loop.run()


def test():
    bus = dbus.SessionBus()
    with tempfile.TemporaryDirectory() as tmp:
        log = Path(tmp) / "writes"
        children = []
        try:
            for kind in ['mock-policy', 'helper']:
                children.append(subprocess.Popen([sys.executable, '-IB', __file__, kind, log]))
            for _ in range(100):
                if bus.name_has_owner(AUTH) and bus.name_has_owner(service.BUS):
                    break
                time.sleep(0.04)
            assert bus.name_has_owner(service.BUS)
            ctrl = dbus.Interface(bus.get_object(service.BUS, service.PATH), service.BUS)
            ctrl.SetCharge('Long_Life')
            ctrl.SetUsb(True)
            ctrl.SetCustom(True)
            ctrl.SetCustom(False)
            try:
                ctrl.SetFnLock(False)
                raise AssertionError("unauthorized change")
            except dbus.DBusException as e:
                assert e.get_dbus_name().endswith(".Denied")
            assert log.read_text().splitlines() == ["charge Long_Life", "usb 1", "custom 1", "custom 0"]
            print("PASS: private D-Bus helper and policy check, four authorized, one denied")
        finally:
            for child in children:
                child.terminate()
                child.wait()


if __name__ == '__main__':
    if len(sys.argv) == 1:
        config = Path(__file__).with_name("private-bus.conf")
        os.execvp('dbus-run-session', ['dbus-run-session', f'--config-file={config}', '--',
                                       sys.executable, '-IB', __file__, 'test'])
    elif sys.argv[1] == 'test':
        test()
    else:
        server(*sys.argv[1:])
