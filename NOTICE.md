# 许可与第三方组件

Aeris 的桌面窗口、脚本、自绘图形和新增代码使用 [MIT](LICENSE) 许可。内置的 8 秒器乐《微光》是为本项目生成的原创试听片段。耳机示意图由 AI 根据文字描述生成，未使用厂商或零售商产品照片。截图和无声演示使用本项目界面与模拟设备、媒体状态。名称 Sony、WH-1000XM5 和 LDAC 用于说明兼容目标，不代表官方认证或背书。

## 上游与源码

蓝牙核心和驱动助手基于 Seiya Funaoka 的 [BlueCaster v3.2.0-beta.1](https://github.com/SeiyaFunaokaJP/BlueCaster/tree/c3637d1f645662200b4699cdb5f8833b3dae2eb5)，固定提交 `c3637d1f645662200b4699cdb5f8833b3dae2eb5`。上游提供 Apache-2.0 或 MIT 选项，本项目选用 [MIT](LICENSES/BlueCaster-MIT.txt)。

[Aeris 源码库](https://github.com/byJming/Aeris-XM5)包含桌面程序、安装程序和核心补丁。[构建说明](BUILD-notes.md)记录如何取回固定的上游代码和子模块，应用补丁并重新编译。修改包括托盘、首次配对配置、实例隔离、IPC、连接、外放保护、场景判断、试听、滤波及悬浮窗的通知和音量控制。

## Windows 包

**包含 BTstack 的程序仅供个人非商业使用和再分发。** 使用、修改与再分发均受 [BTstack 完整许可](LICENSES/third-party/BTstack-LICENSE.txt) 约束。商业使用需向 BlueKitchen 取得相应许可。Aeris 自有代码的 MIT 许可不改变第三方组件的条款。

- [libldac 许可](LICENSES/third-party/libldac-LICENSE.txt)及 [Sony 的 NOTICE](LICENSES/third-party/libldac-NOTICE.txt) 随包提供。NOTICE 提出产品认证要求。项目未经过 Sony 的 LDAC 认证，尚未确认该要求对免费非商业 Windows 应用的适用方式。参阅 [Sony 说明](https://www.sony.co.jp/en/Products/LDAC/aosp/)。
- [上游第三方组件说明](LICENSES/third-party/THIRD_PARTY_LICENSES.md)和 [Rust 依赖声明](LICENSES/third-party/rust-crates.txt)覆盖上游多个程序及可选功能。仅列入清单不代表该组件随本包分发。实际使用的库保留各自的许可文本，见 `LICENSES/third-party`。
- 本次构建保留 LDAC、SBC 和核心的其他必要依赖。为减少 XM5 以外的编解码依赖，发布物排除 FDK-AAC 和 libopenaptx，保留独立的 aptX Adaptive 实现。本项目只针对 WH-1000XM5 的经典蓝牙播放设计。
- 包内提供调用 Windows 驱动管理接口的助手。Windows 自带的 WinUSB、硬件厂商固件和 FFmpeg 工具不随包分发。部分 Realtek 适配器需要用户在界面中确认，才会由本机从 kernel.org 下载上游固定版本的固件并校验 SHA-256。
