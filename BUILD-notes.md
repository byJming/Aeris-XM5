# 从源码构建 Aeris

日常使用请直接[下载实机程序](https://github.com/byJming/Aeris-XM5/releases)。这里记录公开版的源码、构建和验证方法。

## 准备环境

使用 Windows 11 x64、64 位 PowerShell 7、Git、Visual Studio 2022 或相应 Build Tools。需要 .NET 桌面生成工具、Roslyn、.NET Framework 4.8、C++ 桌面开发工具和 Windows SDK。Rust 使用上游固定的 1.100.1 MSVC x64 工具链，确保 `rustc.exe` 和 `cargo.exe` 在 PATH 中可用。

首次构建要联网获取上游源码、7 个子模块及 Cargo 依赖。安装工具链和准备依赖可能需要下载数百 MB 以上的内容，请预留数 GB 空间。建议使用较短且可写的目录。

## 构建 Windows 实机程序

在本仓库根目录，以普通用户权限运行。

```powershell
pwsh -NoProfile -File .\Build.ps1
pwsh -NoProfile -File .\Build-Core.ps1 -Fetch
```

- `Build.ps1` 生成 `App/bluecaster.exe`，嵌入自绘图标、AI 生成的透明耳机插图、主窗口和悬浮窗的 WPF 界面以及《微光》原始 PCM 片段。登录启动、媒体控制与设置解析调用 Windows 自带的 API，无需另装运行时。
- `Build-Core.ps1` 获取 [BlueCaster v3.2.0-beta.1](https://github.com/SeiyaFunaokaJP/BlueCaster/tree/c3637d1f645662200b4699cdb5f8833b3dae2eb5)，校验子模块，应用 `Source/Aeris-Core.patch` 并按 Cargo.lock 编译 `App/bluecaster-core.exe` 和 `App/bluecaster-driver.exe`。补丁包含本项目在 Rust 核心上的全部修改，涉及 33 个路径。完整源码可在 `.build/BlueCaster` 阅读。
- 引擎编译时开启 `BLUECASTER_KEEP_OUTPUT_MUTED`。WinUSB 的切换和恢复使用独立的驱动助手。构建脚本不会修改驱动、启动播放器或连接设备。
- 上游和补丁准备好后，可以不带 `-Fetch` 重试。已有全部离线依赖时可加 `-Offline`。脚本不覆盖 App 中的已有目标，也不重置源码。补丁改变或获取过程意外中断时，请使用全新的构建目录。
- 通过根目录的 `Aeris.cmd` 启动。桌面窗口负责实例隔离和创建 `Data`。直接运行核心不会使用默认 BlueCaster 配置。不要同时运行另一套占用相同硬件的服务。配对与恢复见 [README](README.md)。

## 离线检查和打包

```powershell
pwsh -NoProfile -File .\Check.ps1
pwsh -NoProfile -File .\Source\Tests\Measure-Detection.ps1 -Engine .\.build\BlueCaster
pwsh -NoProfile -File .\Package.ps1
```

`Check.ps1` 验证空目录初始化、首次引导、跳过与重看、损坏配置保留、模拟命名管道、驱动授权取消、搜索、配对和调音。悬浮窗使用隔离桌面和模拟的 SMTC 播放器，检查拖动、断流、贴边停留与四档 DPI 下的播放控制对齐、透明圆角和状态图标左右边缘。`Measure-Detection.ps1` 用 32 组合成输入检查场景判断。两者均不播放音频或操作实际蓝牙。离线回归无法证明特定适配器能配对、真实曲库识别率或主观音质。

可在 `.build/BlueCaster` 运行核心定向测试。

```powershell
$env:BLUECASTER_KEEP_OUTPUT_MUTED = '1'
cargo test --release --locked -p bt-host -p bluecaster-core -p bluecaster-core-exe -p hci-transport -p audio-capture --lib --bins -- aeris_ xm5_ldac_ready mute_output::tests tuning::tests scene::tests usb::tests::
cargo test --release --locked -p a2dp-sink --lib
```

`Package.ps1` 在 `.build/Release/1.7.0` 生成便携 ZIP、独立的 `-Setup.exe` 和 `SHA256SUMS.txt`。安装程序使用同一套 Roslyn 和 .NET Framework，内嵌 ZIP 与卸载工具。构建时核对版本、核心与驱动助手哈希和嵌入 ZIP，运行时逐文件验证。已有同版本目录时，请先另存。用下列命令验证生成的包。

```powershell
pwsh -NoProfile -File .\Installer\Build.ps1 -Test -Archive .\.build\Release\1.7.0\Aeris-1.7.0-Windows-x64.zip
```

安装测试使用实际 ZIP、临时目录、快捷方式和进程私有的注册表文件，覆盖保留配置、失败回滚、拒绝覆盖外部文件与卸载。生产环境使用当前用户的安装目录和注册表。为兼容旧版的实例隔离与登录设置，内部管道和启动项名称仍沿用预览版命名。

`Check.ps1` 的界面截图输出到 `.build`，安装测试的图片在测试命令提示的目录。需要重做首页动图时，确保 PATH 有 FFmpeg，运行 `pwsh -NoProfile -File .\Source\Media\Render.ps1`。输出在 `.build/Media`，包括静态封面、WebP、无声 MP4 和约 200 MB 的中间视频。加 `-Cover` 可只检查封面。确认截图后再更新 `docs`。

请使用本仓库的构建命令。替换为上游通用二进制、启用其他功能或全工作区编译会改变接口或依赖许可。发布前复查个人路径、第三方声明、干净系统上的配对与恢复，以及包内文件清单。请勿把整个工作目录打包。

## 可选工具

使用本地文件试听时，把自己取得的 `ffmpeg.exe` 和 `ffprobe.exe` 放在 `%USERPROFILE%\tools\ffmpeg\bin`。`Aeris-Video.cmd` 需要同目录下的 `ffplay.exe`。请先连接耳机并保持外放保护开启。视频启动器默认将画面延后 270 毫秒，在不同设备上可能需要调整。

```powershell
.\App\bluecaster.exe --video 270
```

可以把 270 换成 0 到 700 之间的整数。实际延迟受适配器、耳机和播放器影响。
