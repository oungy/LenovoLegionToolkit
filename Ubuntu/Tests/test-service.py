"""Run through a private bus. Replace the physical write function with a recorder."""
import json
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
sys.path.insert(0, str(Path(__file__).resolve().parent))
from test_cpu import fixture
from test_tuning import bridge_fixture, VirtualHardware, BASE, TARGET

AUTH = 'org.freedesktop.PolicyKit1'
A_PATH = '/org/freedesktop/PolicyKit1/Authority'


class Policy(dbus.service.Object):
    @dbus.service.method(AUTH + '.Authority', in_signature='(sa{sv})sa{ss}us',
                         out_signature='(bba{ss})')
    def CheckAuthorization(self, subject, action, details, flags, cancellation):
        assert subject[0] == "system-bus-name" and subject[1]["name"].startswith(':')
        assert flags == (0 if action.endswith(".monitor") else 1) and not details
        if self.deny.exists():
            return False, False, {}
        allowed = ('monitor', 'cpu', 'backup', 'charge', 'usb', 'custom', 'limits', 'cooling', 'clock')
        return (action in {'org.legionlinux.toolkit.' + op for op in allowed}, False, {})


def server(kind, log):
    DBusGMainLoop(set_as_default=True)
    bus = dbus.SessionBus()
    loop = GLib.MainLoop()
    if kind == 'mock-policy':
        instance = Policy(dbus.service.BusName(AUTH, bus=bus), A_PATH)
        instance.deny = Path(log).with_name('deny')
    else:
        original_write = service.write_value
        def record(root, name, value):
            with open(log, 'a') as stream:
                print(name, value, file=stream)
            if kind == 'ui-helper' and name == 'custom':
                original_write(Path(log).parent / 'sys', name, value)
        service.write_value = record
        root = Path(log).parent
        service.TRIAL_MS = 900 if kind != 'ui-helper' else 15000
        instance = service.Switches(bus, loop, service.CpuPower(root / 'sys', root / 'state'))
        instance.tuning.hardware = VirtualHardware(root / 'sys')
    assert instance
    loop.run()


def test():
    bus = dbus.SessionBus()
    with tempfile.TemporaryDirectory() as tmp:
        log = Path(tmp) / "writes"
        children = []
        root = Path(tmp) / 'sys'
        fixture(root)
        bridge = bridge_fixture(root)
        def observed():
            return tuple(int(f.read_text()) for f in sorted(root.rglob('current_value')))
        try:
            for kind in ['mock-policy', 'helper']:
                children.append(subprocess.Popen([sys.executable, '-IB', __file__, kind, log]))
            for _ in range(100):
                if bus.name_has_owner(AUTH) and bus.name_has_owner(service.BUS):
                    break
                time.sleep(0.04)
            assert bus.name_has_owner(service.BUS)
            ctrl = dbus.Interface(bus.get_object(service.BUS, service.PATH), service.BUS)
            assert ctrl.GetPackageWatts() == -1.0  # no RAPL in the disposable fixture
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
            deny = log.with_name('deny')
            deny.touch()
            for blocked in (ctrl.GetPackageWatts, lambda: ctrl.GetTuning('clock'),
                            lambda: ctrl.BeginTuneTrial('edit', 'gpu_tgp', [60], [80]),
                            lambda: ctrl.BeginTuneTrial('edit', 'fan_curve', BASE, TARGET),
                            lambda: ctrl.BeginTuneTrial('edit', 'core_offset', [0], [-10]), lambda: ctrl.SaveCpuBackup(60, 85),
                            lambda: ctrl.BeginCpuTrial('edit', 60, 85, 59, 84)):
                try:
                    blocked()
                    raise AssertionError('unauthorized CPU operation')
                except dbus.DBusException as e:
                    assert e.get_dbus_name().endswith('.Denied')
            assert observed() == (60, 85) and json.loads(ctrl.GetCpuBackups()) == {}
            deny.unlink()
            print('PASS: CPU backup and adjustment both denied without authorization')
            ctrl.SaveCpuBackup(60, 85)
            assert observed() == (60, 85)
            assert ctrl.BeginCpuTrial('edit', 60, 85, 59, 84)
            assert observed() == (59, 84)
            stranger = dbus.SessionBus(private=True)
            other = dbus.Interface(stranger.get_object(service.BUS, service.PATH), service.BUS)
            try:
                other.FinishCpuTrial(True)
                raise AssertionError('confirmed from a different connection')
            except dbus.DBusException as e:
                assert e.get_dbus_name().endswith('.Denied')
            ctrl.FinishCpuTrial(True)
            assert observed() == (59, 84)
            ctrl.BeginCpuTrial('previous', 59, 84, 60, 85)
            ctrl.FinishCpuTrial(True)
            assert observed() == (60, 85)
            other.BeginCpuTrial('edit', 60, 85, 58, 84)
            stranger.close()
            time.sleep(.4)
            assert observed() == (60, 85)
            ctrl.BeginCpuTrial('edit', 60, 85, 58, 83)
            time.sleep(1.2)
            assert observed() == (60, 85)
            assert 'pending' not in ctrl.GetCpuBackups()
            client = Path(service.__file__).with_name('cpu_client.py')
            def run(*args, reply=''):
                return subprocess.run([sys.executable, '-IB', client, *args],
                    env=dict(os.environ, DBUS_SYSTEM_BUS_ADDRESS=os.environ['DBUS_SESSION_BUS_ADDRESS']),
                    input=reply, text=True, capture_output=True, timeout=6, check=True).stdout
            run('backup', '60', '85')
            assert json.loads(run('list'))['manual']['pl1'] == 60
            assert json.loads(run('records')) == {'cpu': json.loads(run('list')), 'interrupted': None}
            assert run('edit', '60', '85', '59', '84') == 'trial\nreverted\n'
            assert observed() == (60, 85)
            assert run('edit', '60', '85', '59', '84', reply='keep\n') == 'trial\nkept\n'
            assert observed() == (59, 84)
            assert run('manual', '59', '84', '60', '85', reply='keep\n') == 'trial\nkept\n'
            assert observed() == (60, 85)
            print('PASS: CPU client end-to-end on isolated bus with disposable attributes')
            def tgp():
                return int((bridge / 'gpu_tgp').read_text().split()[0])
            assert json.loads(run('tuning', 'gpu'))['items']['gpu_tgp']['current'] == [60]
            assert run('tune', 'edit', 'gpu_tgp', '60', '80') == 'trial\nreverted\n'
            assert tgp() == 60
            assert run('tune', 'edit', 'core_offset', '0', '-25', reply='keep\n') == 'trial\nkept\n'
            assert json.loads(run('tuning', 'clock'))['items']['core_offset']['current'] == [-25]
            assert run('tune', 'edit', 'fan_curve', ','.join(map(str, BASE)),
                       ','.join(map(str, TARGET))) == 'trial\nreverted\n'
            assert (bridge / 'fan_curve').read_text().strip() == '1 2 3 4 5 6 7 8 8 8'
            assert ctrl.BeginTuneTrial('edit', 'gpu_tgp', [60], [80])
            assert tgp() == 80
            assert json.loads(run('records'))['interrupted'] == 'gpu_tgp'
            stranger = dbus.SessionBus(private=True)
            other = dbus.Interface(stranger.get_object(service.BUS, service.PATH), service.BUS)
            for invalid in [lambda: other.FinishTuneTrial(True), lambda: ctrl.FinishCpuTrial(True),
                            lambda: ctrl.BeginCpuTrial('edit', 60, 85, 59, 84),
                            lambda: ctrl.SetCustom(False)]:
                try:
                    invalid()
                    raise AssertionError('foreign, wrong-kind or conflicting operation')
                except dbus.DBusException as exc:
                    assert exc.get_dbus_name().endswith(('.Busy', '.Denied'))
            time.sleep(1.35)
            assert tgp() == 60
            assert other.BeginTuneTrial('edit', 'gpu_tgp', [60], [80])
            stranger.close()
            time.sleep(.5)
            assert tgp() == 60
            assert not json.loads(ctrl.GetTuning('status'))['pending']
            print('PASS: GPU/clock/fan private trials, authorization, timeout and disconnect')
            print('PASS: protected CPU backup, trial owner, confirm, restore, disconnect and timeout')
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
