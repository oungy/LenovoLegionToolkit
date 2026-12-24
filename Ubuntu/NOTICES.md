# Ubuntu port notices

The Ubuntu application includes the upstream IFeature contract, Simplified Chinese
resource strings and icon from Lenovo Legion Toolkit. See the repository LICENSE
(GPLv3) and NOTICE. Full source and build scripts are available in the Ubuntu
directory of https://github.com/oungy/LenovoLegionToolkit.

The self-contained package includes the .NET runtime, SkiaSharp, HarfBuzzSharp
and native components. Their license and third-party notices are copied into
/usr/share/doc/legion-toolkit at packaging time.

The optional module in Ubuntu/Driver is distributed separately as source
under GPL-2.0-or-later. It uses the Linux kernel WMI interfaces. The Ubuntu
application uses the system NVIDIA Management Library (NVML) when present.
No NVIDIA driver, firmware tables or machine signing keys are distributed.

## MIT components

- Avalonia and related modules, Copyright 2013–2026 The AvaloniaUI Project.
- MicroCom.Runtime, Copyright 2021 Nikita Tsukanov.
- Tmds.DBus.Protocol, Copyright Tom Deseyn.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

## Fluent UI System Icons

The Gauge 24 Regular vector in ModeWindow.cs is from
[Microsoft Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons/blob/acc9fdaa5aa29883ff9acf9b5c944c18d2eb7331/assets/Gauge/SVG/ic_fluent_gauge_24_regular.svg).

MIT License

Copyright (c) 2020 Microsoft Corporation

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
