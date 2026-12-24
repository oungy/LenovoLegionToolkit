"""Keep one non-privileged system bus connection open until the GUI decides."""
import json
import select
import sys

import dbus

BUS = 'org.legionlinux.Toolkit'


def main(args):
    bus = dbus.SystemBus()
    ctrl = dbus.Interface(bus.get_object(BUS, '/org/legionlinux/Toolkit', introspect=False), BUS)
    if args == ['list']:
        print(ctrl.GetCpuBackups(timeout=6))
        return
    if args == ['records']:
        cpu = json.loads(ctrl.GetCpuBackups(timeout=6))
        pending = {} if 'pending' in cpu else json.loads(ctrl.GetTuning('status', timeout=6))['pending']
        print(json.dumps(dict(cpu=cpu, interrupted=next(iter(pending), None))))
        return
    if len(args) == 2 and args[0] == 'tuning':
        print(ctrl.GetTuning(args[1], timeout=6))
        return
    if len(args) == 3 and args[0] == 'backup':
        ctrl.SaveCpuBackup(*(dbus.UInt32(x) for x in args[1:]), timeout=75)
        return
    if len(args) == 5 and args[0] == 'tune':
        def numbers(arg):
            return dbus.Array([dbus.Int32(x) for x in arg.split(',')], signature='i')
        trial = ctrl.BeginTuneTrial(args[1], args[2], numbers(args[3]), numbers(args[4]), timeout=75)
        finish = ctrl.FinishTuneTrial
    elif len(args) == 5 and args[0] in ('edit', 'manual', 'previous', 'pending'):
        trial = ctrl.BeginCpuTrial(args[0], *(dbus.UInt32(x) for x in args[1:]), timeout=75)
        finish = ctrl.FinishCpuTrial
    else:
        raise ValueError('未知的参数操作')
    if trial:
        print('trial', flush=True)
        ready = select.select([sys.stdin], [], [], 30)[0]
        keep = bool(ready) and sys.stdin.readline() == 'keep\n'
        finish(dbus.Boolean(keep), timeout=8)
        print('kept' if keep else 'reverted')
    else:
        print('recovered')


if __name__ == '__main__':
    try:
        main(sys.argv[1:])
    except dbus.DBusException as error:
        print(error.get_dbus_message(), file=sys.stderr)
        sys.exit(1)
