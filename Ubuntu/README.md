# Lenovo Legion Toolkit for Ubuntu

针对拯救者 Y7000P IRX9（83DG）的社区移植版，当前版本 **0.1.2**。目标系统为 Ubuntu 26.04 LTS、GNOME Wayland、x86-64。窗口基于 Avalonia 和 XWayland，采用简体中文，复用 Windows 项目的功能接口、图标以及电源与充电模式文本。Windows 解决方案继续单独构建。

## 安装与启动

有本地 deb 文件时，在文件所在目录运行以下命令。请先检查 APT 列出的软件包变动。主程序内置 .NET 运行时，使用系统自带的 Lenovo 驱动。

```bash
sudo apt install ./legion-toolkit_0.1.2_amd64.deb
legion-toolkit
```

也可以从应用列表打开 **Lenovo Legion Toolkit**。用普通用户启动。可用 `legion-toolkit --status` 查看当前状态的 JSON，`legion-toolkit --minimized` 启动到托盘。重复启动会打开已有窗口。若当前桌面没有托盘，应用会显示主窗口。

安装包包含三个按需授权的操作。首次切换充电模式、USB 持续供电或 Fn 锁定时，系统可能要求管理员验证。授权由 polkit 分项管理。D-Bus 服务仅接受固定选项，检查机型，只写对应的 sysfs 属性，空闲约 45 秒后退出。图形界面不要求以 root 身份运行。安装包不会替换内核驱动、改 BIOS 或调整 Secure Boot。

## 日常使用

| 页面 | 行为与限制 |
| --- | --- |
| 主页 | CPU、NVIDIA、内存、硬盘、电池和单路风扇实时读数。缺失指标显示为横线。通过系统电源服务切换安静、均衡、野兽三档。野兽模式需要接电，请使用功率合适的适配器 |
| 电池 | 常规、养护、快充三选一，根据电池实际公布的选项展示。固件管理养护阈值。容量保持率由满充容量除以设计容量估算 |
| 显示与设备 | 用 Mutter 的临时配置切换 60 / 165 Hz，保留内屏分辨率、VRR 类型、外屏布局和分数缩放。镜像模式下停用切换。键盘背光支持关、低、高三档 |
| 自动化 | 可分别启用拔电降至 60 Hz、安静模式、关闭键盘背光。接电时仅恢复仍处于应用设定值的选项。所有规则默认关闭，首次启动只读取状态 |
| 设置 | 深浅色主题、登录时启动、关窗留在托盘、性能模式通知。后台通过读取硬件档位同步 Fn + Q 和系统面板变化 |
| 关于 | 查看机型、BIOS、内屏及授权服务的安装状态 |

自动化响应应用运行期间检测到的电源变化，重启或退出会丢弃临时恢复记录。完全退出请用托盘菜单或设置页的“退出应用”。未安装 deb 时，开发版仍能监控设备、使用已有的桌面接口，三项需特权的操作依赖已安装的系统服务。

风扇由固件控制。自定义风扇曲线、超能模式写入、CPU/GPU 超频与功耗写入、物理显卡切换、全局按键宏、游戏内叠加层均未开放。当前版本使用桌面通知。单路转速不区分 CPU 和 GPU 风扇。

## 从源码开发

从仓库根目录执行。也可以用 `bash Ubuntu/dev.sh` 启动开发版。需要 .NET 10 SDK、Python 3、PyGObject、python3-dbus、GNOME Mutter、UPower 与 power-profiles-daemon。首次还原需要访问 NuGet。Ubuntu 工程有独立的 Directory.Build 文件，构建时只选择下列项目。

```bash
dotnet run --project Ubuntu/App -- --status
dotnet run --project Ubuntu/App
bash Ubuntu/Packaging/build-deb.sh
```

生成的包位于 `outputs/legion-toolkit_0.1.2_amd64.deb`。编译与打包均使用普通用户，不会安装服务。

## 验证

以下命令分别测试核心控制逻辑、虚拟 sysfs 与显示布局、D-Bus 授权、桌面交互和安装包结构。图形测试需要 xvfb、xdotool、xauth、dbus-run-session，使用私有 X11 和 D-Bus。安装包检查需要 desktop-file-utils。

```bash
dotnet run --project Ubuntu/Tests
python3 -IB Ubuntu/Tests/test_platform.py
python3 -IB Ubuntu/Tests/test-service.py
dotnet build Ubuntu/App
bash Ubuntu/Tests/test-ui.sh "$PWD/Ubuntu/App/bin/Debug/net10.0/legion-toolkit"
bash Ubuntu/Tests/test-package.sh outputs/legion-toolkit_0.1.2_amd64.deb
```

登录本机 GNOME 后，可以对已安装的程序做只读验证。

```bash
bash Ubuntu/Tests/smoke.sh
```

模拟测试覆盖控制请求、权限拒绝、回读失败及插拔电恢复。实际按键、接电与断电、睡眠唤醒和写入后固件是否按预期工作，仍需在对应硬件上验证。首次验证建议记录原值，每次只改一项并恢复，确认系统面板和硬件读数一致。

在 GNOME 桌面上完全退出已有实例后，可用 `python3 -IB Ubuntu/Tests/test-tray.py` 测试已安装应用的托盘退出流程。它使用临时偏好，只操作测试进程自己的托盘，并检查退出时的错误输出。当前控制面板没有文本输入框，因此应用不建立输入法连接。若新增文本输入控件，需同时复测输入法和托盘退出。

GNOME 重新配置显示器时可能将亮度取整到相邻档位。程序手动切换刷新率后会提示观察到的亮度变化，调整亮度时以设备读数为准。自动化不会额外写入屏幕亮度。

## 卸载与配置

先在设置中关闭登录时启动，然后完全退出。运行 `sudo apt remove legion-toolkit` 卸载。应用偏好保存在 `~/.config/legion-toolkit/settings.json`，可选的自启动项为 `~/.config/autostart/legion-toolkit.desktop`。卸载保留用户配置和固件已接受的设置。

遵循仓库 [GPLv3](../LICENSE)。依赖说明见 [Ubuntu 版声明](NOTICES.md)。
