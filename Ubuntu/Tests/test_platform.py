"""Exercise GNOME layout changes and the privileged write boundary off hardware."""
import sys
import unittest
from pathlib import Path
from tempfile import TemporaryDirectory

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / 'Platform'))
import display
import service


def state(mirrored=False, vrr=False):
    edp = ('eDP-1', 'BOE', 'LCD', '01')
    hdmi = ('HDMI-1', 'DELL', '4K', '02')
    def mode(name, width, height, rate, active=False):
        attrs = {'is-current': active}
        if 'vrr' in name:
            attrs['refresh-rate-mode'] = 'variable'
        return (name, width, height, rate, 1., [1., 4/3], attrs)
    monitors = [
        (edp, [mode('165', 2560, 1600, 165.002, not vrr),
               mode('60-wrong-size', 1920, 1080, 60),
               mode('60', 2560, 1600, 60),
               mode('165+vrr', 2560, 1600, 165.002, vrr),
               mode('60+vrr', 2560, 1600, 60)], {'is-builtin': True, 'color-mode': 0}),
        (hdmi, [mode('4K', 3840, 2160, 60, True)], {'rgb-range': 1})]
    logical = [(0, 0, 4/3, 0, True, [edp], {}), (1920, 0, 2., 1, False, [hdmi], {})]
    if mirrored:
        logical = [(0, 0, 1., 0, True, [edp, hdmi], {})]
    return (17, monitors, logical, {'layout-mode': 1, 'supports-changing-layout-mode': True})


class MonitorTests(unittest.TestCase):
    def test_preserves_external_transform_scale_primary_and_mode(self):
        args = display.plan(state(), '60', 0).unpack()
        self.assertEqual(args[:2], (17, 0))
        self.assertEqual(args[2][0], (0, 0, 4/3, 0, True, [('eDP-1', '60', {'color-mode': 0})]))
        self.assertEqual(args[2][1], (1920, 0, 2., 1, False, [('HDMI-1', '4K', {'rgb-range': 1})]))
        self.assertEqual(args[3], {'layout-mode': 1})

    def test_preserves_vrr(self):
        self.assertEqual(display.plan(state(vrr=True), '60', 1).unpack()[2][0][5][0][1], '60+vrr')

    def test_refuses_mirror_and_unknown_rate(self):
        with self.assertRaises(ValueError):
            display.plan(state(mirrored=True), '60', 1)
        with self.assertRaises(ValueError):
            display.plan(state(), '120', 1)

    def test_describes_current_without_wrong_resolutions(self):
        s = display.describe(state())
        self.assertEqual(s['rate'], '165')
        self.assertEqual(s['rates'], ['60', '165'])
        self.assertEqual(s['width'], 2560)


class ServiceTests(unittest.TestCase):
    def setUp(self):
        folder = TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        self.root = Path(folder.name)
        self.charge = self.root / 'class/power_supply/BAT1/charge_types'
        self.model = self.root / 'class/dmi/id/product_name'
        self.usb = self.root / 'bus/platform/drivers/ideapad_acpi/VPC2004:00/usb_charging'
        for p, value in [(self.charge, 'Fast [Standard] Long_Life'), (self.model, '83DG'), (self.usb, '0')]:
            p.parent.mkdir(parents=True, exist_ok=True)
            p.write_text(value)

    def test_limits_values_and_checks_model(self):
        for name, value in [('charge', '../Fast'), ('fnlock', '2'), ('fan_mode', '4')]:
            with self.assertRaises(ValueError):
                service.write_value(self.root, name, value)
        self.model.write_text('other')
        with self.assertRaises(ValueError):
            service.write_value(self.root, 'charge', 'Long_Life')
        self.assertEqual(self.charge.read_text(), 'Fast [Standard] Long_Life')

    def test_rejects_unadvertised_fast(self):
        self.charge.write_text('[Standard] Long_Life')
        with self.assertRaises(ValueError):
            service.write_value(self.root, 'charge', 'Fast')

    def test_one_charge_mode_and_binary_usb(self):
        service.write_value(self.root, 'charge', 'Long_Life')
        self.assertEqual(self.charge.read_text().strip(), 'Long_Life')
        service.write_value(self.root, 'usb', '1')
        self.assertEqual(self.usb.read_text().strip(), '1')


    def test_custom_requires_ac_and_support_and_only_changes_profile(self):
        device = self.root / 'class/platform-profile/platform-profile-3'
        device.mkdir(parents=True)
        mains = self.root / 'class/power_supply/ACAD'
        mains.mkdir()
        (mains / 'type').write_text('Mains')
        (mains / 'online').write_text('0')
        (device / 'name').write_text('lenovo-wmi-gamezone')
        (device / 'choices').write_text('balanced custom')
        profile = device / 'profile'
        profile.write_text('balanced')
        with self.assertRaises(ValueError):
            service.write_value(self.root, 'custom', '1')
        (mains / 'online').write_text('1')
        (device / 'choices').write_text('balanced')
        with self.assertRaises(ValueError):
            service.write_value(self.root, 'custom', '1')
        (device / 'choices').write_text('balanced custom')
        original = {p: p.read_bytes() for p in self.root.rglob('*') if p.is_file() and p != profile}
        service.write_value(self.root, 'custom', '1')
        self.assertEqual(profile.read_text().strip(), 'custom')
        (mains / 'online').write_text('0')
        service.write_value(self.root, 'custom', '0')
        self.assertEqual(profile.read_text().strip(), 'balanced')
        (mains / 'online').write_text('1')
        self.assertEqual(original, {p: p.read_bytes() for p in self.root.rglob('*') if p.is_file() and p != profile})
        for key, value in [('custom', 'performance'), ('ppt_pl1_spl', '80'), ('ppt_pl2_sppt', '110')]:
            with self.assertRaises(ValueError):
                service.write_value(self.root, key, value)


if __name__ == '__main__':
    unittest.main()
