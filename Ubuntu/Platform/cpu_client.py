"""Keep one non-privileged system bus connection open until the GUI decides."""
import select
import sys

import dbus

BUS = 'org.legionlinux.Toolkit'


def main(args):
    bus = dbus.SystemBus()
    ctrl = dbus.Interface(bus.get_object(BUS, '/org/legionlinux/Toolkit', introspect=False), BUS)
    if args == ['list']:
        print(ctrl.GetCpuBackups(timeout=6))
    elif len(args) == 3 and args[0] == 'backup':
        ctrl.SaveCpuBackup(*(dbus.UInt32(x) for x in args[1:]), timeout=75)
    elif len(args) == 5 and args[0] in ('edit', 'manual', 'previous', 'pending'):
        trial = ctrl.BeginCpuTrial(args[0], *(dbus.UInt32(x) for x in args[1:]), timeout=75)
        if trial:
            print('trial', flush=True)
            ready = select.select([sys.stdin], [], [], 30)[0]
            keep = bool(ready) and sys.stdin.readline() == 'keep\n'
            ctrl.FinishCpuTrial(dbus.Boolean(keep), timeout=8)
            print('kept' if keep else 'reverted')
        else:
            print('recovered')
    else:
        raise ValueError('未知的功耗操作')


if __name__ == '__main__':
    try:
        main(sys.argv[1:])
    except dbus.DBusException as error:
        print(error.get_dbus_message(), file=sys.stderr)
        sys.exit(1)
