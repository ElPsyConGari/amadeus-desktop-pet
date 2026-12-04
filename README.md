# Amadeus · 红莉栖桌宠

一个以《命运石之门》牧濑红莉栖为主角的非官方 Windows 桌宠，基于 Mate Engine 制作。

**作者的实机演示**　[B 站视频一](https://www.bilibili.com/video/BV1H4kHzpEAt/) · [B 站视频二](https://www.bilibili.com/video/BV18J15zREbQ/)

红莉栖会坐在任务栏上，摊开笔记本打字。鼠标停在她身边，她会抬头看一眼，再接着工作。长按头顶可以摸头，轻轻向外拖脸颊，她会眯起一只眼，松手后脸颊回弹。动作菜单里可以让她抱胸、竖拇指或打盹，打盹时轻碰就能叫醒她。

### 这版能体验什么

视频演示的是作者电脑上的完整桌宠。本仓库是供开发者阅读和编译的 **C# 源码预览**。角色 VRM、换装网格、专用表情贴图及菜单图集由完整桌宠另行使用。要复现视频里的效果，需要对应的模型、骨骼、表情与贴图。仅下载本仓库无法启动视频里的红莉栖。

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
