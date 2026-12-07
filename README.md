# Amadeus  牧濑红莉栖桌宠

基于开源项目 Mate Engine 做的。有些地方按自己的喜好做了一些修改

声明：本项目为非盈利同人作品，纯为爱发电做着玩的，仅爱好者交流使用，不用于商业用途。《命运石之门》及牧濑红莉栖相关版权归原作者 / 版权方所有。

**[下载 Windows 试玩版（双击运行）](https://github.com/ElPsyConGari/amadeus-desktop-pet/releases/latest/download/Amadeus-Kurisu-Windows-x64.exe)** · [所有版本](https://github.com/ElPsyConGari/amadeus-desktop-pet/releases)

**[下载安卓版 APK](https://github.com/ElPsyConGari/amadeus-desktop-pet/releases/latest/download/Amadeus-Kurisu-Android.apk)**。安装后可以直接玩。想让她待在其他应用上方，可以在「设置」里调整大小，再点「桌面悬浮」。

**实机演示视频**　[B 站视频一](https://www.bilibili.com/video/BV1H4kHzpEAt/) · [B 站视频二](https://www.bilibili.com/video/BV18J15zREbQ/)


### 介绍
好像也没啥介绍的，就一些普通的互动，表情动作，还有换装，四肢可以移动，具体见演示视频

如果你没准备看源码啥的，只想试用一下这个桌宠

那下载上面的 Windows 试玩版，双击运行即可，不需要下载源码或配置开发环境。首次启动会自动下载所需的引擎资源（约 831 MB），等待初始化完成就可以使用了。
> 首次启动提示“远程主机强迫关闭了一个现有的连接”时，可以请朋友把[官方引擎 ZIP（约 831 MB）](https://github.com/shinyflvre/Mate-Engine/releases/download/Public-Release-X3.3.0/Public.Release.X3.3.0-HOTFIX-1.zip) 发给你，保留原名、不用解压，和试玩版 EXE 放在同一个文件夹，再双击 EXE 就能离线启动。

。。。要对互动功能作说明吗。。。

鼠标左键点桌宠是互动，右键可以打开菜单，大概这样，再右键一下就可以关掉菜单了

各种按钮的功能，就自己看看吧

然后如果你要退出桌宠：（以防有人不太懂，还是做一下说明）

1.点击 Windows 任务栏右下角的隐藏图标箭头（输入法左边那个小箭头），找到桌宠启动器图标（Mate Engine），右键选择退出（最下面那行字）

2.右键桌宠-三个点-设置-点右上角那个叉

之后准备加上对话功能，现在暂时还没搞这方面

### 其他说明

**本地 AI 聊天**

如果你在任务栏的启动器中找到「启用本地 AI 聊天」，它会提示你下载所需资源（约 4.68 GB）。
但这个我还没做好，别下，目前角色设定和对话体验都不太行。
后续有时间会慢慢折腾和完善，等做得像样一点再开放orz。


**下载问题**

如果首次启动时引擎下载中断，重新打开启动器即可继续下载。

如果一直下载失败，也可以尝试手动下载：Mate Engine 官方发布页 中的 Public.Release.X3.3.0-HOTFIX-1.zip。下载后不用解压，直接放在启动器旁边，再双击启动器即可。

### 代码

下面列出了一些主要功能对应的源码，想了解具体实现的话可以直接查看。
| 想了解的互动 | 对应源码 |
| --- | --- |
| 鼠标靠近、点击、摸头与捏脸 | [互动入口](src/AmadeusCompanion.cs) · [脸颊形变](src/ChibiCheekPinch.cs) |
| 打盹、抱胸、竖拇指与动作切换 | [动作](src/ChibiReactions.cs) · [动作与换装菜单](src/ChibiWardrobe.cs) |
| 坐在窗口上、把电脑放在腿上打字 | [窗口落座](src/ChibiWindowPerch.cs) · [打字时抬头](src/ChibiTypingAttention.cs) |
| 怎样验证这些动作 | [鼠标互动检查](probes/SocialProbe.cs) · [连续动作检查](probes/RepeatGestureProbe.cs) |

### 在 Windows 上编译

1.安装 .NET 9 SDK（本项目使用 9.0.305 进行过验证），然后打开 PowerShell。

2.从 Mate Engine 官方发布页 下载 Public.Release.X3.3.0-HOTFIX-1.zip，解压到一个单独的目录。

3.在本仓库根目录运行下面的命令，将示例路径替换为实际的引擎目录（即包含 MateEngineX.exe 的目录）。

.\tools\build.ps1 -EngineRoot 'D:\Apps\MateEngine'

运行脚本后，会先检查上游两个程序集的版本指纹。检查通过后，将交互代码和实机检查代码编译为 AmadeusDesk.dll。编译产物位于脚本输出的 build 子目录中。

这种编译方式主要用于验证源码和上游接口，不会嵌入角色美术素材。脚本会将所有输出写入仓库内独立的构建目录。

如果有配套的美术素材，还可以指定素材目录，以及 Mono.Cecil 0.11.6 中的 lib/net40/Mono.Cecil.dll，进行完整的集成编译：

.\tools\build.ps1 -EngineRoot 'D:\Apps\MateEngine' -ArtworkDirectory 'D:\Art\Kurisu' -CecilPath 'D:\Dev\Mono.Cecil\lib\net40\Mono.Cecil.dll'

美术素材目录需要包含以下文件：

kurisu-complexion.png

wardrobe-icons.png

desk-props.png

expression-icons.png

action-icons.png

expression-marks.png

这种方式会将贴图嵌入，并生成集成所需的三个程序集。

### 项目与署名

桌宠引擎来自 Shiny（Johnson Jason）及 Mate Engine 贡献者。本项目在它之上制作了红莉栖的鼠标互动、姿势、道具、换装菜单和测试代码，集成代码按所用版本的上游许可发布。角色与作品权利归原权利人。本项目为非官方同人制作。[Mate Engine](https://github.com/shinyflvre/Mate-Engine) · [许可原文](LICENSE.md)

Windows 启动器使用系统自带的 .NET Framework 4.8。维护者可用 `python tools/package.py --help` 查看打包参数。程序、模型和个人配置保存在 `%LOCALAPPDATA%\AmadeusDesktopPet`。退出桌宠和启动器后可删除该目录卸载，个人设置和聊天记录也会随之删除。

（以下是碎碎念）
个人很喜欢命运石之门的牧濑红莉栖，为数不多喜欢的女角色，为此做了这个桌宠。
其实本来准备做成类似于amadeus那样稍微成熟点的形象，，，但没找到合适的建模，就整了个q版的，建模比较粗糙，期末周过完了慢慢优化吧
可能做的还很不成熟，希望可以得到一些评价和建议。。。
（结束）

</details>
