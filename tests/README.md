# hooto 测试与实测依据

先按[构建说明](../README.md#build)还原依赖并运行自动化测试。日常回归用 [hooto.Tests](./hooto.Tests/)，用例以替身接收发键和输入法命令。以下独立检查程序不会随 `dotnet test` 启动。

<a id="core-boundary"></a>

## 检查模块边界

正常运行 `dotnet test hooto.slnx -c Release --no-restore` 时，测试构建按以下范围编译同一份源码。边界检查在测试用例运行前完成，检查用的程序集不进入发布包。

| 检查 | 参与编译的应用模块 | 能发现的问题 |
|---|---|---|
| [CoreBoundary](./CoreBoundary/CoreBoundary.csproj) | 仅 Core，使用普通 `net10.0` | 核心引用了外围模块、WinForms 或第三方库 |
| [CheckDriverBoundaries](./hooto.Tests/hooto.Tests.csproj) 第一步 | Core、Audio、Runtime | 控制器或日志开始依赖具体输入驱动、窗口或桌面装配代码 |
| 同一检查第二步 | 上述模块加 Input | 输入驱动开始直接引用 Windows 模块或桌面装配代码 |

遇到编译错误时，先查[驱动接口的归属](../ARCHITECTURE.md#drivers)。如果需要具体键盘或录音窗，把实现从桌面入口传入。直接引用整个桌面程序集会让检查失效。

独立编译不能判断职责是否放对，也挡不住 .NET 自带的 HTTP 或文件访问。评审时对照[模块边界](../ARCHITECTURE.md#boundaries)检查新增依赖。发现核心需要外部数据时，优先由外层读取，再把结果传给核心。

## 按改动找回归用例

| 改动 | 自动化检查 | 还要核对 |
|---|---|---|
| 键盘或鼠标手势 | [DesktopTests](./hooto.Tests/DesktopTests.cs) 核对右 Ctrl 短脉冲与轻按边界。[MouseControlTests](./hooto.Tests/MouseControlTests.cs) 核对键鼠重叠按住时的最后一次松手 | G6 映射右 Ctrl 走键盘路径。原生鼠标绑定需另试选定键的拦截、滚动和解绑恢复 |
| 调整控制器和输入法的交接 | [DesktopWiringTests](./hooto.Tests/DesktopWiringTests.cs)、[ControllerTests](./hooto.Tests/ControllerTests.cs) 与 [InputDriverTests](./hooto.Tests/InputDriverTests.cs) | 分清命令返回、开录就绪和本轮结束。故障后重开时核对旧轮释放和错误记录 |

## 检查安装包自动更新

[UpdateTests](./hooto.Tests/UpdateTests.cs)覆盖版本判断、下载源切换、安装包 ECDSA 与 SHA-256 签名校验、空闲判定和回滚逻辑。在 Windows 上另运行 `dotnet run --project tests/UpdateCheck/UpdateCheck.csproj -c Release`，用隔离的测试进程验证升级成功确认、安装或启动失败自动恢复旧版和交接时恢复听写取消升级。测试使用自己的临时目录和环境变量，不触碰真实安装目录、`AppData\Local\hooto` 或真实注册表，也不需要麦克风或输入法。

## 按问题选择实机检查

在 Windows x64 的项目根目录运行。先退出日常使用的 hooto，避免两个程序同时响应快捷键。需要输入法时只运行本次选定的一款，使用右 Alt 切换听写。点击开始后让测试框保持前台，别切换到真实对话。

| 要验证什么 | PowerShell 命令 | 观察结果 |
|---|---|---|
| 默认麦克风与停顿判断 | `dotnet run --project tests/MicCheck -c Release` | 按提示说两句，中间停两秒。说完安静五秒后结束。使用模拟输入法，不发键、不保存声音 |
| 鼠标活动与右 Ctrl 重说手势 | `dotnet run --project tests/LiveCheck -c Release -- controls` | 移动鼠标，轻按右 Ctrl、快速双击、再轻按。应模拟开启两轮后关闭，不开麦、不发键。此项不检查鼠标按键绑定 |
| 通用模式窗口订阅 | `dotnet run --project tests/LiveCheck -c Release -- inspect` | 输出 `Window baseline captured` 和 `Observation detached`，不启动录音 |
| 录音窗发现和跟踪 | `dotnet run --project tests/LiveCheck -c Release -- window-check` | 用另一进程的屏幕外测试窗验证首次发现、复用、重建、干扰窗口、移动缩放、裁剪还原和隐藏。五轮均须匹配测试窗，不开麦、不发键 |
| 连续听写 | `dotnet run --project tests/LiveCheck -c Release -- universal` | 两轮正常停录，各回车一次。第三轮就绪后退出 |
| Hex 原生回车 | `dotnet run --project tests/LiveCheck -c Release -- hex` | 原生 YOLO 开启时，一句出字、一次回车，下一轮就绪后退出 |
| 真实托盘与退出菜单 | `dotnet run --project tests/LiveCheck -c Release -- tray` | 先关闭启动即听写，否则检查以退出码 3 跳过。检查托盘图标、菜单绑定和正常退出 |

[LiveCheck](./LiveCheck/Program.cs) 的听写检查会实际操作输入法。它按每句一次回车判断 `pass`。验证 Hex 关闭 YOLO 时，另看测试框是否出字、日志是否为 `enters=0`，并核对续录和退出。该对照不能用 `pass` 判断。切换 YOLO 由测试者在 Hex 中完成。

## 实测记录

以下是 2026-12-29 在 Windows x64 上的样本。时间只描述这些轮次。测试框记录长度和按键，未检查识别正文、首字完整性或长时间稳定性。其余场景见[产品验收边界](../PRODUCT.md#acceptance)。

<a id="timing"></a>

### 停录、上屏与结束

[事件回放](./hooto.Tests/ProbeReplayTests.cs)以下表为输入。把请求停录的时刻记为 0，单位为毫秒。第一列时间表示看到文字，第二列表示输入法结束。两者之间不能提前开下一轮。

| 输入法 | 上屏 | 结束 | 观察 |
|---|---:|---:|---|
| 网易叭哥说 1.3.3 | 807 | 2484 | 上屏后又过 1677 毫秒录音窗才隐藏。等待隐藏后发出一次 Enter |
| Hex 2451，原生 YOLO 开 | 288 | 389 | 观察到处理中，原生回车一次 |
| Hex 2451，原生 YOLO 关 | 105 | 118 | 未采样到处理中，原生回车零次 |

该组实验使用固定时间停录，不经过人声检测。叭哥说按 Esc 后约 1209 毫秒才确认窗口隐藏。Hex 两轮均用热键开始、命令停录，最终空闲且待处理任务为零。取消后再开、再次取消均未增加字符或回车。轮询可能错过 `transcribing`。

Hex 2443 与 2451 的发现文件用字符串 `"2"` 表示接口版本，控制回复用数字 `6`。2451 上默认的 `JsonContent.Create` 请求返回 HTTP 400，预先序列化 UTF-8 字节并指定 `application/json` 后成功。未单独区分请求头和传输方式的影响。现行协议见[输入法适配](../ARCHITECTURE.md#hex-模式)。

### 连续听写

叭哥说 1.3.3、通用 YOLO 开启、停顿五秒。下表从点击开始计时，单位为毫秒。

| 轮次 | 就绪 | 停录 | 上屏 | 收到 Enter | 下一轮就绪 |
|---|---:|---:|---:|---:|---:|
| 1 | 390 | 7841 | 8726 | 10412 | 10510 |
| 2 | 10510 | 22305 | 23191 | 24863 | 24961 |

两次上屏到 Enter 分别经过 1686 和 1672 毫秒，回车后均用 98 毫秒再开。第三轮在 24964 毫秒发出 Esc，26221 毫秒回到关闭状态，未出现第三次回车。

<a id="audio"></a>

### 麦克风

[MicCheck](./MicCheck/Program.cs) 接入默认麦克风后，258 毫秒完成首帧推理，260 毫秒模拟输入法就绪，11836 毫秒请求停录，11864 毫秒释放设备和推理会话。

## 人声检测回归样本

[speech.wav](./hooto.Tests/Fixtures/speech.wav) 由本项目自行合成，采用项目的 [MIT 许可](../LICENSE)。样本不含录音或第三方语音素材，仅供测试，不随桌面程序分发。

样本为 16 kHz、16 位单声道 PCM。通过叠加谐波、改变基频和共振峰来模拟连续音节，前后留有静音。它用于检查人声检测的起止边界，不能衡量真实语音的识别准确率。

使用 Silero VAD 6.3，每帧 512 个采样点，阈值为 0.5。Python ONNX Runtime 1.20.1 CPU 和 C# 1.32.0 CPU 均在第 4 帧进入人声、第 60 帧离开。[音频回归测试](./hooto.Tests/AudioTests.cs)核对静音、这两帧的概率及重置结果。
