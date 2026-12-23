"""An isolated D-Bus peer for the Xvfb UI test. Never calls a real display service."""
import sys
from gi.repository import Gio, GLib

name = 'org.gnome.Mutter.DisplayConfig'
xml = """<node><interface name="org.gnome.Mutter.DisplayConfig">
<method name="GetCurrentState">
 <arg type="u" direction="out"/>
 <arg type="a((ssss)a(siiddada{sv})a{sv})" direction="out"/>
 <arg type="a(iiduba(ssss)a{sv})" direction="out"/>
 <arg type="a{sv}" direction="out"/>
</method>
<method name="SetBacklight"><arg type="u"/><arg type="s"/><arg type="i"/></method>
<method name="ApplyMonitorsConfig"><arg type="u"/><arg type="u"/><arg type="a(iiduba(ssa{sv}))"/><arg type="a{sv}"/></method>
<property name="Backlight" type="(uaa{sv})" access="read"/>
</interface></node>"""
v = GLib.Variant
# Use a different range from the 83DG's real 1..100 panel. Otherwise its
# read-only hardware override can move the test thumb when GNOME dims.
level = 150
rate = '165'
spec = ('eDP-1', 'Test', 'Panel', '0')


def method(bus, sender, path, interface, member, args, invocation):
    global level, rate
    if member == 'GetCurrentState':
        modes = [(hz, 2560, 1600, float(hz), 4/3, [1., 4/3], {'is-current': v('b', hz == rate)})
                 for hz in ['165', '60']]
        monitors = [(spec, modes, {'is-builtin': v('b', True)})]
        logical = [(0, 0, 4/3, 0, True, [spec], {})]
        invocation.return_value(v('(ua((ssss)a(siiddada{sv})a{sv})a(iiduba(ssss)a{sv})a{sv})',
                                  (7, monitors, logical, {})))
        return
    print(member, args.unpack(), flush=True)
    if member == 'SetBacklight':
        level = args.unpack()[2]
    if member == 'ApplyMonitorsConfig' and args.unpack()[1] == 1:
        rate = args.unpack()[2][0][5][0][1]
    invocation.return_value(None)


def prop(*args):
    return v('(uaa{sv})', (7, [{'connector': v('s', 'eDP-1'), 'active': v('b', True),
                               'min': v('i', 1), 'max': v('i', 255), 'value': v('i', level)}]))


session = Gio.bus_get_sync(Gio.BusType.SESSION, None)
session.register_object('/org/gnome/Mutter/DisplayConfig',
                        Gio.DBusNodeInfo.new_for_xml(xml).interfaces[0], method, prop, None)
Gio.bus_own_name_on_connection(session, name, Gio.BusNameOwnerFlags.NONE,
                              lambda *_: print('ready', file=sys.stderr, flush=True), None)
GLib.MainLoop().run()
