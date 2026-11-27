# MyControllerCompanion

**让不支持手柄的 PC 游戏也能用手柄玩。**

Windows 10 / 11 · .NET 10 · v1.10.2 · [更新记录](CHANGELOG.md)

![主界面](docs/screenshot.png)

MyControllerCompanion 常驻托盘，读取 Xbox 手柄的按键和摇杆，转成键盘、鼠标动作发给系统。游戏不需要内置手柄支持，认键盘就能玩。

映射按前台进程、窗口标题、桌面、全屏逐级匹配，换窗口时自动换配置。右侧映射图同步画出每个按钮最终按下的键。

## 特性

- **不挑游戏**：走键盘注入，认键盘的游戏也能玩。
- **不抢手柄**：手柄只读不拦，游戏自带的输入照常生效。
- **自动切换**：桌面、浏览器、每个游戏各一套配置，换窗口即换。
- **边调边看**：映射图实时高亮按下的按钮、扳机行程和摇杆方向。
- **一键启动**：配置跑过一次就记住 exe 路径，之后没启动时旁边多出「启动应用」，点一下直接开游戏。
- **免安装**：解压到任意目录双击即用，配置跟着 exe 走，拷走文件夹就是同一套设置。

## 快速开始

1. 两种拿法：下载 Releases 里的压缩包，解压后双击 `MyControllerCompanion.exe`；或者从源码构建（见文末），产物同样能直接运行。程序常驻托盘，关窗口只是收起。
2. 把游戏 exe 拖进左侧列表，或点「选窗口…」从已打开的窗口里挑一个。
3. 选中配置，在右侧填键位。点框右边的 `✋` 捕一个键；点「捕获一个」可按顺序一路按下去，松手自动跳下一格。
4. 切回游戏。标题栏出现配置名，说明已经生效。

## 匹配规则

前台窗口按顺序匹配，取第一个命中的配置。

| 顺序 | 匹配方式 | 说明 |
|---|---|---|
| 1 | 指定进程 | 普通游戏。进程名支持 `*` 通配，`,` `;` 分隔多个 |
| 2 | 指定窗口 | 同一进程多窗口，或 Unity 这类通用内核。只填窗口标题，进程名可留空 |
| 3 | 本程序窗口 | 只发鼠标、不发键盘，按键不会漏进正在编辑的输入框 |
| 4 | 桌面 | 真桌面，以及没有专门配置的普通窗口 |
| 5 | 任意全屏 | 窗口铺满整块显示器。最大化窗口不算 |

- 桌面配置覆盖所有普通窗口，浏览器、资源管理器也会命中。只想让手柄管游戏时，给常用程序配一条「指定进程」，勾上「不注入」。
- 「不注入」的配置不发任何键，也不回退到桌面配置。「已禁用」的配置同样只透传。
- 「指定进程」的配置可以再填窗口名，限定同一进程的不同窗口。

## 键位语法

动作写在键位框里：

| 写法 | 含义 |
|---|---|
| `Space` | 单键 |
| `J+K` | 组合键，同时按下，松开逆序 |
| `[seq]A+B` | 顺序按：按住 A，点一下 B |
| `[seq]Alt+Tab(pulse:3,2s)` | 按住 Alt 不放，每 2 秒点一次 Tab，共 3 次（慢慢翻窗口） |
| `A(pulse:0)` | 按住时连发 |
| `A+B(pulse:3,2s)` | 按住 A，每 2 秒点一次 B，共 3 次 |
| `MouseLeft` `MouseRight` `MouseMiddle` `MouseX1` `MouseX2` | 鼠标左键、右键、中键、后退、前进 |
| `WheelUp` `WheelDown` | 滚轮上、下 |
| `SetEnable` `SetDisable` `TriggerEnable` | 启用、禁用、切换当前配置 |
| `TogglePause`（`暂停`） | 停掉 / 恢复全部映射注入，等同顶栏「全局暂停注入」；暂停时这个键也能按回来。切换时屏幕上方闪一条提示（琥珀色=已暂停，绿色=已恢复） |
| `Pass`（`透传`）、留空 | 这个按钮不注入，手柄信号原样给游戏 |

另外可以配一个**按住式组合键**：配置表里的「全局开关组合键」填 `Start+Back@1`，就是菜单键和视图键同时按住 1 秒后切换一次全局开关（停 / 恢复全部注入）。写法是 `按键+按键@秒`，`@` 后面也认 `500ms`、`0.3` 这种，中文输入法打出的全角 `＠＋１` 也认；松开任意一个键就重置计时，一直按住也只触发一次。它按时长触发，不会像单键那样被误碰。组合键里的两个键各自的映射照常生效。

这个框只收「按键+按键@秒」，填动作名（如 `TogglePause`）无效，填错会标红。它是个全局设置：只在**桌面**配置里填一次就对所有配置生效，不用每条都填。

想按住手柄慢慢翻窗口，用 `[seq]Alt+Tab(pulse:3,2s)`：**按下时 Alt 就按住不放**，Tab 每 2 秒点一次，松开手柄才松开 Alt，所以切换器会一直停在屏幕上；`pulse:3` 是翻 3 次，想一直翻就写大一点。

键名：`A`–`Z`、`0`–`9`、`Esc` `Tab` `Enter` `Space` `Backspace` `Up` `Down` `ArrowLeft` `ArrowRight` `Ctrl` `Alt` `Shift` `LShift` `RShift` `Menu`，小键盘 `Num0`–`Num9` `NumDot` `NumDiv` `NumMul` `NumSub` `NumAdd` `NumLock`。

按钮名：`A` `B` `X` `Y` `LB` `RB` `LT` `RT` `Start` `Back` `L3` `R3` `Guide` `DUp` `DDown` `DLeft` `DRight`。`L3` / `R3` 是摇杆按下，`Guide` 是中间的 Xbox 键。

注意：`Left` / `Right` 是左右 Shift 的旧写法，方向键写 `ArrowLeft` / `ArrowRight`。

## 摇杆与鼠标

- 每根摇杆选一个作用：无、鼠标、滚轮、移动（WASD、方向键、两者）。选「鼠标」时出现模式和速度。
- 鼠标模式分两种：触摸板（相对移动）、绝对定位（手柄光标，可调准星范围和平滑）。
- 十字键作用单独设置：无、WASD、方向键、两者、自定义。「自定义」才启用四行单独映射。
- 死区 0–0.6，鼠标速度 100–3000 像素/秒，滚轮 1–20 格/秒。滑块与数值框同步。
- `LT` / `RT` 按下即触发，`L3` / `R3` 单独映射。

## 映射图

![映射图](docs/map.png)

上半是键盘，只画会被按下的键。同色键块加虚线分组，表示这些键由同一个按钮按出。

每个键块有一条同色连线，连到手柄上的对应按钮。`[seq]` 和 `pulse` 只连最后一个键，前面的键标在连线旁。

图例按左手、中央、右手分组，圆点颜色与图上一致。`SetEnable` 这类不注入按键的特殊动作也进图例，只是没有键盘连线。

手柄按下时，按钮套一圈深色环，扳机按行程从底部填充，十字键点亮方向，摇杆画出跟随推杆的小圆点。

并列显示下，拖分隔条中间的 `▶` 收起映射图，窗口随之变窄。单视图用顶部标签切换。

## 界面速览

| 位置 | 内容 |
|---|---|
| 左侧列表 | 配置、匹配方式、状态。`▶` 是当前生效，`▷` 是上一次，状态每秒刷新 |
| 顶部工具条 | 视图切换、开机自启动、全局暂停注入与红绿灯 |
| 右侧编辑区 | 显示名、匹配方式、进程名（带「选窗口…」）、程序路径与「启动应用」、窗口名、参数 |
| 底部 | 最近 10 条状态变化，固定显示 3 行，列宽可拖。右下角是手柄连接灯 |
| 托盘图标 | 双击打开窗口，右键暂停、退出。重复启动会唤出已有窗口 |
| 标题栏 | 当前配置、手柄连接、前台窗口 |

## 常见问题

**按了没反应。** 先看顶部「全局暂停注入」是否勾上，再看日志里有没有 `inject` 行，最后对照映射图确认按钮确实映射了键。

**游戏本来支持手柄，会冲突吗？** 不会。本程序只额外发键，从不拦截手柄。两套输入打架时，把配置改成「不注入」。

**全屏游戏没切过去。** 最大化窗口不算全屏。某些启动器用假全屏，给它们单独配一条「指定进程」。浏览器按 F11 会命中全屏配置，不想接管就取消「启用」。

**`Guide` / `Menu` 没反应。** `Guide` 需要驱动暴露 `XInputGetStateEx`（序号 100）。`Menu` 发的是键盘右侧菜单键，资源管理器能弹出右键菜单，游戏基本不认。

**用 `[seq]Alt+Tab(pulse:N,2s)` 切换器一闪而过。** 已修：Win11 的任务切换器是 explorer 的 XAML 岛窗口（`XamlExplorerHostIslandWindow`），铺满屏幕会被当成「全屏应用」，一按 Alt+Tab 就切配置、切配置就松键，Alt 一松切换器就关了。现在这类 shell 遮罩不参与匹配，按住期间配置不切换。

**`Guide` 没反应。** 它需要驱动暴露 `XInputGetStateEx`（序号 100）。蓝牙连接下分享键（`0x0800`）同理可能读不到，那颗键没有单独一行，想用它当开关请用「全局开关组合键」。

**暂停 / 恢复的提示没出现。** 提示是一条置顶的分层窗口，独占全屏（关了「全屏优化」）的游戏会绕过桌面合成，画不上去；无边框窗口或窗口化就正常。

**能同时开两个吗？** 同一个游戏只留一个。托盘模式和 sidecar 同时开会注入两份，按键触发两次。

**开机自启没反应。** 自启时主窗会以最小化方式出现在任务栏（不弹窗、不占屏幕），点任务栏按钮或双击托盘图标都能打开。如果连任务栏按钮都没有，跑一次 `MyControllerCompanion.exe --autostart-report`：它会列出注册表里的自启命令、目标 exe 是否还在、系统有没有把它禁用、当前有没有实例在跑。

## 文件位置

| 内容 | 位置 |
|---|---|
| 配置 | exe 同目录 `profiles.json`。目录不可写时才存到 `%APPDATA%\MyControllerCompanion` |
| 设置 | 同目录 `settings.json` |
| 日志 | 同目录 `MyControllerCompanion.log`。配置读坏时另有 `profiles.json.error.log` |
| 映射图导出 | `MyControllerCompanion.exe --selftest D:\out\maps`，每条配置一张 PNG |

## sidecar 模式

把 `dist\sidecar` 里的文件放进游戏目录。首次运行生成 `MyControllerCompanion.ini`，改完重开生效，运行状态写进 `MyControllerCompanion.log`。

- `GameExe` 填了会盯住游戏进程：启动记一条 `game detected`，游戏退出后自动退出。留空则常驻。
- 只在命中的配置位于前台时注入，切走会松开所有按下的键。
- `[General]` 常用字段：`ProcessName` `WindowTitle` `MatchMode` `Enabled` `NoInject` `GameExe` `Deadzone` `LeftStick` `RightStick` `MouseSpeed` `WheelSpeed`。`[Buttons]` 段按按钮名写动作，如 `A = Space`、`Y = Pass`。其余字段见 ini 注释，启动日志会打印解析结果。

## 从源码构建

需要 .NET 10 SDK。

```powershell
scripts\build.cmd                               # 编译 Release，产物在 src\MyControllerCompanion.Tray\bin\Release\net10.0-windows\
scripts\pack.cmd                                # 再打一个 dist\MyControllerCompanion-<版本>-win-x64.zip，可直接发 Releases

MyControllerCompanion.exe --test all            # 分组自检：ui / map / input / env

# 重新生成本页配图（用 docs\demo-profiles.json 里的演示配置，免得混进真实配置）
$env:MYCONTROLLERCOMPANION_STORE = "docs\demo-profiles.json"
MyControllerCompanion.exe --screenshot docs     # 输出 screenshot.png / map.png
```

自检会改配置，跑之前把 `MYCONTROLLERCOMPANION_STORE` 指向临时文件，别写真实 `profiles.json`。版本号只在 `Directory.Build.props` 的 `<Version>` 写一次，exe 文件属性、启动日志首行 `ver=…`、`--autostart-report` 都跟它走。想知道暂停提示到底有没有盖在最上层，跑 `MyControllerCompanion.exe --osd-test`：屏幕上闪两条，同时把合成截图存到临时目录。

`src\MyControllerCompanion.Probe` 是手柄原始报文探针：XInput 读不到的键（比如分享键）可以双击它看 HID 报文里到底有没有这一位。

## 许可证

[MIT](LICENSE)
