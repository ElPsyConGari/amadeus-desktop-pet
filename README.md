# Amadeus · 红莉栖桌宠

一个以《命运石之门》牧濑红莉栖为主角的非官方 Windows 桌宠，基于 Mate Engine 制作。

**[下载 Windows 试玩版（双击运行）](https://github.com/ElPsyConGari/amadeus-desktop-pet/releases/latest/download/Amadeus-Kurisu-Windows-x64.exe)** · [所有版本](https://github.com/ElPsyConGari/amadeus-desktop-pet/releases)

**作者的实机演示**　[B 站视频一](https://www.bilibili.com/video/BV1H4kHzpEAt/) · [B 站视频二](https://www.bilibili.com/video/BV18J15zREbQ/)

红莉栖会坐在任务栏上，摊开笔记本打字。鼠标停在她身边，她会抬头看一眼，再接着工作。长按头顶可以摸头，轻轻向外拖脸颊，她会眯起一只眼，松手后脸颊回弹。动作菜单里可以让她抱胸、竖拇指或打盹，打盹时轻碰就能叫醒她。

### 怎么玩

1. 在 64 位 Windows 10 或 11 上，下载上面的 EXE，双击打开。首次会从 Mate Engine 官方下载约 **831 MB**，请预留约 **3 GB** 磁盘空间。以后再打开可以离线玩。
2. 看到红莉栖后，**右键点她**打开菜单。试试给她一台笔记本、换上女仆装，或让她抱胸打盹。
3. 想和她打字聊天，可以从任务栏打开启动器，点 **启用本地 AI 聊天**。这会另外下载约 **4.68 GB**。完成后退出并重新启动桌宠，双击角色打开聊天。

如果引擎下载中断，重新打开启动器可以续传。也可以从 [Mate Engine 官方发布页](https://github.com/shinyflvre/Mate-Engine/releases/tag/Public-Release-X3.3.0) 下载 `Public.Release.X3.3.0-HOTFIX-1.zip`，把 ZIP 原样放在启动器旁边，再双击启动器。

<details>
<summary>开发者说明与源码</summary>

### 从哪里读起

| 想了解的互动 | 对应源码 |
| --- | --- |
| 鼠标靠近、点击、摸头与捏脸 | [互动入口](src/AmadeusCompanion.cs) · [脸颊形变](src/ChibiCheekPinch.cs) |
| 打盹、抱胸、竖拇指与动作切换 | [动作](src/ChibiReactions.cs) · [动作与换装菜单](src/ChibiWardrobe.cs) |
| 坐在窗口上、把电脑放在腿上打字 | [窗口落座](src/ChibiWindowPerch.cs) · [打字时抬头](src/ChibiTypingAttention.cs) |
| 怎样验证这些动作 | [鼠标互动检查](probes/SocialProbe.cs) · [连续动作检查](probes/RepeatGestureProbe.cs) |

### 在 Windows 上编译

1. 安装 .NET 9 SDK（本项目验证过 9.0.305），打开 PowerShell。
2. 从 [Mate Engine 官方发布页](https://github.com/shinyflvre/Mate-Engine/releases/tag/Public-Release-X3.3.0) 下载 `Public.Release.X3.3.0-HOTFIX-1.zip`，解压到新的目录。
3. 在本仓库根目录运行下面的命令，把示例路径换成包含 `MateEngineX.exe` 的目录。

```powershell
.\tools\build.ps1 -EngineRoot 'D:\Apps\MateEngine'
```

编译器会检查上游两个程序集的版本指纹，把交互代码和实机检查代码编译为 `AmadeusDesk.dll`。产物位于脚本打印的 `build` 子目录。此模式可验证源码和上游接口，未嵌入角色美术。脚本始终将输出写到仓库内的独立构建目录。

开发者自备配套素材时，可额外指定素材目录和 [Mono.Cecil 0.11.6](https://www.nuget.org/packages/Mono.Cecil/0.11.6) 的 `lib/net40/Mono.Cecil.dll`。此模式会嵌入贴图并生成集成所需的三个程序集。美术目录需包含 `kurisu-complexion.png`、`wardrobe-icons.png`、`desk-props.png`、`expression-icons.png`、`action-icons.png` 和 `expression-marks.png`。

```powershell
.\tools\build.ps1 -EngineRoot 'D:\Apps\MateEngine' -ArtworkDirectory 'D:\Art\Kurisu' -CecilPath 'D:\Dev\Mono.Cecil\lib\net40\Mono.Cecil.dll'
```

### 项目与署名

桌宠引擎来自 Shiny（Johnson Jason）及 Mate Engine 贡献者。本项目在它之上制作了红莉栖的鼠标互动、姿势、道具、换装菜单和测试代码，集成代码按所用版本的上游许可发布。角色与作品权利归原权利人。本项目为非官方同人制作。[Mate Engine](https://github.com/shinyflvre/Mate-Engine) · [许可原文](LICENSE.md)

Windows 启动器使用系统自带的 .NET Framework 4.8。维护者可用 `python tools/package.py --help` 查看打包参数。程序、模型和个人配置保存在 `%LOCALAPPDATA%\AmadeusDesktopPet`。退出桌宠和启动器后可删除该目录卸载，个人设置和聊天记录也会随之删除。

</details>
