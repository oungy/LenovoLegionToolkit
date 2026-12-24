// SPDX-License-Identifier: GPL-2.0-or-later
/*
 * Small, optional supplement to Ubuntu's Lenovo WMI drivers.
 * Bind only the fan method device. Never claim GameZone, Other Mode, or
 * CapData, install ACPI handlers, use direct EC I/O, or change a profile.
 * Layouts verified against the 83DG NMCN28WW GZFD methods in SSDT4.
 */
#include <linux/acpi.h>
#include <linux/capability.h>
#include <linux/dmi.h>
#include <linux/module.h>
#include <linux/mutex.h>
#include <linux/power_supply.h>
#include <linux/unaligned.h>
#include <linux/wmi.h>
#include "protocol.h"

#define FAN_METHOD "92549549-4BDE-4F06-AC04-CE8BF898DBAA"
#define FAN_DATA   "87FB2A6D-D802-48E7-9208-4576C5F5C8D8"
#define CAP_DATA   "7A8F5407-CB67-4D6E-B547-39B3BE018154"
#define OTHER      "DC2A8805-3A8C-41BA-A6F7-092E0089CD3B"
#define GAMEZONE   "887B54E3-DDDC-4B2C-8B88-68A26A8835D0"

static DEFINE_MUTEX(llt_lock);

struct llt_field {
	struct device_attribute attr;
	u32 id;
	u8 index;
};

static int read_block(const char *guid, u8 index, void *dest, size_t size)
{
	struct acpi_buffer out = { ACPI_ALLOCATE_BUFFER, NULL };
	union acpi_object *obj;
	int ret = -EIO;
	acpi_status status;

	status = wmi_query_block(guid, index, &out);
	obj = out.pointer;
	if (ACPI_SUCCESS(status) && obj && obj->type == ACPI_TYPE_BUFFER &&
	    obj->buffer.length == size) {
		memcpy(dest, obj->buffer.pointer, size);
		ret = 0;
	}
	kfree(obj);
	return ret;
}

static int query(const char *guid, u32 method, u32 id, u32 *value)
{
	__le32 args[] = { cpu_to_le32(id), 0 };
	struct acpi_buffer in = { sizeof(args), args };
	struct acpi_buffer out = { ACPI_ALLOCATE_BUFFER, NULL };
	union acpi_object *obj;
	int ret = -EIO;
	acpi_status status;

	status = wmi_evaluate_method(guid, 0, method, &in, &out);
	obj = out.pointer;
	if (ACPI_SUCCESS(status) && obj && obj->type == ACPI_TYPE_INTEGER &&
	    obj->integer.value <= U32_MAX) {
		*value = obj->integer.value;
		ret = 0;
	}
	kfree(obj);
	return ret;
}

static int check_mode(void)
{
	u32 mode;

	/* GetThermalMode reads live GZ44, including Fn+Q changes. */
	if (power_supply_is_system_supplied() <= 0 ||
	    query(GAMEZONE, 0x37, 0, &mode) || mode != 0xff)
		return -EBUSY;
	return 0;
}

struct llt_range {
	__le32 id, flags, def, step, low, high;
};

static int get_range(const struct llt_field *field, struct llt_range *range)
{
	if (field->id == LLT_FULL) {
		*range = (struct llt_range){ .step = cpu_to_le32(1), .high = cpu_to_le32(1) };
		return 0;
	}

	if (read_block(CAP_DATA, field->index, range, sizeof(*range)) ||
	    le32_to_cpu(range->id) != field->id || (le32_to_cpu(range->flags) & 7) != 7)
		return -EOPNOTSUPP;
	return 0;
}

static ssize_t field_show(struct device *dev, struct device_attribute *attr, char *buf)
{
	struct llt_field *field = container_of(attr, struct llt_field, attr);
	struct llt_range range;
	u32 value;

	guard(mutex)(&llt_lock);
	if (field->id == LLT_FAN1 || field->id == LLT_FAN2) {
		if (query(OTHER, 17, field->id, &value) || value > 10000)
			return -EIO;
		return sysfs_emit(buf, "%u\n", value);
	}
	if (get_range(field, &range) || query(OTHER, 17, field->id, &value))
		return -EIO;
	return sysfs_emit(buf, "%u %u %u %u %u\n", value, le32_to_cpu(range.def),
			  le32_to_cpu(range.low), le32_to_cpu(range.high), le32_to_cpu(range.step));
}

static ssize_t field_store(struct device *dev, struct device_attribute *attr,
			   const char *buf, size_t count)
{
	struct llt_field *field = container_of(attr, struct llt_field, attr);
	struct llt_range range;
	__le32 args[2];
	struct acpi_buffer in = { sizeof(args), args };
	u32 value, low, step;

	if (!capable(CAP_SYS_ADMIN))
		return -EPERM;
	if (kstrtou32(buf, 10, &value) || !llt_allowed(field->id, value))
		return -EINVAL;

	guard(mutex)(&llt_lock);
	if (get_range(field, &range))
		return -EOPNOTSUPP;
	low = le32_to_cpu(range.low);
	step = le32_to_cpu(range.step);
	if (value < low || value > le32_to_cpu(range.high) || (step && (value - low) % step))
		return -ERANGE;

	args[0] = cpu_to_le32(field->id);
	args[1] = cpu_to_le32(value);
	if (check_mode())
		return -EBUSY;
	/* Several setters have no return value. The service verifies via GET. */
	if (ACPI_FAILURE(wmi_evaluate_method(OTHER, 0, 18, &in, NULL)))
		return -EIO;
	return count;
}

static ssize_t fan_curve_show(struct device *dev, struct device_attribute *attr, char *buf)
{
	u8 request[] = { 1, 1 };
	struct acpi_buffer in = { sizeof(request), request };
	struct acpi_buffer out = { ACPI_ALLOCATE_BUFFER, NULL };
	union acpi_object *obj;
	acpi_status status;
	unsigned int levels[10];
	int len = 0, i;

	guard(mutex)(&llt_lock);
	if (check_mode())
		return -EBUSY;
	status = wmidev_evaluate_method(to_wmi_device(dev), 0, 5, &in, &out);
	obj = out.pointer;
	if (ACPI_FAILURE(status) || !obj || obj->type != ACPI_TYPE_BUFFER ||
	    !llt_decode(obj->buffer.pointer, obj->buffer.length, levels)) {
		kfree(obj);
		return -EIO;
	}
	kfree(obj);
	for (i = 0; i < 10; ++i)
		len += sysfs_emit_at(buf, len, "%u%c", levels[i], i == 9 ? '\n' : ' ');
	return len;
}

static ssize_t fan_curve_store(struct device *dev, struct device_attribute *attr,
			       const char *buf, size_t count)
{
	u8 payload[64];
	struct acpi_buffer in = { sizeof(payload), payload };
	unsigned int levels[10];
	char input[40], *next = input, *tok;
	u32 full;
	int i;

	if (!capable(CAP_SYS_ADMIN))
		return -EPERM;
	if (!count || count >= sizeof(input) || memchr(buf, 0, count))
		return -EINVAL;
	memcpy(input, buf, count);
	input[count] = 0;
	for (i = 0; i < 10; ++i) {
		tok = strsep(&next, " ");
		if (!tok || kstrtouint(tok, 10, &levels[i]))
			return -EINVAL;
	}
	if (next || !llt_encode(levels, payload))
		return -EINVAL;

	guard(mutex)(&llt_lock);
	if (query(OTHER, 17, LLT_FULL, &full) || full || check_mode())
		return -EBUSY;
	if (ACPI_FAILURE(wmidev_evaluate_method(to_wmi_device(dev), 0, 6, &in, NULL)))
		return -EIO;
	return count;
}

#define FIELD_RW(name, key, row) \
	static struct llt_field name = { __ATTR(name, 0600, field_show, field_store), key, row }
#define FIELD_RO(name, key) \
	static struct llt_field name = { __ATTR(name, 0444, field_show, NULL), key, 0 }

FIELD_RO(fan1_input, LLT_FAN1);
FIELD_RO(fan2_input, LLT_FAN2);
FIELD_RW(fan_full, LLT_FULL, 0);
FIELD_RW(cpu_temp, LLT_CPU_TEMP, 13);
FIELD_RW(cpu_cross, LLT_CROSS, 18);
FIELD_RW(cpu_tau, LLT_TAU, 23);
FIELD_RW(gpu_boost, LLT_BOOST, 28);
FIELD_RW(gpu_tgp, LLT_TGP, 33);
FIELD_RW(gpu_temp, LLT_GPU_TEMP, 38);
FIELD_RW(gpu_tpp, LLT_TPP, 43);
static DEVICE_ATTR_ADMIN_RW(fan_curve);

static struct attribute *llt_attrs[] = {
	&fan1_input.attr.attr, &fan2_input.attr.attr, &fan_full.attr.attr,
	&dev_attr_fan_curve.attr, &cpu_temp.attr.attr, &cpu_cross.attr.attr,
	&cpu_tau.attr.attr, &gpu_tgp.attr.attr, &gpu_boost.attr.attr,
	&gpu_temp.attr.attr, &gpu_tpp.attr.attr, NULL
};

static const struct attribute_group llt_group = { .name = "llt", .attrs = llt_attrs };

static int llt_probe(struct wmi_device *wdev, const void *context)
{
	static const u16 rpm[] = { 0, 1600, 1800, 2200, 2400, 3000, 3300, 3600, 4500, 5600 };
	u8 row[72];
	int fan, i;

	if (!dmi_match(DMI_SYS_VENDOR, "LENOVO") || !dmi_match(DMI_PRODUCT_NAME, "83DG") ||
	    !dmi_match(DMI_BIOS_VERSION, "NMCN28WW") || !wmi_has_guid(OTHER) ||
	    !wmi_has_guid(GAMEZONE) || wmi_instance_count(CAP_DATA) != 70 ||
	    wmi_instance_count(FAN_DATA) != 15)
		return -ENODEV;

	/* WQA7: require both custom rows and their actual RPM ladders. */
	for (fan = 1; fan <= 2; fan++) {
		if (read_block(FAN_DATA, 8 + fan, row, sizeof(row)) ||
		    get_unaligned_le16(row) != 0xff || get_unaligned_le16(row + 2) != fan ||
		    get_unaligned_le32(row + 4) != 10 || get_unaligned_le32(row + 28) != fan + 3)
			return -ENODEV;
		for (i = 0; i < ARRAY_SIZE(rpm); i++)
			if (get_unaligned_le16(row + 8 + 2 * i) != rpm[i])
				return -ENODEV;
	}
	return devm_device_add_group(&wdev->dev, &llt_group);
}

static const struct wmi_device_id ids[] = {
	{ .guid_string = FAN_METHOD },
	{}
};
MODULE_DEVICE_TABLE(wmi, ids);

static struct wmi_driver llt_driver = {
	.driver = { .name = "legion_83dg" },
	.id_table = ids,
	.probe = llt_probe,
};
module_wmi_driver(llt_driver);

MODULE_LICENSE("GPL");
MODULE_DESCRIPTION("Legion 83DG NMCN28WW custom power and dual-fan WMI controls");
