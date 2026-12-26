# 从源码构建 Aeris

只想点开看看，请使用 [Release 中的静音演示包](https://github.com/byJming/Aeris-XM5/releases/tag/v1.4.0-preview.1)。下面的步骤面向开发者，在仓库根目录运行。所有示例均使用 64 位 PowerShell 7 和 Windows 11 x64。

## 一、只编译界面

安装 Visual Studio 2022 或相应 Build Tools 的 .NET 桌面生成工具，包含 MSBuild、Roslyn 和 .NET Framework 4.8。在普通用户权限下运行。

```powershell
pwsh -NoProfile -File .\Build.ps1
pwsh -NoProfile -File .\Check.ps1
```

默认产物为 `.build/Aeris-Demo.exe`。演示以模拟对象替代蓝牙通信、启动管理、音频解码与视频模块。无需 Rust、蓝牙设备或音频文件。Check.ps1 另外运行模拟管道、听感选择、WPF 操作和演示截图回归。截图保存在 `.build/`，只含内存中生成的示例状态。

## 二、构建实机程序

还需 Git、Visual Studio C++ 桌面开发工具、Windows SDK 和上游指定的 Rust 1.100.1 MSVC 工具链。可通过 rustup 管理。首次准备需要联网，可能下载数百 MB 的上游源码、七个子模块、工具链和依赖，请预留数 GB 空间。

```powershell
pwsh -NoProfile -File .\Build.ps1 -Mode Player
pwsh -NoProfile -File .\Build-Core.ps1 -Fetch
```

第一个命令构建 `App/bluecaster.exe`。第二个命令在 `.build/BlueCaster` 获取[上游固定版本](https://github.com/SeiyaFunaokaJP/BlueCaster/blob/c3637d1f645662200b4699cdb5f8833b3dae2eb5/README.md)，验证并应用 `Source/Aeris-Core.patch`，按 Cargo.lock 编译到 `App/bluecaster-core.exe`。脚本不会覆盖已有的同名实机程序，不启动蓝牙或安装驱动。若只在编译阶段失败，保留已应用补丁的目录，直接重试 `.\Build-Core.ps1`。工具链和依赖已缓存时可加 `-Offline`。若获取源码中断或修改了补丁，请换一个全新的工作目录。

**实机限制**

本预览的控制窗口没有首次配对向导。需要熟悉 BlueCaster 的开发者在自己的电脑上准备一个隔离的、已经完成配对的环境。程序从与 `App` 同级的 `Data` 读取本地配置。它要求已完成设置，关闭上游登录启动，启用开发模式和音量混合，且有可用的外放保护设置。连接目标为名称匹配 `WH-1000XM5` 的经典蓝牙配置。音质切换需要 LDAC 手动编码配置。没有现成的本地播放环境时，请使用静音演示。

- 请勿把他人的配对数据复制到自己的电脑，或把配置、日志和设备资料提交到仓库。
- 不要同时运行占用同一适配器的程序。WinUSB 会让所选适配器脱离 Windows 蓝牙管理，请先了解[上游硬件和配置说明](https://seiyafunaokajp.github.io/BlueCaster/setup)。本仓库不提供驱动切换或恢复工具。
- 仅在上述条件满足后通过 `App/bluecaster.exe` 启动。保持外放保护开启，耳机断开后先暂停播放，再决定是否手动解除静音。关闭窗口后蓝牙核心仍在托盘运行。
- 实机版可对电脑当前声音调音。额外的本地片段试听和视频同步需要用户自行安装对应的 FFmpeg 工具到用户目录下的 `tools\ffmpeg\bin`。本项目不附带媒体文件。
- 发布包只提供静音界面。自行构建和使用核心前请阅读[第三方许可](NOTICE.md)。

## 三、离线验证场景识别

准备好已应用补丁的源码后，在对应 Rust 工具链环境中运行。

```powershell
pwsh -NoProfile -File .\Source\Tests\Measure-Detection.ps1 -Engine .\.build\BlueCaster
```

这个脚本直接编译采样器和场景判断代码。32 组测试在内存中合成音频特征所需的信号，模拟播放器、浏览器、多人声源、停顿和噪声。没有真实播放或录音。输出的秒数是测试输入窗口，不能用测试通过率推算真实曲库的识别率或个人听感。
