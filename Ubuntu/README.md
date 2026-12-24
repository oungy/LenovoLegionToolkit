# Lenovo Legion Toolkit for Ubuntu

针对拯救者 Y7000P IRX9（83DG）的社区移植版，当前版本 **0.5.1**。目标系统为 Ubuntu 26.04 LTS、GNOME Wayland、x86-64。窗口基于 Avalonia 和 XWayland，采用简体中文，复用 Windows 项目的功能接口、图标以及电源与充电模式文本。Windows 解决方案继续单独构建。

## 安装与启动

有本地 deb 文件时，在文件所在目录运行以下命令。请先检查 APT 列出的软件包变动。主程序内置 .NET 运行时，使用系统自带的 Lenovo 驱动。

```bash
sudo apt install ./legion-toolkit_0.5.1_amd64.deb
legion-toolkit
```

也可以从应用列表打开 **Lenovo Legion Toolkit**。用普通用户启动。可用 `legion-toolkit --status` 查看当前状态的 JSON，`legion-toolkit --minimized` 启动到托盘。重复启动会打开已有窗口。若当前桌面没有托盘，应用会显示主窗口。

主程序使用普通用户权限。系统通过 polkit 分别管理充电、USB、Fn 锁、自定义档位、CPU 备份、PL1/PL2、高级功耗和温度、风扇、频偏九类管理操作，另有一项本机活动会话的监控授权。D-Bus 服务只接受固定参数，检查机型后使用指定的系统接口，空闲约 45 秒后退出。主程序不会安装内核模块、改 BIOS 或关闭 Secure Boot。

## 自定义模式

接电后进入“自定义”。右上角的“启用自定义模式”会切换固件档位，固件可能随之改变实际限制。编译等持续 CPU 负载可先查看 PL1 和封装温度。CPU 和独显同时工作时，再对照联合负载限制和 GPU 当前生效上限。

| 页面 | 可调参数 | 所需接口 |
| --- | --- | --- |
| CPU 功耗 | 持续限制 PL1、短时限制 PL2。按机器当前提供的范围和步进编辑 | 系统 Lenovo Other Mode 驱动 |
| 高级参数 | CPU 联合负载限制、PL2 时间窗 Tau、CPU 温度目标 | 可选固件扩展 |
| GPU 功耗 | 基础功耗 cTGP、Dynamic Boost、GPU 温度目标、接电总功耗目标偏移 TPP | 可选固件扩展 |
| 双风扇 | 两路独立转速读数，共用十点温控曲线，可切换两把风扇全速 | 可选固件扩展 |
| 独显频偏 | 独立调节 P0 核心与显存的正负频偏，归零可撤销偏移 | 支持相应 [NVML 接口](https://docs.nvidia.com/deploy/nvml-api/620/api/group__nvmlDeviceQueries.html) 的 NVIDIA 驱动，内置独显须处于活动状态 |

**先确认右上角的档位。** 打开左侧“自定义”只会进入编辑页面。接电后点击右上角的“启用自定义模式”。在高级参数、GPU 功耗或双风扇页首次点击“读取固件”后，界面会列出当前值。部分固件首次查询时会初始化空表，因此每页首次读取需要手动触发。切换档位或插拔电源后也需重新读取。驱动报告的范围、步进或当前值异常时，该项停用。

**区分当前值与待应用的草稿。** “预览”表示尚未读取硬件。首次读取后，在供电和档位不变时切页或返回主页再回来，会自动核对该页的实际值。拖动滑块或点击数值输入整数会标记“待应用”。同一次运行中切换页面会保留草稿，读取固件也会保留符合新范围的编辑。点击“放弃本页草稿”或曲线旁的“放弃草稿”可撤销编辑。草稿不会自动写入或跨进程保存。

- 拖动滑块、点击加减按钮或直接点击数值输入整数，只修改草稿。cTGP 仅在 55、60、80、90、115 W 中选择，Dynamic Boost 在 10、15、20、25 W 中选择，最终取与固件能力的交集。TPP 影响整机功耗分配。请同时观察 NVIDIA 报告的实际功耗、生效上限与温度。
- NMCN28WW 的自定义接口用同一组等级控制 CPU 和 GPU 两把风扇，两路转速可分别变化。界面列出两组温度参考点和参考 RPM，实际转速由固件决定。相邻点自动保持非递减，零转速档仅可用于第一点，最后三个点最低为 8 档。全速开启时停用曲线编辑。参考曲线只用于编辑草稿，恢复原值请使用“还原”。不支持分别锁定两路 RPM。
- 独显频偏以 MHz 为单位。应用将驱动范围进一步限制为核心 ±200、显存 ±1000。**这些是软件输入上限，不能保证稳定。** 超频或降频可能导致计算错误、黑屏或系统失去响应。请先保存工作，避免在重要编译或计算期间试验。程序不会在登录、启动、切档或接电时重放频偏。
- 点击需要修改的那一行或曲线旁的“应用”。CPU PL1/PL2 作为一组处理，其他项目逐项应用。核对原值和目标值后点击“开始试用”，按系统提示授权。服务先保存原值、复核当前状态，再写入并回读。30 秒内可选“保留更改”或“立即恢复”。取消、超时或客户端断开时服务会尝试恢复。设备失联、系统死机、断电、切档或其他软件改动同一参数都可能妨碍恢复。请勿同时运行其他调节工具。
- 高级参数、GPU 功耗、风扇和频偏按项保存上一次修改前的数值。“还原”也需要确认和试用。若上次操作中断，服务在 `/var/lib/legion-toolkit/tuning.json` 保留原值，阻止新调节。请接电并进入自定义模式，到提示的页面重新读取，核对后点击“恢复中断”。只有回读通过才清除中断标记。CPU PL1/PL2 的备份流程见后文。

### 可选的 83DG 固件扩展

扩展限 **LENOVO 83DG、BIOS NMCN28WW**，按本机型号的 WMI 方法、能力表和风扇表布局开发。模块只绑定风扇方法设备，保留系统 Gamezone 和 Other Mode 驱动。它不提供任意 EC 地址、原始 WMI 调用或刷写接口。0.5.1 主程序沿用 0.5.0 扩展。已在该机型上验证 Secure Boot 下的签名加载、模式切换、双路转速、风扇表和高级功耗参数读取。扩展参数的实际写入效果及跨重启行为仍需逐项验证。其他 BIOS 不宜直接放宽匹配条件。

若只用 PL1/PL2 和 NVIDIA 频偏，可以跳过此包。需要扩展时，确保当前内核有匹配的头文件，并检查 APT 的安装计划。

```bash
sudo apt install "linux-headers-$(uname -r)" ./legion-83dg-dkms_0.5.0_amd64.deb
dkms status
modinfo -F signer legion_83dg
mokutil --sb-state
mokutil --test-key /var/lib/shim-signed/mok/MOK.der
```

Ubuntu DKMS 可使用本机已有的模块签名密钥。启用 [UEFI Secure Boot](https://documentation.ubuntu.com/security/security-features/platform-protections/secure-boot/) 时，内核需要信任相应签名。只有在核对了 DKMS 实际使用的证书、尚未登记且没有待处理的同一请求时，才需提交登记。登记会信任这把密钥签署的其他模块，请妥善保护私钥。

```bash
openssl x509 -inform DER -in /var/lib/shim-signed/mok/MOK.der -noout -subject -fingerprint -sha256
sudo mokutil --list-new
# 仅在确需登记该证书时执行下一行
sudo mokutil --import /var/lib/shim-signed/mok/MOK.der
```

在本机设置一次性密码。保存工作并自行重启，在 MokManager 选择 **Enroll MOK**，核对证书后按屏幕提示继续、确认、输入一次性密码并重启。无需关闭 Secure Boot。进入 Ubuntu 后，检查“关于 → 固件扩展”或运行以下命令。

```bash
mokutil --test-key /var/lib/shim-signed/mok/MOK.der
legion-toolkit --status
```

`firmwareBridge` 为 `Ready` 表示固件接口已就绪，`sensors.fans.cpu` 与 `sensors.fans.gpu` 分别给出两路 RPM，取不到时为 `null`。`EnrollmentPending` 表示系统存在待登记请求，仍须核对是否为本机所用证书。`Installed` 表示能找到驱动包，但模块未加载。确认登记成功、内核版本匹配后，可用 `sudo modprobe legion_83dg` 加载。`Unbound` 表示已加载但没有匹配的接口，请检查机型、BIOS 和内核日志。`Missing` 表示未检测到扩展。

## 日常使用

| 页面 | 行为与限制 |
| --- | --- |
| 主页 | CPU、NVIDIA、内存、硬盘、电池和风扇实时读数。扩展可用时按 CPU / GPU 排列两路风扇，缺少双路读数时显示 ACPI 单路。通过系统电源服务切换安静、均衡、野兽三档。野兽模式需要接电，请使用功率合适的适配器 |
| 电池 | 常规、养护、快充三选一，根据电池实际公布的选项展示。固件管理养护阈值。容量保持率由满充容量除以设计容量估算 |
| 显示与设备 | 用 Mutter 的临时配置切换 60 / 165 Hz，保留内屏分辨率、VRR 类型、外屏布局和分数缩放。镜像模式下停用切换。键盘背光支持关、低、高三档 |
| 自动化 | 可分别启用拔电降至 60 Hz、安静模式、关闭键盘背光。接电时仅恢复仍处于应用设定值的选项。所有规则默认关闭，首次启动只读取状态 |
| 自定义 | 查看 CPU 和独显功耗、温度与风扇转速，分项试用、保留和恢复参数。可从自定义模式返回均衡 |
| 设置 | 深浅色主题、登录时启动、关窗留在托盘、性能模式提示。支持预览浮窗、选择九个位置和 0.5、1、2.5 秒三种时长 |
| 关于 | 查看机型、BIOS、内屏及授权服务的安装状态 |

自动化响应应用运行期间检测到的电源变化，重启或退出会丢弃临时恢复记录。完全退出请用托盘菜单或设置页的“退出应用”。未安装 deb 时，开发版仍能监控设备、使用已有的桌面接口，受保护的操作依赖已安装的系统服务。

### 后台和 Fn + Q

保持应用运行即可跟随 Fn + Q、系统面板和应用自身引起的实际档位变化。默认在主屏工作区底部居中显示 1 秒，连续切换会更新同一个浮窗。可在“设置 → 性能模式提示”改用系统通知或关闭提示。升级后浮窗默认启用，旧版的系统通知不会与浮窗重复显示。关闭“关闭时最小化到托盘”后，点关闭按钮会退出应用。

程序通过 libudev 监听外接电源和平台档位，收到事件后回读设备。托盘或最小化时暂停仪表盘和 NVIDIA 采样，每 90 秒校准一次供电和档位，事件源不可用时退回 2 秒轮询。界面使用软件渲染以避免在后台保留独显 GLX 上下文。插拔电源时各项规则并行执行，应用不会把自定义档位加入自动切换循环。

### 自定义页实时监控

自定义页根据当前选项卡显示 CPU、GPU 或风扇指标。ACPI 单路转速不会被复制成两路。每 2 秒采样一次，小图展示最近一分钟内的趋势。确认试用的倒计时窗口也会更新关键读数。切到其他页面、最小化或隐藏窗口时会停止这组采样并清空曲线。

只读服务从 [Linux powercap](https://docs.kernel.org/power/powercap/powercap.html) 的 Intel RAPL package-0 取得能量差，以实际采样间隔换算成瓦数。该值反映 CPU 封装在这段时间内的平均功耗，不代表整机功耗。应用仅能从本机活动会话请求限频、取整后的瓦数，原始计数器的系统权限不变。初次采样、读数缺失或间隔过长时显示横线。

### 预设导入、导出与快捷切换

- 在自定义页点击“导出”，可保存已选预设或全部已保存预设。未保存的草稿不参与导出。文件仅包含格式标识、版本、机型、预设名称和 PL1 / PL2，不包含用户配置、系统备份或设备序列号。
- 点击“导入”选择本版的 JSON 文件，或 v0.3.0 的本地 `cpu-presets.json`。一次支持 1 到 256 套，文件不超过 256 KiB。程序检查格式、机型、名称、范围和步进，整份通过后才显示预览。取消不会保存。与已有记录重名同值的预设会跳过，重名异值会加序号另存。导入不会切换档位或修改硬件。
- 主页底部可选择预设并点击“切换预设”。托盘“自定义预设”子菜单列出已保存的名称和数值。没有预设时，先使用“管理预设”新增或导入。
- 快捷操作需要接电。当前档位不在自定义模式时，先询问是否切档，再按实际读数判断差异。仅在目标与回读不一致时进入下述独立的功耗确认与试用流程。取消功耗确认会保留先前已确认的档位切换。
- 切档时固件可能更新功耗上限。回到自定义模式时，请核对参数下方的“当前”读数。草稿和磁盘上的预设不会被自动写回。

### 自定义模式与 CPU 预设

以 [Lenovo Gamezone 驱动](https://docs.kernel.org/wmi/devices/lenovo-wmi-gamezone.html) 上报的实际档位为准，系统面板可能只能显示标准三档。选择自定义时，授权服务只切换固件档位。离开时可在自定义页回到均衡，也可从主页切换到其他可用档位。关闭应用不会撤销手动选择的模式。

[Lenovo Other Mode 驱动](https://docs.kernel.org/wmi/devices/lenovo-wmi-other.html) 提供当前功耗限制、固件默认值、范围和步进。功耗限制与处理器瞬时耗电不同。更高的限制可能增加温度和风扇噪声，具体效果取决于负载和固件。操作期间请保持接电，不要同时让其他调节工具修改同一组参数。

1. 从“自定义”页进入自定义档位。检查当前值。需要长期保留基准时，点击“备份当前值”，确认后由授权服务保存到本机。它与每次调节前的自动备份相互独立。
2. 拖动滑块或按加减按钮编辑。右侧重置图标载入单项固件默认值。“载入当前值”会放弃草稿，重新使用驱动读数。PL1 不能大于 PL2，两项都必须符合驱动提供的范围与步进。
3. “新增”将草稿另存为新预设。“保存预设”更新选中的预设，没有选中时会询问名称。下拉框切换预设会替换未保存的草稿。铅笔和垃圾桶分别用于重命名、删除。预设保存在 `~/.config/legion-toolkit/cpu-presets.json`。这些操作不会向设备写入参数。
4. 点击“应用”并核对原值、目标值，再选择“开始试用”。系统会单独要求管理员验证。服务核对 83DG 机型、供电、实际档位、当前值、范围和步进，先持久化原值，再按顺序写入有变化的参数并逐项回读。支持的写入目标只有 `ppt_pl1_spl/current_value` 和 `ppt_pl2_sppt/current_value`。
5. 确认保留之前可以立即恢复。界面预留约 1 秒通信时间，服务最多等待 30 秒。取消、超时、客户端断开或回读失败时服务尝试恢复原值。确认保留后，可从“上次应用前”或“手动备份”发起恢复试用。启动、登录、按 Fn + Q 和插拔电源都不会自动套用预设。

若中途断电、切档、服务崩溃或设备拒绝回写，可能无法立即恢复。授权服务在 `/var/lib/legion-toolkit/cpu-limits.json` 保留中断记录并阻止新调整。重新接电，启用自定义模式，在“备份与恢复”中检查“中断前”的数值，点击“恢复”并验证。只有回读成功后才会清除记录。关闭应用、切回其他档位、卸载都不能替代参数恢复。若硬件或固件更新导致可用范围改变，旧值可能无法恢复。备份保存在本机，仅授权服务可以改写。

本地预设仅保存 PL1 和 PL2。物理显卡切换、全局按键宏和游戏内叠加层不在本版范围内。

## 从源码开发

从仓库根目录执行。也可以用 `bash Ubuntu/dev.sh` 启动开发版。需要 .NET 10 SDK、Python 3、PyGObject、python3-dbus、GNOME Mutter、UPower 与 power-profiles-daemon。首次还原需要访问 NuGet。Ubuntu 工程有独立的 Directory.Build 文件，构建时只选择下列项目。

```bash
dotnet run --project Ubuntu/App -- --status
dotnet run --project Ubuntu/App
bash Ubuntu/Packaging/build-deb.sh
bash Ubuntu/Packaging/build-dkms.sh
```

生成的主程序包和可选 DKMS 源码包均位于 `outputs/`。编译与打包使用普通用户，不会安装服务。内核构建检查需要 GCC、Make、kmod 以及匹配的内核头文件。

## 验证

以下命令分别测试核心控制逻辑、虚拟 sysfs 与显示布局、D-Bus 授权、桌面交互和安装包结构。图形测试需要 xvfb、xdotool、xauth、dbus-run-session，使用私有 X11 和 D-Bus。安装包检查需要 desktop-file-utils。

```bash
dotnet run --project Ubuntu/Tests
python3 -IB Ubuntu/Tests/test_platform.py
python3 -IB Ubuntu/Tests/test_cpu.py
python3 -IB Ubuntu/Tests/test_energy.py
python3 -IB Ubuntu/Tests/test_tuning.py
python3 -IB Ubuntu/Tests/test_nvml.py
python3 -IB Ubuntu/Tests/test-driver.py
python3 -IB Ubuntu/Tests/test-service.py
dotnet build Ubuntu/App
bash Ubuntu/Tests/test-ui.sh "$PWD/Ubuntu/App/bin/Debug/net10.0/legion-toolkit"
bash Ubuntu/Tests/test-tuning-ui.sh
bash Ubuntu/Tests/test-driver-build.sh
bash Ubuntu/Tests/test-dkms-package.sh outputs/legion-83dg-dkms_0.5.0_amd64.deb
bash Ubuntu/Tests/test-package.sh outputs/legion-toolkit_0.5.1_amd64.deb
```

登录本机 GNOME 后，可以对已安装的程序做只读验证。

```bash
bash Ubuntu/Tests/smoke.sh
```

模拟测试覆盖档位和供电事件、浮窗定位与自动消失、自定义档位限制、预设管理、CPU 限制校验、权限拒绝、部分写入失败回滚、试用超时、客户端断开、中断后恢复、回读失败及插拔电恢复。实际按键、接电与断电、睡眠唤醒和写入后固件是否按预期工作，仍需在对应硬件上验证。首次验证建议记录原值，每次只改一项并恢复，确认系统面板和硬件读数一致。

在 GNOME 桌面上完全退出已有实例后，可用 `python3 -IB Ubuntu/Tests/test-tray.py` 测试已安装应用的托盘退出流程。它使用临时偏好，只操作测试进程自己的托盘，检查隐藏启动时的 NVIDIA 库加载情况及退出时的错误输出。预设名称输入默认使用 XIM，保留已有的 AVALONIA_IM_MODULE 配置。

GNOME 重新配置显示器时可能将亮度取整到相邻档位。程序手动切换刷新率后会提示观察到的亮度变化，调整亮度时以设备读数为准。自动化不会额外写入屏幕亮度。

## 卸载与配置

先按需还原各项调节，确认没有中断记录。在设置中关闭登录时启动，然后完全退出。运行 `sudo apt remove legion-toolkit` 卸载主程序。另装的扩展可用 `sudo apt remove legion-83dg-dkms` 卸载，已加载的模块可能保留到下次重启。不要因卸载单个模块而删除其他模块共用的签名密钥。应用偏好保存在 `~/.config/legion-toolkit/settings.json`，可选的自启动项为 `~/.config/autostart/legion-toolkit.desktop`。卸载保留用户配置、系统功耗备份和固件已接受的设置。

主程序遵循仓库 [GPLv3](../LICENSE)。单独提供的内核模块遵循 GPL-2.0-or-later。依赖说明见 [Ubuntu 版声明](NOTICES.md)。
