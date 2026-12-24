/* SPDX-License-Identifier: GPL-2.0-or-later */
/* Legion 83DG, NMCN28WW. No kernel dependencies so tests exercise these
 * exact bounds and the wire representation without issuing a WMI call. */
#ifndef LLT_PROTOCOL_H
#define LLT_PROTOCOL_H

#define LLT_CPU_TEMP  0x0104ff00
#define LLT_CROSS     0x0106ff00
#define LLT_TAU       0x0107ff00
#define LLT_BOOST     0x0201ff00
#define LLT_TGP       0x0202ff00
#define LLT_GPU_TEMP  0x0203ff00
#define LLT_TPP       0x0204ff00
#define LLT_FULL      0x04020000
#define LLT_FAN1      0x04030001
#define LLT_FAN2      0x04030002

static inline int llt_allowed(unsigned int id, unsigned int n)
{
	switch (id) {
	case LLT_CPU_TEMP:
		return n >= 85 && n <= 97;
	case LLT_CROSS:
		return n >= 30 && n <= 75;
	case LLT_TAU:
		/* Intersection of the list in WQB2 and the WQB1 range. */
		return n == 20 || n == 24 || n == 28 || n == 32 ||
		       n == 40 || n == 48 || n == 56;
	case LLT_BOOST:
		return n >= 10 && n <= 25 && n % 5 == 0;
	case LLT_TGP:
		return n == 55 || n == 60 || n == 80 || n == 90 || n == 115;
	case LLT_GPU_TEMP:
		return n >= 75 && n <= 87;
	case LLT_TPP:
		return n >= 10 && n <= 100;
	case LLT_FULL:
		return n <= 1;
	default:
		return 0;
	}
}

/* Level 1 is zero RPM. Never extend it past the first point or let
 * high-temperature points fall below the 8/8/8 initial firmware tail. */
static inline int llt_curve_ok(const unsigned int *v)
{
	static const unsigned char minimum[] = { 1, 2, 2, 3, 4, 5, 6, 8, 8, 8 };
	int i;

	for (i = 0; i < 10; i++)
		if (v[i] < minimum[i] || v[i] > 10 || (i && v[i] < v[i - 1]))
			return 0;
	return 1;
}

static inline int llt_encode(const unsigned int *v, unsigned char *out)
{
	int i;

	if (!llt_curve_ok(v))
		return 0;
	/* SFAN uses the first byte to choose the temperature and RPM tables.
	 * 0xff selects custom. FSID is zero (both fans). */
	for (i = 0; i < 64; i++)
		out[i] = 0;
	out[0] = 0xff;
	out[2] = 10;
	for (i = 0; i < 10; i++)
		out[6 + 2 * i] = v[i];
	return 1;
}

static inline int llt_decode(const unsigned char *in, unsigned int size,
			     unsigned int *out)
{
	int i;

	/* GFAN returns two copies of the same ten little-endian u32s. */
	if (size != 88 || in[0] != 10 || in[1] || in[2] || in[3])
		return 0;
	for (i = 0; i < 44; i++)
		if (in[i] != in[i + 44] || (i % 4 && in[i]))
			return 0;
	for (i = 0; i < 10; i++)
		out[i] = in[4 + 4 * i];
	return llt_curve_ok(out);
}
#endif
