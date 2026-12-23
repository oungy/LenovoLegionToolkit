# Lenovo Legion Toolkit for Ubuntu

针对拯救者 Y7000P IRX9（83DG）的社区移植版，当前版本 **0.3.0**。目标系统为 Ubuntu 26.04 LTS、GNOME Wayland、x86-64。窗口基于 Avalonia 和 XWayland，采用简体中文，复用 Windows 项目的功能接口、图标以及电源与充电模式文本。Windows 解决方案继续单独构建。

## 安装与启动

有本地 deb 文件时，在文件所在目录运行以下命令。请先检查 APT 列出的软件包变动。主程序内置 .NET 运行时，使用系统自带的 Lenovo 驱动。

```bash
sudo apt install ./legion-toolkit_0.3.0_amd64.deb
legion-toolkit
```

也可以从应用列表打开 **Lenovo Legion Toolkit**。用普通用户启动。可用 `legion-toolkit --status` 查看当前状态的 JSON，`legion-toolkit --minimized` 启动到托盘。重复启动会打开已有窗口。若当前桌面没有托盘，应用会显示主窗口。

安装包包含六个按需授权的操作。切换充电模式、USB 持续供电、Fn 锁定、自定义档位、保存手动备份或调整 CPU 限制时，系统可能要求管理员验证。授权由 polkit 分项管理。D-Bus 服务仅接受固定选项，检查机型，只写对应的 sysfs 属性，空闲约 45 秒后退出。图形界面不要求以 root 身份运行。安装包不会替换内核驱动、改 BIOS 或调整 Secure Boot。

## 日常使用

| 页面 | 行为与限制 |
| --- | --- |
| 主页 | CPU、NVIDIA、内存、硬盘、电池和单路风扇实时读数。缺失指标显示为横线。通过系统电源服务切换安静、均衡、野兽三档。野兽模式需要接电，请使用功率合适的适配器 |
| 电池 | 常规、养护、快充三选一，根据电池实际公布的选项展示。固件管理养护阈值。容量保持率由满充容量除以设计容量估算 |
| 显示与设备 | 用 Mutter 的临时配置切换 60 / 165 Hz，保留内屏分辨率、VRR 类型、外屏布局和分数缩放。镜像模式下停用切换。键盘背光支持关、低、高三档 |
| 自动化 | 可分别启用拔电降至 60 Hz、安静模式、关闭键盘背光。接电时仅恢复仍处于应用设定值的选项。所有规则默认关闭，首次启动只读取状态 |
| 自定义 | 支持时，可在接电状态进入固件的自定义模式，并一键返回均衡。编辑 CPU 持续功耗限制 PL1 和短时功耗限制 PL2，管理本地预设，试用、备份和恢复参数 |
| 设置 | 深浅色主题、登录时启动、关窗留在托盘、性能模式提示。支持预览浮窗、选择九个位置和 0.5、1、2.5 秒三种时长 |
| 关于 | 查看机型、BIOS、内屏及授权服务的安装状态 |

自动化响应应用运行期间检测到的电源变化，重启或退出会丢弃临时恢复记录。完全退出请用托盘菜单或设置页的“退出应用”。未安装 deb 时，开发版仍能监控设备、使用已有的桌面接口，六项需特权的操作依赖已安装的系统服务。

### 后台和 Fn + Q

保持应用运行即可跟随 Fn + Q、系统面板和应用自身引起的实际档位变化。默认在主屏工作区底部居中显示 1 秒，连续切换会更新同一个浮窗。可在“设置 → 性能模式提示”改用系统通知或关闭提示。升级后浮窗默认启用，旧版的系统通知不会与浮窗重复显示。关闭“关闭时最小化到托盘”后，点关闭按钮会退出应用。

程序通过 libudev 监听外接电源和平台档位，收到事件后回读设备。托盘或最小化时暂停仪表盘和 NVIDIA 采样，每 90 秒校准一次供电和档位，事件源不可用时退回 2 秒轮询。界面使用软件渲染以避免在后台保留独显 GLX 上下文。插拔电源时各项规则并行执行，应用不会把自定义档位加入自动切换循环。

### 自定义模式与 CPU 预设

以 [Lenovo Gamezone 驱动](https://docs.kernel.org/wmi/devices/lenovo-wmi-gamezone.html) 上报的实际档位为准，系统面板可能只能显示标准三档。选择自定义时，授权服务只切换固件档位。离开时可在自定义页回到均衡，也可从主页切换到其他可用档位。关闭应用不会撤销手动选择的模式。

[Lenovo Other Mode 驱动](https://docs.kernel.org/wmi/devices/lenovo-wmi-other.html) 提供当前功耗限制、固件默认值、范围和步进。功耗限制与处理器瞬时耗电不同。更高的限制可能增加温度和风扇噪声，具体效果取决于负载和固件。操作期间请保持接电，不要同时让其他调节工具修改同一组参数。

1. 从“自定义”页进入自定义档位。检查当前值。需要长期保留基准时，点击“备份当前值”，确认后由授权服务保存到本机。它与每次调节前的自动备份相互独立。
2. 拖动滑块或按加减按钮编辑。右侧重置图标载入单项固件默认值。“载入当前值”会放弃草稿，重新使用驱动读数。PL1 不能大于 PL2，两项都必须符合驱动提供的范围与步进。
3. “新增”将草稿另存为新预设。“保存预设”更新选中的预设，没有选中时会询问名称。下拉框切换预设会替换未保存的草稿。铅笔和垃圾桶分别用于重命名、删除。预设保存在 `~/.config/legion-toolkit/cpu-presets.json`。这些操作不会向设备写入参数。
4. 点击“应用”并核对原值、目标值，再选择“开始试用”。系统会单独要求管理员验证。服务核对 83DG 机型、供电、实际档位、当前值、范围和步进，先持久化原值，再按顺序写入有变化的参数并逐项回读。支持的写入目标只有 `ppt_pl1_spl/current_value` 和 `ppt_pl2_sppt/current_value`。
5. 确认保留之前可以立即恢复。界面预留约 1 秒通信时间，服务最多等待 30 秒。取消、超时、客户端断开或回读失败时服务尝试恢复原值。确认保留后，可从“上次应用前”或“手动备份”发起恢复试用。启动、登录、按 Fn + Q 和插拔电源都不会自动套用预设。

若中途断电、切档、服务崩溃或设备拒绝回写，可能无法立即恢复。授权服务在 `/var/lib/legion-toolkit/cpu-limits.json` 保留中断记录并阻止新调整。重新接电，启用自定义模式，在“备份与恢复”中检查“中断前”的数值，点击“恢复”并验证。只有回读成功后才会清除记录。关闭应用、切回其他档位、卸载都不能替代参数恢复。若硬件或固件更新导致可用范围改变，旧值可能无法恢复。备份保存在本机，仅授权服务可以改写。

未开放显卡功耗、温度限制、风扇曲线、超频、物理显卡切换、全局按键宏或游戏内叠加层。风扇由固件控制，单路转速不区分 CPU 和 GPU 风扇。

## 从源码开发

从仓库根目录执行。也可以用 `bash Ubuntu/dev.sh` 启动开发版。需要 .NET 10 SDK、Python 3、PyGObject、python3-dbus、GNOME Mutter、UPower 与 power-profiles-daemon。首次还原需要访问 NuGet。Ubuntu 工程有独立的 Directory.Build 文件，构建时只选择下列项目。

```bash
dotnet run --project Ubuntu/App -- --status
dotnet run --project Ubuntu/App
bash Ubuntu/Packaging/build-deb.sh
```

生成的包位于 `outputs/legion-toolkit_0.3.0_amd64.deb`。编译与打包均使用普通用户，不会安装服务。

## 验证

以下命令分别测试核心控制逻辑、虚拟 sysfs 与显示布局、D-Bus 授权、桌面交互和安装包结构。图形测试需要 xvfb、xdotool、xauth、dbus-run-session，使用私有 X11 和 D-Bus。安装包检查需要 desktop-file-utils。

```bash
dotnet run --project Ubuntu/Tests
python3 -IB Ubuntu/Tests/test_platform.py
python3 -IB Ubuntu/Tests/test_cpu.py
python3 -IB Ubuntu/Tests/test-service.py
dotnet build Ubuntu/App
bash Ubuntu/Tests/test-ui.sh "$PWD/Ubuntu/App/bin/Debug/net10.0/legion-toolkit"
bash Ubuntu/Tests/test-package.sh outputs/legion-toolkit_0.3.0_amd64.deb
```

登录本机 GNOME 后，可以对已安装的程序做只读验证。

```bash
bash Ubuntu/Tests/smoke.sh
```

模拟测试覆盖档位和供电事件、浮窗定位与自动消失、自定义档位限制、预设管理、CPU 限制校验、权限拒绝、部分写入失败回滚、试用超时、客户端断开、中断后恢复、回读失败及插拔电恢复。实际按键、接电与断电、睡眠唤醒和写入后固件是否按预期工作，仍需在对应硬件上验证。首次验证建议记录原值，每次只改一项并恢复，确认系统面板和硬件读数一致。

在 GNOME 桌面上完全退出已有实例后，可用 `python3 -IB Ubuntu/Tests/test-tray.py` 测试已安装应用的托盘退出流程。它使用临时偏好，只操作测试进程自己的托盘，检查隐藏启动时的 NVIDIA 库加载情况及退出时的错误输出。预设名称输入默认使用 XIM，保留已有的 AVALONIA_IM_MODULE 配置。

GNOME 重新配置显示器时可能将亮度取整到相邻档位。程序手动切换刷新率后会提示观察到的亮度变化，调整亮度时以设备读数为准。自动化不会额外写入屏幕亮度。

## 卸载与配置

先在设置中关闭登录时启动，然后完全退出。运行 `sudo apt remove legion-toolkit` 卸载。应用偏好保存在 `~/.config/legion-toolkit/settings.json`，可选的自启动项为 `~/.config/autostart/legion-toolkit.desktop`。卸载保留用户配置、系统功耗备份和固件已接受的设置。

遵循仓库 [GPLv3](../LICENSE)。依赖说明见 [Ubuntu 版声明](NOTICES.md)。
