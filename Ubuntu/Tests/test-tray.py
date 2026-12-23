"""Opt-in GNOME tray integration test. Only click Quit on our own child process."""
import os
from pathlib import Path
import subprocess
import sys
import tempfile
import time

import dbus


def check(executable):
    bus = dbus.SessionBus()
    if not bus.name_has_owner('org.kde.StatusNotifierWatcher'):
        raise SystemExit('This test needs a desktop with an active tray.')
    with tempfile.TemporaryDirectory() as folder:
        env = dict(os.environ, XDG_CONFIG_HOME=folder + '/config', XDG_CACHE_HOME=folder + '/cache',
                   XDG_DATA_HOME=folder + '/data')
        presets = Path(folder) / 'config/legion-toolkit/cpu-presets.json'
        presets.parent.mkdir(parents=True)
        presets.write_text('[{"Name":"Daily","Limits":{"Pl1":60,"Pl2":85}}]')
        with subprocess.Popen([executable, '--minimized'], env=env,
                              stderr=subprocess.PIPE, text=True) as app:
            try:
                name = f'org.kde.StatusNotifierItem-{app.pid}-0'
                for _ in range(100):
                    if app.poll() is not None:
                        raise RuntimeError('Test process exited early. Close the running app first.')
                    if bus.name_has_owner(name):
                        break
                    time.sleep(.05)
                owner = bus.get_name_owner(name)
                daemon = dbus.Interface(bus.get_object('org.freedesktop.DBus', '/org/freedesktop/DBus'),
                                        'org.freedesktop.DBus')
                assert daemon.GetConnectionUnixProcessID(owner) == app.pid
                item = bus.get_object(owner, '/StatusNotifierItem', introspect=False)
                path = item.Get('org.kde.StatusNotifierItem', 'Menu', dbus_interface=dbus.PROPERTIES_IFACE)
                menu = dbus.Interface(bus.get_object(owner, path, introspect=False), 'com.canonical.dbusmenu')
                _, layout = menu.GetLayout(dbus.Int32(0), dbus.Int32(-1), dbus.Array([], signature='s'))
                quit_id = next(row[0] for row in layout[2] if row[1].get('label') == '退出')
                submenu = next((row for row in layout[2] if row[1].get('label') == '自定义预设'), None)
                assert submenu, 'missing quick preset menu'
                assert any('Daily' in row[1].get('label', '') and '60 W' in row[1].get('label', '')
                           for row in submenu[2]), 'missing preset or limits'
                time.sleep(.75)  # Allow input method and other desktop subscriptions to connect.
                libraries = Path(f'/proc/{app.pid}/maps').read_text()
                assert 'libnvidia-ml.so' not in libraries, 'tray started NVML'
                assert 'libGLX_nvidia.so' not in libraries, 'tray created an NVIDIA GLX context'
                menu.Event(quit_id, 'clicked', dbus.Int32(0, variant_level=1), dbus.UInt32(0),
                           ignore_reply=True)
                _, errors = app.communicate(timeout=6)
                # A late D-Bus exception can reach stderr even with a zero exit status.
                assert app.returncode == 0 and 'Unhandled exception' not in errors, errors
            finally:
                if app.poll() is None:
                    app.kill()


if __name__ == '__main__':
    executable = str(Path(sys.argv[1]).resolve()) if len(sys.argv) > 1 else 'legion-toolkit'
    check(executable)
    print('PASS: GNOME tray shutdown without a late D-Bus exception')
