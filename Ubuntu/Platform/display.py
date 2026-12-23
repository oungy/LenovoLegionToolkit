"""GNOME Mutter client. Run inside the graphical session, never as root."""
import json
import sys
from gi.repository import Gio, GLib

BUS = "org.gnome.Mutter.DisplayConfig"
PATH = "/org/gnome/Mutter/DisplayConfig"


def current(monitor):
    mode = next((m for m in monitor[1] if m[-1].get("is-current")), None)
    if not mode:
        raise ValueError("显示器未启用")
    return mode


def internal(state):
    active = [m for m in state[1] if m[-1].get("is-builtin")
              and any(m[0] in group[5] for group in state[2])]
    if len(active) != 1:
        raise ValueError("找不到已启用的内屏")
    return active[0]


def rates(monitor):
    old = current(monitor)
    return {str(round(m[3])): m[0] for m in monitor[1]
            if m[1:3] == old[1:3]
            and m[-1].get("refresh-rate-mode") == old[-1].get("refresh-rate-mode")
            and round(m[3]) in (60, 165)}


def describe(state):
    panel = internal(state)
    old = current(panel)
    mirrored = any(len(g[5]) > 1 and panel[0] in g[5] for g in state[2])
    return dict(rate=str(round(old[3])), rates=[] if mirrored else sorted(rates(panel), key=int),
                width=old[1], height=old[2], vrr=old[-1].get("refresh-rate-mode") == "variable",
                connector=panel[0][0])


def plan(state, target, method):
    """Keep layout, exact floating point scale, VRR family, and other outputs intact."""
    serial, monitors, logical, props = state
    panel = internal(state)
    if target not in describe(state)["rates"] or method not in (0, 1):
        raise ValueError("当前分辨率或镜像布局不支持此刷新率")
    layout = []
    for x, y, scale, transform, primary, specs, _ in logical:
        outputs = []
        for spec in specs:
            monitor = next(m for m in monitors if m[0] == spec)
            mode = rates(panel)[target] if monitor == panel else current(monitor)[0]
            attrs = {key: GLib.Variant('u', monitor[-1][key])
                     for key in ('color-mode', 'rgb-range') if key in monitor[-1]}
            if monitor[-1].get('is-underscanning'):
                attrs['underscanning'] = GLib.Variant('b', True)
            outputs.append((spec[0], mode, attrs))
        layout.append((x, y, scale, transform, primary, outputs))
    options = {}
    if props.get('supports-changing-layout-mode'):
        options['layout-mode'] = GLib.Variant('u', props['layout-mode'])
    leases = [m[0] for m in monitors if m[-1].get('is-for-lease')]
    if leases:
        options['monitors-for-lease'] = GLib.Variant('a(ssss)', leases)
    return GLib.Variant('(uua(iiduba(ssa{sv}))a{sv})', (serial, method, layout, options))


def run(action, target=None):
    bus = Gio.bus_get_sync(Gio.BusType.SESSION, None)

    def call(name, params=None):
        return bus.call_sync(BUS, PATH, BUS, name, params, None,
                             Gio.DBusCallFlags.NO_AUTO_START, 4000, None).unpack()

    def light(panel):
        serial, items = bus.call_sync(
            BUS, PATH, 'org.freedesktop.DBus.Properties', 'Get',
            GLib.Variant('(ss)', (BUS, 'Backlight')), None,
            Gio.DBusCallFlags.NONE, 2000, None).unpack()[0]
        item = next((i for i in items if i['connector'] == panel and i.get('active')), None)
        return serial, item

    state = call('GetCurrentState')
    panel = internal(state)[0][0]
    if action in ('verify', 'set'):
        call('ApplyMonitorsConfig', plan(state, target, 0))
        if action == 'set':
            call('ApplyMonitorsConfig', plan(state, target, 1))
            state = call('GetCurrentState')
    elif action == 'brightness':
        serial, item = light(panel)
        if not item or not item['min'] <= int(target) <= item['max']:
            raise ValueError('无效的亮度')
        call('SetBacklight', GLib.Variant('(usi)', (serial, panel, int(target))))
    elif action != 'get':
        raise ValueError('不支持的显示操作')
    result = describe(state)
    try:
        _, item = light(panel)
        if item:
            result.update(brightness=item['value'], minimum=item['min'], maximum=item['max'])
    except GLib.Error:
        pass
    print(json.dumps(result))


if __name__ == '__main__':
    try:
        run(*sys.argv[1:])
    except (GLib.Error, ValueError, StopIteration, KeyError, TypeError) as error:
        sys.exit(str(error) or '显示器布局已变化，请重试')
