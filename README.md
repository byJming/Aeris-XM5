<h1 align="center">Aeris</h1>

<p align="center"><strong>在 Windows 11 上，用 LDAC 连接 Sony WH-1000XM5。</strong><br>
继续用你喜欢的播放器。看电量、调音量、切歌，把鼠标移到屏幕顶端就好。</p>

<p align="center">
  <a href="https://github.com/byJming/Aeris-XM5/releases/download/v1.6.1-preview.1/Aeris-1.6.1-preview.1-Windows-x64.zip"><strong>下载 Windows 11 x64 版 ↓</strong></a>
  　·　<a href="https://github.com/byJming/Aeris-XM5/releases/tag/v1.6.1-preview.1">1.6.1 Preview 1</a>
  　·　<a href="#第一次连接">首次连接</a>
  　·　<a href="BUILD-notes.md">从源码构建</a>
</p>

<picture>
  <source media="(prefers-reduced-motion: reduce)" srcset="docs/edge.png">
  <img alt="Aeris 耳机灵动岛。悬停展开耳机电量和音乐控制，拖动音量、暂停播放，离开后收回屏幕顶端。" src="docs/edge.webp" width="100%">
</picture>

<p align="center"><sub>耳机「灵动岛」 · 公开版界面与模拟播放状态　<a href="https://github.com/byJming/Aeris-XM5/releases/download/v1.6.1-preview.1/Aeris-Edge.mp4">6.8 秒高清演示</a>　·　<a href="docs/edge.png">静态图</a></sub></p>

> [!IMPORTANT]
> **建议使用单独的 USB 蓝牙适配器。** Aeris 通过 WinUSB 独占选中的适配器，原先通过它连接的蓝牙键鼠等设备会断开。切换前请准备有线键鼠或触控板，并先了解[如何恢复 Windows 蓝牙](#恢复-windows-蓝牙)。

## 一条短线，随时控制耳机

默认情况下，耳机连上时，Aeris 会短暂显示型号、电量和音量，随后收成屏幕顶部的一条冰蓝短线。写东西时想暂停音乐，鼠标移到短线上稍停，点一下暂停，再移开。**原来的窗口仍保留键盘焦点。** 耳机断开，短线也随之消失。

- **音量**　拖动滑杆，或把鼠标放在上面滚动滚轮。调的是耳机音量。
- **音乐**　悬停展开或手动唤出时，显示 Windows 当前媒体会话（SMTC）提供的曲名和歌手。可用的播放、暂停和切歌按钮会亮起。没有可用会话时，只显示耳机信息。
- **少打扰**　全屏时会尽量隐藏短线和自动提示。右键托盘图标仍可主动唤出。在[悬浮窗设置](docs/flyout-settings.png)里可以单独关掉顶部贴边、关闭媒体控制，或改为仅手动、完全关闭。

## 用自己的播放器听 LDAC

Aeris 把 Windows 默认输出设备的共享音频送到 XM5。浏览器、音乐软件和本地播放器都可以照常使用，无需导入曲库。打开耳机面板就能看见当前编码、采样率和实际码率。

![耳机面板示例。LDAC、耳机电量、音质模式与外放保护](docs/device.png)

**先用「自适应」听。** 无线环境好时，LDAC 码率最高可达 990 kbps。若声音偶尔断续，试试「稳定优先」。实际码率会随适配器、耳机和无线环境变化，截图中的数值是示例。

**外放保护默认开启。** 耳机连接时，Aeris 会将 Windows 默认输出设备静音，断开或退出后保持静音。需要外放时，先暂停播放、断开耳机，再手动解除 Windows 静音。切换系统输出设备或强制解除静音仍可能漏音。

## 第一次连接

适用于 **Windows 11 x64、Sony WH-1000XM5 和兼容的 USB 蓝牙控制器**。下载包内已有桌面程序、蓝牙核心和驱动助手，无需编译或另装 BlueCaster。

1. [下载 ZIP](https://github.com/byJming/Aeris-XM5/releases/download/v1.6.1-preview.1/Aeris-1.6.1-preview.1-Windows-x64.zip)，**完整解压**到可写的本地目录。以普通用户身份双击 **Aeris.cmd**，也可以打开 `App\bluecaster.exe`。
2. 点 **配对耳机**，选中准备交给 Aeris 的适配器。如果显示「Windows 蓝牙」，先核对设备，再点「使用 WinUSB」并确认管理员授权。切换后重新选中显示「WinUSB」的适配器。已经使用 WinUSB 可跳过切换。
3. 耳机关机后长按电源键，听到配对提示再点 **搜索耳机**。若提示「准备固件」，按提示确认下载，再重新选择适配器。选中自己的 WH-1000XM5，点 **配对并连接**。
4. 看到 **已连接** 和实际码率后，先调低耳机音量，再播放音乐。以后让 Aeris 在托盘运行，耳机开机即可自动回连。按 **Ctrl + Alt + B** 可以连接或断开。

<details>
<summary>配对窗口与常见问题</summary>

![选择 WinUSB 适配器，搜索并配对 WH-1000XM5](docs/pairing.png)

- **搜不到耳机**　确认适配器显示 WinUSB，耳机在配对模式，广播名称为 WH-1000XM5。若提示需重启，可先重新插拔外置适配器。部分型号还需要厂商提供固件。参阅 [BlueCaster 适配器说明](https://seiyafunaokajp.github.io/BlueCaster/zh-CN/setup.html)。
- **已连接却没有声音**　检查 Windows 默认输出设备是否正常，关闭播放器的独占模式。无需寻找名为 Aeris 的系统输出。
- **关闭窗口后仍在播放**　蓝牙核心会留在托盘。单击托盘图标重开窗口，或在设置中选择「退出 Aeris」。
- **未显示曲名**　确认「媒体控制」已开启，播放器支持 SMTC 并有可用会话。部分播放器只提供部分操作。

</details>

<details>
<summary>从 1.4.0 Preview 2 升级</summary>

暂停播放，从托盘退出 Aeris，备份整个原目录。将新包内 `Aeris` 文件夹中的内容复制回原位置，更新程序并保留原有的 `Data`。不要把新文件夹嵌套在旧目录里。如果需要更换路径，先在旧版关闭「开机自启」，再按需在新版开启。

从 1.4.0 Preview 1 的离线演示升级，请使用新的空目录，按首次连接步骤操作。

</details>

## 用一首熟悉的歌，选喜欢的声音

调音默认关闭。想试试不同听感，点 **调音 → 开启自动调音**，先选「自然」。播放熟悉的段落，按住按钮听原声，松开回到当前听感。

![自动调音示例。音乐低音持续偏重时，Aeris 轻微收紧低音](docs/auto.png)

| 自然 | 柔和 | 人声 | 饱满 |
| :--- | :--- | :--- | :--- |
| 先听整体效果 | 让齿音和镲片柔和一些 | 让歌声更清楚 | 给鼓点多一点分量 |

自动调音结合发声应用和声音特征，在低频持续偏重、偏薄或高频偏亮时微调。调音过程不读取歌名。多路声音混在一起或片段太短时，判断可能不准确。喜欢现在的效果，可以在「更多设置」里选择「固定当前听感」。

<details>
<summary>听音室、专业均衡和本地视频</summary>

在 **更多设置 → 听音室** 里，可以用内置的 8 秒器乐《微光》反复试听同一段。试听前先暂停其他播放器，完成后会回到电脑声音。

![听音室，按风格和听感调整](docs/room.png)

在 **专业均衡** 里，可以拖动八段曲线、保存预设或为应用指定场景。

![专业均衡与应用场景](docs/equalizer.png)

普通播放、自动调音和《微光》无需额外工具。自选本地片段需要 FFmpeg 和 FFprobe，视频同步入口 `Aeris-Video.cmd` 另需 FFplay。参阅[可选工具](BUILD-notes.md#可选工具)。

</details>

## 恢复 Windows 蓝牙

**退出或删除 Aeris 不会自动恢复驱动。** 先保留整个目录和 `Data`。暂停播放、断开耳机，打开 **设置 → 配对耳机与恢复 Windows 蓝牙**，选中之前的适配器，点 **恢复 Windows 蓝牙** 并确认。恢复过程中可能将本机配对资料同步回 Windows。确认系统蓝牙可用后，再移除 Aeris。

## 关于此预览版

- 这是独立开发的开源项目。演示和截图由公开版界面配合模拟数据生成。配对、驱动切换请求、取消授权和播放器控制都经过离线模拟验证。公开包尚未完成从切换驱动到耳机出声的实机验证。
- 程序未签名。请在[发布页](https://github.com/byJming/Aeris-XM5/releases/tag/v1.6.1-preview.1)核对 SHA-256。配对资料、设置和日志保存在本机。[反馈问题](https://github.com/byJming/Aeris-XM5/issues)时，请勿上传 `Data`、完整日志或含设备标识的截图。
- Aeris 自有代码按 [MIT](LICENSE) 开源，核心基于 [BlueCaster](https://github.com/SeiyaFunaokaJP/BlueCaster)。**含 BTstack 的程序包仅限个人非商业用途**。本项目未获 Sony 的 LDAC 认证。详见[第三方声明](NOTICE.md)。
