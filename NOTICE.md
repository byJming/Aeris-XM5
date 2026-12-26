# 版权及第三方组件

Aeris 的桌面界面、公开预览脚本、自绘图形、截图和新增代码按 [MIT](LICENSE) 提供。演示包仅含使用模拟数据的桌面程序及说明和许可，不内置蓝牙组件、编解码器、耳机照片或试听音频。

## BlueCaster

[核心补丁](Source/Aeris-Core.patch)以 [BlueCaster v3.2.0-beta.1](https://github.com/SeiyaFunaokaJP/BlueCaster/blob/c3637d1f645662200b4699cdb5f8833b3dae2eb5/README.md) 为基线，固定提交 `c3637d1f645662200b4699cdb5f8833b3dae2eb5`。原作者为 Seiya Funaoka。上游代码提供 [Apache-2.0 或 MIT](https://github.com/SeiyaFunaokaJP/BlueCaster/blob/c3637d1f645662200b4699cdb5f8833b3dae2eb5/LICENSE) 选项。本项目对涉及的上游源码选用 MIT，保留完整[版权与许可文本](LICENSES/BlueCaster-MIT.txt)。

补丁修改托盘、IPC、连接和静音处理，新增调音控制、场景判断、试听与滤波。它不包含上游二进制资源、子模块或驱动文件。BlueCaster 的名称用于标注来源和兼容性。

## 自行编译的核心

BlueCaster 依赖项各自的条款见[固定版本的第三方说明](https://github.com/SeiyaFunaokaJP/BlueCaster/blob/c3637d1f645662200b4699cdb5f8833b3dae2eb5/THIRD_PARTY_LICENSES.md)。尤其是静态链接的 [BTstack](https://github.com/bluekitchen/btstack/blob/9edb5d82ea6ec4466a393415d65030929330acdf/LICENSE)，其随附许可限制使用、修改和再分发为个人受益和非商业目的，并要求保留相应声明。Aeris 的 MIT 许可不会扩大这些权利。再分发或用于商业项目之前，请自行核对所需授权、编解码器和其他依赖的适用条款。

本地音频片段解码和视频工具可使用用户自行安装的 FFmpeg、FFprobe 和 FFplay。这些外部程序没有打包在本项目中。Sony 和 WH-1000XM5 的名称仅用于说明设备适配目标。
