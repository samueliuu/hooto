# hooto · Windows 架构设计

[产品定位](./POSITIONING.md) · [产品决定 D01–D23](./PRODUCT.md) · [模块边界](#boundaries) · [驱动依赖方向](#drivers) · [验收顺序](#check)

**桌面版已接入托盘、全局快捷键、键鼠活动、麦克风、人声检测和两种输入法。** 用户决定何时开启和关闭。hooto 按人使用输入法的顺序，安排开始、结束、回车和取消。输入法负责听写和上屏，应用决定回车的含义。

托盘和控制中心在同一进程中运行。控制中心统一判定停顿和收尾时机，两种输入法各自报告状态。**每轮结束时，分别决定是否由 hooto 按回车、是否开启下一轮。** 例如取消重说时，跳过回车，继续收音。

## 1. 一张图看全局

下图的箭头表示运行时传递的事件和命令。代码能引用哪些模块，见[模块边界](#boundaries)。

```mermaid
flowchart LR
    U[托盘与键鼠] -->|用户操作| C[流程控制中心]
    V[人声检测] -->|人声起止| C
    T[时钟] -->|到期| C
    C -->|状态与提示| U
    C -->|开始、结束、取消| I[选定的输入法适配器]
    I -->|就绪、结束、异常| C
    I --> G[通用 · 右 Alt / Esc / Enter]
    I --> H[Hex · 热键启动 / 本地命令停录]
```

| 人原来的操作 | 谁决定时机 | 通用输入法 | Hex |
|---|---|---|---|
| 第一次右 Alt | 开启或上一轮结束后，控制中心请求开始 | 按一次，观察录音窗出现 | 确认 Hex 空闲，走原生听写快捷键 |
| 第二次右 Alt | 有人说过话，静音时间已到 | 按一次，等录音窗隐藏 | 控制中心要求结束，适配器发 `stop` |
| Enter | 正常收尾后，按该模式的回车规则处理 | 由 hooto 按需按一次 | 只由 Hex 自己处理 |
| Esc | 收音中用户要求重说或停止 | 代按一次。用户亲自按下时不重复 | 只对本轮未提交的听写发 `cancel` |

停录以后用户亲自按 Esc，hooto 不拦截。取消能力遵循 [D10](./PRODUCT.md)。一次只用一个输入法，按选定模式工作。不引入目标应用名单、输入框扫描、剪贴板读写、文本撤销、发送确认或补发。

## 2. 开发时从哪里找

采用 **C#、.NET 10、Windows Forms**。首发验证目标为 Windows 11 x64。桌面程序以一个 WinExe 发布。下表的路径相对于 `src/hooto/`。

| 路径 | 唯一职责 | 改什么时来这里 |
|---|---|---|
| [Program.cs](./src/hooto/Program.cs) | 单实例、创建 UI 上下文、启动托盘消息循环 | 进程生命周期 |
| [DesktopController.cs](./src/hooto/DesktopController.cs) | 在桌面入口连接控制器、驱动、键盘、窗口、麦克风和故障日志 | 更换具体实现或接入实机检查 |
| [Core/Contract.cs](./src/hooto/Core/Contract.cs) | 定义事件、偏好、动作和状态快照 | 模块之间传递什么 |
| [Core/Session.cs](./src/hooto/Core/Session.cs) | 消费事件，拥有运行状态，产生下一步动作 | 收音、重说、关闭、切换、故障 |
| [Core/Turn.cs](./src/hooto/Core/Turn.cs) | 单轮说话记录、截止时刻、结束原因、一次性动作 | 静音和回车判定 |
| [Runtime/Controller.cs](./src/hooto/Runtime/Controller.cs) | 串行调度核心，执行动作并投递结果 | 时间、取消、异步回调顺序 |
| [Input/InputDriver.cs](./src/hooto/Input/InputDriver.cs) · [HexClient.cs](./src/hooto/Input/HexClient.cs) | 两种模式共用一轮操作和观察流程。Hex 本机协议独立处理 | 输入法开停、取消、回车与状态 |
| [Windows/WindowsKeys.cs](./src/hooto/Windows/WindowsKeys.cs) · [RecordingWindow.cs](./src/hooto/Windows/RecordingWindow.cs) · [WindowSurvey.cs](./src/hooto/Windows/WindowSurvey.cs) · [BubbleDiscovery.cs](./src/hooto/Windows/BubbleDiscovery.cs) | 发键、枚举窗口、选择和跟踪本轮录音窗 | Windows 接口 |
| [Windows/RawInputWindow.cs](./src/hooto/Windows/RawInputWindow.cs) · [MouseControlHook.cs](./src/hooto/Windows/MouseControlHook.cs) | 识别键盘和鼠标控制手势，合并键鼠活动 | 全局输入 |
| [Audio/VoiceMonitor.cs](./src/hooto/Audio/VoiceMonitor.cs) · [SileroVad.cs](./src/hooto/Audio/SileroVad.cs) | 麦克风采集、Silero 推理、报告人声变化 | 人声判定 |
| [Tray/TrayApp.cs](./src/hooto/Tray/TrayApp.cs) · [Face.cs](./src/hooto/Tray/Face.cs) · [TrayMenu.cs](./src/hooto/Tray/TrayMenu.cs) | 图标动画、鼠标、菜单和提示音 | 桌面交互见 D18 |
| [Glow/GlowHost.cs](./src/hooto/Glow/GlowHost.cs) · [GlowMotion.cs](./src/hooto/Glow/GlowMotion.cs) | 独立渲染线程按托盘状态显示光效，只读取现有音频流的人声强度。两种样式共用听写时钟和音量平滑，切换样式或临时隐藏后沿用原进度。待机预热硬件层，关闭光效或完成顶部交接时释放全屏层 | [听写光效](./PRODUCT.md#听写光效) |
| [WaveOutput.cs](./src/hooto/Glow/WaveOutput.cs) · [SoftwareWave.cs](./src/hooto/Glow/SoftwareWave.cs) · [Beacon.cs](./src/hooto/Glow/Beacon.cs) | 波浪优先用 D3D11 硬件渲染，目标 60 帧/秒。着色器源码 `Glow/Entrance.hlsl` 在开发时编译为 `vs_4_0`/`ps_4_0` 字节码嵌入程序，运行时只依赖系统 D3D11，不调用任何着色器编译器。初始化或绘制失败时由 CPU 从当前帧接续波浪，目标 30 帧/秒，保留所选样式。顶部呼吸灯用 CPU 绘制局部区域，沿用该路径的帧率 | [光效测试](./tests/hooto.Tests/WaveOutputTests.cs) |
| [Settings/SettingsStore.cs](./src/hooto/Settings/SettingsStore.cs) | 设置读写与开机启动项 | 持久化 |
| [自动化测试](./tests/hooto.Tests/) · [实机检查](./tests/README.md) | 用替身回放事件，按需接入真实设备与输入法 | 验证行为 |

<a id="boundaries"></a>

### 模块边界

**每条听写规则只在一处做决定。** 例如键盘和鼠标都能触发重说。Windows 侧把按键转换为手势，`Session` 根据当前阶段决定是否取消和重开。增加一种触发方式时复用这条路径，避免在按键回调里再写一套取消逻辑。

| 模块 | 可以决定或执行什么 | 边界 |
|---|---|---|
| Core | `Session` 决定阶段、命令和下一轮。`Turn` 保存本句的时间与一次性动作 | 只用 .NET 基础类型。时间和输入从外部传入。禁止引用其他 hooto 模块、桌面 API、网络、音频库和窗口句柄 |
| Runtime | 串行送入事件，执行 `Decision`，调度计时和资源释放 | 通过 `IInputDriver` 发命令。异步结果带轮次号回到控制循环，回调不能改写当前轮 |
| Input、Windows、Audio | 分别处理输入法协议、系统输入与窗口、人声检测 | 报告观察结果。设备和协议细节留在适配代码中，不自行决定重开或补发回车 |
| Tray、Glow、Settings | 托盘接收用户操作并呈现状态，光效负责渲染，设置负责保存偏好 | 通过事件提交用户意图。显示、读写设置或重建光效都不能推进听写阶段 |

**跨模块修改先找状态归谁，再决定接口放哪里。** 新增依赖时，检查被引用一方是否已经直接或间接依赖调用方。需要反向通知时，优先传事件或回调。新增桌面组件由装配代码连接，避免在控制循环或输入法协议里创建具体平台对象。

<a id="drivers"></a>

### 驱动依赖方向

驱动相关的源码依赖沿 `Windows → Input → Runtime → Core` 单向传递。Input 和 Windows 也可以直接使用 Core 的事件与命令。Runtime 还使用 Audio 采集人声。各模块编译进同一个程序。

| 谁使用接口 | 谁提供实现 | 交接内容 |
|---|---|---|
| Runtime 定义并调用 `IInputDriver` | Input 的 `InputDriver` | 控制器发命令，驱动通过回调报告带轮次号的事件 |
| Input 定义并调用 `IKeyboard`、`IRecordingWindow` | Windows 的 `WindowsKeys`、`RecordingWindow` | 驱动请求发键或观察录音窗，具体实现由桌面入口传入 |
| Runtime 的 [FaultLog](./src/hooto/Runtime/FaultLog.cs) 读取 `IFaultCode` | Input 的 `InputFailure` | 输入层提供固定错误码。日志无需引用输入层类型，也不写异常消息正文 |

[TrayApp](./src/hooto/Tray/TrayApp.cs) 和 [LiveCheck](./tests/LiveCheck/Program.cs) 共用 `DesktopController.Create`。托盘传入跟随用户设置的键盘对象。实机检查传入自己的 `IKeyboard`，每次发键前检查前台窗口并记录按键。装配时必须保留调用方传入的实例，否则可能绕过焦点保护。

### 三个执行角色

| 执行位置 | 负责 | 如何交接 |
|---|---|---|
| WinForms 主线程，STA | 消息循环、热键、托盘、录音窗通知 | 回调只提交事件。界面刷新只接收不可变快照 |
| 控制循环 | 读事件、推进状态、操作顺序、计时 | 单读者 `Channel<Message>`。异步任务完成后携带轮次号返回 |
| 音频工作循环 | 拼固定长度的音频帧、推理、送人声变化 | 从有界音频队列读，不把 PCM 送给核心 |

这是三个工作角色。控制循环可以在 .NET 线程池上串行恢复。NAudio、ONNX 和系统内部线程不计入固定配额。Hex 通信使用异步 I/O。托盘打开菜单、HTTP 等待或模型准备期间，关闭请求仍可进入控制循环。

**控制接口**

在 WinForms 消息线程[装配桌面控制器](./src/hooto/DesktopController.cs)。控制循环把事件和单调时间传给 `Session.Step(Signal, TimeSpan)`。返回的 [Decision](./src/hooto/Core/Contract.cs) 包含状态快照，以及可选的动作和提示音。

`Controller` 自行处理 `PrepareAudio`，其余动作交给 `IInputDriver.ExecuteAsync`。`Completed` 表示动作执行结果。输入法是否就绪或结束，分别由 `Ready` 和 `Ended` 报告。换轮前通过 `ReleaseAsync` 解除上一轮的观察，故障时仅清理仍在录制的本轮。退出时先投递 `Gesture.Exit`，等状态标记 `Exiting` 后释放控制中心。

## 3. 一轮如何运行

**五个阶段，只有控制循环可以改变它们。** 托盘显示、是否允许下一轮均从当前状态推导。模式和设置不随轮次清空。

| 生命周期 | 核心保存的数据 |
|---|---|
| 整个程序 | 当前偏好、选定的适配器、阶段、最后一次真实活动时间 |
| 一轮听写 | 轮次号、开始归属、是否开过口、当前人声状态、是否按住控制键、停顿起点、已发动作 |
| 收尾期间 | 结束原因（正常、取消、提前结束、故障）与结束后去向（重开、关闭、换模式、退出、异常） |

控制循环按事件到达顺序执行一次完整决策，再处理下一个事件。UI 只投递意图，不能直接启动听写。定时器和 I/O 回调只报告事实，不能自行回车或开下一轮。只把首次 Ready 当作就绪，只有发出过 Begin 并观察到对应开始的听写才归本轮所有。

| 阶段 | 收到的事实 | 动作和去向 |
|---|---|---|
| 关闭 Off | 手动开启或启动选项要求收音 | 创建新轮次，进入准备 |
| 准备 Starting | 人声检测已可用、当前输入法可启动 | 先建立观察，再请求开始一次。等本轮 Ready 进入收音，按 D12、D13 判断是否播放开启音 |
| 收音 Listening | 首次人声、继续说、停顿 | 更新本轮人声记录。未开口不启动静音截止计时 |
| 收音 Listening | 按住右 Ctrl 或选定的鼠标键 | 暂停静音和闲置到期判断。仍处理真实人声和输入法结束事件 |
| 收音 Listening | 已启用右 Alt 接手 | 第一击保留本轮并暂停自动收尾，第二击走正常 Finish。只在这一轮有效 |
| 收音 Listening | 已说话且静音到期 | 先记为正常收尾，再发 Finish 一次，进入等待 |
| 收音 Listening | 作废，或输入法先结束 | 分别记为取消、提前结束。前者按需发 Cancel，后者不再按 Alt。进入等待 |
| 等待 Finishing | 收到本轮 Ended，或提前结束已确认 | 按下表完成回车决定。处理完本轮动作后再决定重开、关闭、换模式或退出 |
| 异常 Fault | 无法启动、观察失效或动作失败 | 释放本机收音资源，显示感叹号。按下文「故障恢复」决定是否安排一次自动重试 |

`Starting` 和 `Finishing` 都接受关闭、切换及退出。首次准备期间维持黑脸，首次就绪后为红脸，轮间连续运行不闪回黑脸。确认主动关闭并停用 hooto 麦克风后就显示黑脸，输入法可在后台完成收尾。异常优先显示感叹号。

`Session` 用 `Turn.StartKind` 和 `DestinationKind` 区分用户开关与内部换轮。每轮照常报告 `Ready`，托盘只播放控制中心指定的声音。测试程序按状态变化判断是否就绪，静音不影响流程。

### 正常与中断走同一个出口

| 本轮如何结束 | hooto 按 Enter | 之后 |
|---|---|---|
| 通用模式，已开口，控制中心正常停录，观察到本轮结束 | 仅 YOLO 开启时一次 | 仍开启则接下一轮 |
| 收音中双击重说或输入法自行取消 | 零次 | 仍开启则接下一轮 |
| 输入法提前停录，包括用户还在说话时 | 零次 | 已上屏文字留在原处，仍开启则续录 |
| 单击关闭、托盘关闭、闲置关闭、退出或切换模式 | 取消尚未执行的 hooto 回车 | 结束本轮，关闭后才应用待切换的模式或退出 |
| Hex 的任何轮次 | 始终零次 | 正常结束后依总开关决定。已提交的原生回车不受 hooto 控制 |
| 无法判断输入法是否仍在工作 | 零次 | 未确认结束前不盲按右 Alt |

**按键前后顺序。** 同一时刻只驱动一轮。每个 `Operation` 携带轮次号 `Turn` 和动作号 `Id`。先记录已决定的动作，再执行。同一回调重复到达、旧定时器和旧轮结果均不重复消费。进入下一轮前须等旧轮动作完成。关闭或切模式优先于还没执行的键，先停止新增动作，再处理已发出的动作。丢弃过期通知无法撤回实际发出的按键。

**快捷键。** Session 按 D10 处理连续轻按。右 Ctrl 在识别轻按后先消除短脉冲。实测 G6 映射单按后，松开至下一次按下间隔 14 至 30 毫秒，额外脉冲持续 16 至 32 毫秒。仅同一设备两次轻按间隔不超过 40 毫秒且至少一次持续不超过 40 毫秒时，后一次松开只取消临时按住。首次轻按不等待。连按分组独立于录音轮次，第三下起只更新末次按键时间。收音中第一下立即请求取消，目标为 Close。取消命令成功且确认单按后，若还未收到 Ended，Session 标记 StandbyPending。Controller 先停止人声检测，再通知托盘变黑并按 D12、D13 播放关闭音。后台收尾见下文「关闭与退出」，结束时不重复提示。连按重说时，目标变为 Restart，复用采集设备。若已显示关闭后重新开启，释放旧轮观察后再重新准备麦克风。两种情况都在新一轮就绪时提示一次。左键点击小脸直接开关，右键只开菜单。

**按住控制键。** 右 Ctrl 和选定的鼠标键共用同一套手势。单独按下立即发 `HoldStart`，沿用原有轻按界限。松开时不足 700 毫秒发 `Hotkey`，其余发 `HoldRelease`。组合键或改键发 `HoldAbort`，保留原停顿起点。按住不产生人声事件。只有本轮说过话且当前已停顿时，长按松开才把停顿起点移到当前时刻。调度定时器和处理到期通知时使用同一个截止时间，按住时已入队的旧通知也不能触发停录。

**输入法听写键接手。** 以下按默认的右 Alt 描述。[快捷键](./src/hooto/Settings/Shortcut.cs)记录主键与修饰键。配置组合键时，只拦截修饰键匹配的主键。 只在选项开启且本轮已进入 Listening 时安装 [RightAltHook](./src/hooto/Windows/RightAltHook.cs)。[Windows 低级键盘回调](https://learn.microsoft.com/en-us/windows/win32/winmsg/lowlevelkeyboardproc)可以拦住事件，Raw Input 仍负责原有键鼠活动。忽略注入事件，避免拦截 hooto 自己发出的右 Alt。单独按下右 Alt 时先暂停到期判断，松开才确认单击。若随后按下另一键，按顺序转发组合键，并撤销本次接手意图。

两次单击都带当前轮次号。第一次不向输入法发键，第二次复用正常停录动作，通用模式只代按一次右 Alt，Hex 沿用原生停录命令。离开收音阶段即解除拦截。开关关闭、未开口、用户取消、输入法提前结束时，回车规则仍见上表。

**启动期间取消。** 尚在准备麦克风时可以直接关闭。右 Alt 已发出时，继续观察到原启动期限。若收到 Ready，取消本次录音。若启动命令已完成、一直没有 Ready 且用户已要求关闭，静默回到待机。用户仍要开录时，启动超时照常报警。

**通用模式以停录为分界。** 收音时取消由适配器按一次 Esc。第二次右 Alt 已发出时，关闭和重说都不追加 Esc，不撤销文字，不再按尚未发出的回车。重新开启不恢复旧轮的回车资格。用户主动按 Esc 的处理见第 4 节。

**时间。** 用 `TimeProvider` 单调时间记录人声和真实键鼠活动。静音计时从最后一段人声结束起算，新的人声使旧截止失效。闲置计时跨轮次，收音开启时初始化一次，只有用户活动和人声刷新它。持续说话时不执行闲置关闭。静音和闲置时长遵循 D04、D05、D15。到期只投事件，消费时复核轮次和最新时间。设备响应超时是内部故障判断，不能当成听写正常结束。

## 4. 两种输入法如何接入

### 通用模式

1. **开始**。先建立窗口观察，等已知录音窗空闲、修饰键松开。在发出配置的听写快捷键前记录可见窗口，发键后确认本轮录音窗出现，报告 Ready。此时输入法已经收音，用户随时可以开口。
2. **正常结束**。静音到期且录音窗仍在时发送第二次右 Alt。观察到该窗从可见变为隐藏，报告 Ended。结束动作已经发出时不再重复按键。
3. **重说**。在收音期间由 hooto 取消时发一次 Esc。用户自己按 Esc 时放行原始按键，不代按第二次。等本轮实际结束后再接下一轮。
4. **回车**。只有第 3 节允许时，通用适配器执行一次 Enter。发出后即可安排下轮，不等目标应用回复。

**发现录音窗。** [WindowSurvey](./src/hooto/Windows/WindowSurvey.cs) 枚举顶层窗口。排除发键前已可见的窗口、hooto 自己的窗口、当前前台窗口、最小化和被系统隐藏的窗口。新窗口须无完整标题栏，并具备弹出、置顶、工具窗或不激活等悬浮特征之一。全程不读进程名、类名、标题、位置或尺寸。


**确认与跟踪。** [BubbleDiscovery](./src/hooto/Windows/BubbleDiscovery.cs) 优先复用上一轮重新出现的窗口。首次发现或窗口重建时，等待唯一候选持续至少 100 毫秒。多个候选同时出现时不抢选。确认后只复查这一扇窗，直到本轮结束。切换应用、打开其他窗口和气泡缩放均不触发重选。控制器仅在内存中保留上一扇窗的句柄、进程号和线程号，以防句柄被复用。

[RecordingWindow](./src/hooto/Windows/RecordingWindow.cs) 用 [SetWinEventHook](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setwineventhook) 接收显隐通知，再读窗口可见标志。若本轮窗口被销毁或归属变化，按失联处理，不当作正常结束。下一轮丢弃失效身份。首次开启前尚无已知窗口，无法判断一个原本可见的浮窗是否正在听写，首次使用应从输入法空闲时开始。

[BubbleRegion.cs](./src/hooto/Windows/BubbleRegion.cs) 在首次确认后尝试裁剪气泡。续录时可在发键前裁剪已知的空闲录音窗。手动接管或释放本轮时还原，异常重启时只恢复带有 hooto 标记的空区域。裁剪不改变录音窗的可见标志。

**能力边界。** 按[产品责任边界](./PRODUCT.md#责任边界)，通用模式只依据本轮录音悬浮窗的显隐和当前操作阶段判断听写进度。可见是就绪的近似信号，正常停录后隐藏是本轮结束的信号。适配层不推断识别结果，不读取输入法日志、输入框或剪贴板。控制中心依据上表决定是否回车和续录。

### Hex 模式

[HexClient](./src/hooto/Input/HexClient.cs) 分别校验发现文件的 `apiVersion`（字符串 `"2"`）和控制协议的 `version`（数字 `6`）。请求体先序列化为 UTF-8 字节，按 `application/json` 发送。见[协议与回车对照](./tests/README.md#timing)。

| 时机 | 具体动作 |
|---|---|
| 准备 | 读取当前用户 `%APPDATA%\hex\local-api.json`。确认 Hex 进程身份、监听开启、状态可用且空闲。未运行直接报异常 |
| 开始 | 通过 Hex 已配置的听写热键启动。本机基线为右 Alt、切换模式。观察本轮从 idle 进入 recording。麦克风常开不算本轮已开始 |
| 正常停录 | 静音到期，由 hooto 请求 `dictation stop`。退出收音，等待 Hex 完成本轮处理和原生 YOLO |
| 取消 | 对 hooto 启动且仍在录制的听写请求 `dictation cancel`。提交识别后不追撤 |
| 完成 | 本轮已开始、随后回到 `capture.state=idle` 且 `pending_jobs=0` 才报告 Ended。请求成功本身不能代替此确认 |

**为什么热键开、命令停。** Windows Hex 按开录来源决定本轮能否使用原生 YOLO。热键开录保留该资格，命令停录沿用原标记。命令 `dictation start` 会绕过原生 YOLO，因此不作为正式开录或失败后的替代路径。Hex 自己决定是否按回车。hooto 不补按、不写 Hex 设置，也不替用户启动或退出 Hex。

使用进程内复用的 `HttpClient`，仅向发现文件中的本机端口 `http://127.0.0.1:<port>/control` 发 POST。关闭代理和重定向，令牌只放在本次请求的 Bearer 头。按现有实测协议版本 6，查询 `command=status`，动作使用 `command=dictation` 和 `action=stop|cancel`。在活动轮次内串行取状态，最多一条查询在途，停止或取消优先于下一次查询。识别 `recording`、`transcribing`、`idle`，未知或通信失败不能当作空闲。连接重建时重新发现并校验，禁止静默切换通用模式。

[Hex 开录与停录标记](https://github.com/anomalyco/hex/blob/dev/src/windows/dictation.rs#L766-L885) · [原生回车资格](https://github.com/anomalyco/hex/blob/dev/src/windows/dictation/output.rs#L192-L211) · [Windows 回车动作](https://github.com/anomalyco/hex/blob/dev/src/windows/paste.rs#L400-L434)。以上为 dev 分支依据。旧版 2443 的命令开录对照已测，2451 的热键开录加命令停录已通过原生 YOLO 开关对照。Hex 的 recording 包含过渡阶段，收尾时不能拿它再次触发就绪音。轮询可能错过 transcribing，不要求观察到该中间状态。

## 5. Windows 与音频

**桌面。** `ApplicationContext` 持有 [NotifyIcon](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/controls/notifyicon-component-windows-forms)、菜单和接收系统消息的 `NativeWindow`。左键开关与右键菜单分开。[Face.cs](./src/hooto/Tray/Face.cs) 定义形状、配色、眨眼和呼吸动画，使用内存绘图和有限图标帧缓存，替换或退出时释放 HICON 和托管对象。提示音用预加载 WAV 和异步播放。[设置窗口](./src/hooto/Tray/SettingsWindow.cs)使用只读视图快照，动作由 TrayApp 路由到既有控制器或本机偏好设置。TrayApp 根据外观选项和 Windows 的应用主题统一决定深浅色。设置、[设置提示与快捷键对话框](./src/hooto/Tray/SettingsDialog.cs)和托盘菜单共用配色与 [WindowEdge](./src/hooto/Tray/WindowEdge.cs) 绘制的透明圆角及阴影层，该层不接收点击或焦点。

**鼠标控制键。** 仅在绑定中键、侧键 1 或侧键 2 后，在托盘 UI 线程安装低级鼠标钩子。仅拦截所选实体键的按下及配对松开，不拦截滚动或注入事件。解绑时若仍有已拦截的按下，等配对松开后卸载。键鼠手势合并后由 Session 统一判定连按。

**键鼠。** [Raw Input](https://learn.microsoft.com/en-us/windows/win32/inputdev/using-raw-input) 后台收键鼠活动。只向控制中心报告必要按键与活动时间。按 D10 选键，区分左右修饰键。更改绑定时更新按键识别，放弃尚未完成的轻按。只有所选按键或组合匹配且完成轻按，才向控制中心发出一次 Gesture.Hotkey。鼠标移动、点击、滚轮均可刷新闲置时间，连续移动只合并最新时间。[SendInput](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-sendinput) 注入完整按下和抬起，标记自身事件。右 Alt 使用扩展扫描码 0x38。沿用本机物理设备与注入回声对照检查，不能把模拟键计为用户活动。修饰键尚未松开时暂缓注入；发键前复查当前轮次和意图。系统拒绝注入或只完成部分时只做必要的按键释放，报告异常，不补发整次动作，不提升权限。

**收音。** [NAudio 2.2.1 的 WasapiCapture](https://github.com/naudio/NAudio/blob/v2.2.1/NAudio.Wasapi/WasapiCapture.cs) 以共享、事件驱动方式使用默认录音设备，目标为 16 kHz 单声道 PCM16。采集回调只复制有效字节并入队。音频循环转为归一化 float，每 512 个新样本推理一次。设备打开或格式协商失败时报告异常，不能以无音频代替静音。

创建控制中心时传入 `microphone: new VoiceMonitor()`。由控制中心内部处理 `PrepareAudio`，第一帧推理成功后才交给输入法执行 `Begin`。一次开启期间共用一条音频流，跨轮保留模型上下文。开始新轮时由控制中心把当前人声状态放入 `Ready`。关闭、切换模式、异常或退出时释放设备和模型。省略麦克风参数供纯事件回放使用。

使用 40 ms 设备缓冲请求和 16 块有界队列。连续 1 秒没有收到有效数据、设备意外停止或队列溢出，均报告故障。以上数值是内部实现参数。只有控制中心根据 D04、D05 决定何时正常停录。

**人声。** [ONNX Runtime CPU](https://onnxruntime.ai/docs/get-started/with-csharp.html) 使用一个 `InferenceSession`，单路顺序推理。照 [Silero v6.3 官方封装](https://github.com/snakers4/silero-vad/blob/v6.3/src/silero_vad/utils_vad.py#L104-L141) 将上一帧末尾 64 个样本与本帧 512 个样本拼成 `input[1,576]`。另有标量 `sr=16000`（Int64）和 `state[2,1,128]`。每次传回 `stateN`，新音频流从零初始化。初始人声概率阈值 0.5，作为内部校准值。只报人声起止及采集时间。轮次开始时同步当前人声状态，清空上一轮开口标记。没有有效音频或队列溢出时报告采集故障，不能触发正常结束。关闭释放音频流，不保存音频、不转写。

**计时参数。** [WindowsKeys](./src/hooto/Windows/WindowsKeys.cs) 按下右 Alt 后等待 40 毫秒再释放。[InputDriver](./src/hooto/Input/InputDriver.cs) 等待状态变化时，通用模式发现窗口期间每 40 毫秒复查一次，其他阶段每 250 毫秒复查一次，Hex 每 100 毫秒复查一次。Hex 单次请求限时 800 毫秒。[Session](./src/hooto/Core/Session.cs) 等待输入法空闲和确认开录各限 3 秒。正常收尾周期为 15 秒，慢识别处理见第 6 节。

## 6. 启动、关闭与交付

- **启动**。当前登录会话用命名互斥量保证一个实例（正式安装版为 `Local\hooto.instance`，开发/非托管路径为 `Local\hooto.dev`，两者互不顶掉）。启动时先读取设置、建立托盘和控制循环，再按 D16 决定是否收音。手动开启时先让音频观测可用，再启动输入法。尚未成功开始的轮次也接受关闭。
- **设置**。`%LOCALAPPDATA%\hooto\settings.json` 由一个写入者经临时文件原子替换。开发构建或从非托管路径（非 `%LOCALAPPDATA%\Programs\hooto\current\`）直接运行时，配置写入 `%LOCALAPPDATA%\hooto-dev\`，且绝不读写真实 `HKCU\...\Run\hooto` 注册表项、不做后台自动更新，便于和用户安装版并存开发。仅存语言、外观、两个快捷键、模式、通用 YOLO、右 Alt 接手、静音秒数、闲置分钟数、提示音、自动更新、启动后自动收音及升级确认状态（`PendingUpdateVersion`、`PendingResumeListening`、`FailedUpdateVersion`）等选项。默认通用模式，自动更新默认开启，自动收音和右 Alt 接手初始关闭。托管安装版首次启动默认开启开机启动（Run 项 `hooto` 指向 `"…\Programs\hooto\current\hooto.exe"`），并持久化已初始化标志，用户手动关闭后重启或升级都不会重新开启。保留通用 YOLO 偏好，Hex 模式禁用该项。
- **计时**。[UsageTracker](./src/hooto/Tray/UsageTracker.cs)接收小脸状态和系统休眠、唤醒事件，向本地 `usage.json` 写入累计时长和当日活动区间。当前状态持续时间用于右键菜单，今日轨迹按区间的本地起止时间绘制。
- **关闭与退出**。禁止开启新轮和新回车，取消未执行的动作。只结束已由本轮启动的听写，若开始请求仍在途，待确认归属后再结束。通用模式中，停录或取消动作成功后，若用户已确认关闭或要求重开，最多再观察旧轮 3 秒。由 Turn 保留同一截止时刻，重复操作不重置这 3 秒。若到期时正等待确认单击或双击，先判定这一组操作，再按最新意图关闭或进入新一轮的空闲检查，不补发旧轮按键，不将超时当作输入法空闲。动作未确认、失败、切换模式、退出和 Hex 仍沿用原故障判定。本轮结束后释放观察资源，保留托盘。退出另行停止消息订阅、信号源、模型与图标，最后释放互斥量。没有跨进程状态文件及托盘看门狗。
- **慢识别**。正常停录命令已完成、输入法尚未结束时，首次收尾超时保留原观察，再等一个收尾周期。只在原观察确认结束后才按正常规则推进。超过两个周期按故障处理，放弃上一句尚未执行的回车。
- **故障恢复**。已开录或正在续录、仍应继续时，Session 用原有计时器安排 2 秒后重试一次。声音开启时每次故障只提醒一次。先释放原轮次，故障清理尽力取消仍在录制的本轮。重试用新轮次重新准备麦克风，观察到原输入法空闲才开启，不重放旧命令。恢复失败保留感叹号，等待手动重试。首次开启失败维持原规则。已提交给 Hex 的动作按 D10 处理。
- **异常诊断**。[FaultLog](./src/hooto/Runtime/FaultLog.cs) 在内存保留最近 12 条控制动作和状态变化。遇到异常、等待空闲后成功开录，或关闭或重开时未收到旧轮结束信号（EndUnconfirmed），写入 `%LOCALAPPDATA%\hooto\faults.log`，包含时间、版本、轮次、阶段、耗时和原因。通用模式的 `WindowVisible` 只表示录音窗仍可见。文件达到 64 KiB 后下次写入时轮换，保留一份旧日志。排除听写内容、原始音频、逐键历史、异常原文和凭据。
- **分发**。使用 .NET 10 SDK、`net10.0-windows`、`WinExe`、`win-x64` 按微软的[自包含目录发布](https://learn.microsoft.com/en-us/dotnet/core/deploying/)生成自包含程序目录，再由 Inno Setup（脚本 [hooto.iss](./packaging/windows/hooto.iss)，工具由 [ensure-inno.ps1](./tools/ensure-inno.ps1) 固定版本并校验 SHA-256）打成唯一的单文件安装包 `hooto-setup-v<版本号>-win-x64.exe`。安装到用户目录 `%LOCALAPPDATA%\Programs\hooto\current`，`PrivilegesRequired=lowest` 无需管理员权限、无向导秒装、装完自动启动。安装包附带 `.NET` 运行时和 `src/hooto/Runtime/VC/` 内 4 个微软官方 VC++ Redist DLL（`msvcp140.dll`、`msvcp140_1.dll`、`vcruntime140.dll`、`vcruntime140_1.dll`，随程序目录优先加载），用户无需另装任何运行环境。听写光效采用纯 D3D11 + 预编译 SM4.0 着色器（`Glow/EntranceVS.cso`、`EntrancePS.cso`，由 `Glow/Bake-Shaders.ps1` 从 `Entrance.hlsl` 生成并嵌入程序集），不依赖 TerraFX、ANGLE 或运行时 `d3dcompiler_47.dll`。关闭 .NET 程序集裁剪和单文件打包（防止反射与版本读取失败），仅在项目文件中排除发布目录中的原生链接期 `.lib`、界面设计器、VB 兼容层、调试转储和未使用的运行时附带库（代价：用户机器崩溃时不生成 dump 文件）。按 [README](./README.md#build) 用锁文件还原依赖。生产直接依赖选 [NAudio.Wasapi](https://www.nuget.org/packages/NAudio.Wasapi/2.2.1) 2.2.1 与 [Microsoft.ML.OnnxRuntime](https://www.nuget.org/packages/Microsoft.ML.OnnxRuntime) 1.32.0 CPU 版。开发测试使用 xUnit 和 [FakeTimeProvider](https://learn.microsoft.com/en-us/dotnet/core/extensions/timeprovider-testing)。

发布步骤和[版本规则](./README.md#release)见 README。日常正式运行路径固定为 `%LOCALAPPDATA%\Programs\hooto\current\hooto.exe`，开始菜单快捷方式、开机自启和卸载面板都指向这一稳定路径。

**安装包自动更新。** [托盘](./src/hooto/Tray/TrayUpdates.cs)负责检查时机、后台下载与空闲切换：启动满 5 分钟后首次检查，持续运行每 6 小时一次，检查失败 15 分钟后静默重试（`UpdateSchedule`）。自动更新默认开启，可在「常规」页关闭。发现更高正式版本且带有效摘要与签名附件时直接在后台下载到 `%TEMP%\hooto-update-<编号>` 独立临时目录，不弹下载确认框，底栏版本号也不显示后台状态。[版本服务](./src/hooto/Updates/Releases.cs)优先访问官网更新镜像，网络故障时回退到 GitHub Release。下载后先核对 SHA-256 摘要并用内置公钥验证 ECDSA 签名，任何一项不通过立即删除临时文件、停止本次更新并记录 `FailedUpdateVersion`，以后不再自动重试该版本。非托管路径运行的实例不执行后台自动更新，手动点版本号只引导到下载页。

下载验签完成后，自动更新只在用户停手的空档动手：通过 Win32 `GetLastInputInfo` 检测连续 30 秒无键盘鼠标输入，听写不处于识别收尾、恢复或手动接管状态，且最近 30 秒没有人声（`Controller.QuietFor`）。满足后先执行正常关闭动作：听写中则通过 `Gesture.Exit` 让输入法停录并释放麦克风，收起光效并隐藏托盘图标，若开启提示音则播完 `Closed.wav`；在 `settings.json` 写入 `PendingUpdateVersion` 与 `PendingResumeListening`（升级前是否在听写）并落盘，然后直接启动 Inno 安装包（`/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /NOCANCEL /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS /CURRENTUSER /SP-`，无助手进程、无脚本、无备份回滚）。当前进程走原有退出路径释放互斥量与文件锁；安装器在 `PrepareToInstall` 最多等 10 秒让旧进程自然退出（超时才兜底结束），`[Files]` 原地覆盖后由 `[Run] nowait` 原生拉起新版。新版启动后若当前版本不低于 `PendingUpdateVersion`，清掉待确认状态，`PendingResumeListening` 为真则按启动听写恢复并播 `Ready.wav`，否则按「启动即听写」设置启动，约 1.5 秒后弹托盘小气泡 `已更新到 vX.X`（英文 `Updated to vX.X`）；若版本未变则视为失败，清掉待确认状态并记录 `FailedUpdateVersion`，不弹窗、不气泡、不发声，也不自动重试该版本。手动点版本号更新只要求连续 2 秒无人声。托管实例启动时顺带清理超过 1 小时的 `%TEMP%\hooto-update-*` 残留目录。

**卸载。** 在 Windows「设置 → 应用」或开始菜单右键卸载运行 Inno 卸载器。卸载器只结束安装目录下的 hooto 进程，删除指向本安装目录的 `Run\hooto` 自启项、开始菜单快捷方式和卸载面板条目，并通过 PowerShell `-EncodedCommand` 延迟删除整个安装目录 `%LOCALAPPDATA%\Programs\hooto`（包括文件夹本身）和数据目录 `%LOCALAPPDATA%\hooto`（含设置、使用记录和日志），不留任何残留。

<a id="check"></a>

## 7. 按这个顺序验证

构建与自动化测试命令见[从源码运行](./README.md#build)。测试构建包含[核心与驱动依赖检查](./tests/README.md#core-boundary)。跨模块改动还要复核依赖方向和状态归属，更新受影响的接口说明。[实机检查指南](./tests/README.md)列出麦克风、热键、托盘和两种输入法的检查方法。历史样本只用于复现时序，不能代替当前版本的验收。

[控制器回放](./tests/hooto.Tests/ControllerTests.cs)用假时钟和替身覆盖两种模式各连续 20 轮。[输入驱动测试](./tests/hooto.Tests/InputDriverTests.cs)核对动作顺序与 Hex 协议。[音频测试](./tests/hooto.Tests/AudioTests.cs)用合成语音运行实际模型。第 5 步仍需单独在真机完成。

| 顺序 | 通过条件 | 对应决定 |
|---|---|---|
| 1. 输入法实机对照 | 通用模式核对开停、取消、再开、就绪音与首字。Hex 用快捷键开录、命令停录。原生 YOLO 开和关分别观察到 1 次和 0 次回车，hooto 发送的 Enter 恒为 0 | D06、D08、D09、D20 |
| 2. 纯流程回放 | 假时钟推进到静音截止前后，继续说话刷新时间，未开口不回车。重放取消、提前结束、重复通知、旧轮结果和切换，逐项对比下表 | D01、D02、D03、D04、D05、D10、D17 |
| 3. 音频 | 验证下面的模型基准。再用短句、自然停顿、恢复说话核实不抢停。播放电脑声音不触发额外暂停。核对就绪音与实际开口的先后 | D04、D05、D07 |
| 4. 交互与恢复 | 对照[托盘测试](./tests/hooto.Tests/TrayTests.cs)，核对左右键、提示音开关、首次启动、两种启动选项、闲置关闭、模式记忆。Hex 未运行、录音异常、手动恢复和退出分别核对，确认不更改 Hex 设置 | D11、D12、D13、D14、D15、D16、D17、D18、D19、D21、D22、D23 |
| 5. 发布验收 | 在未预装桌面运行时的 Windows x64 环境启动发布包。每种模式连续跑 20 轮，核对按键次数、首字、收音间隔、取消后续录、退出释放。记录待机与收音 CPU、内存、句柄数和包体积 | 整体体验 |

用独立测试框记录按键和字数，不向真实对话发键。记录测试设备、输入法版本、模式和 YOLO 设置。

| 通用模式回放 | 从收音中开始，期望的按键顺序 |
|---|---|
| 说完，YOLO 开 | 右 Alt 停录 → 窗隐藏 → Enter 一次 → 右 Alt 再开 |
| 说完，YOLO 关 | 右 Alt 停录 → 窗隐藏 → 右 Alt 再开 |
| 单击快捷键 | Esc 一次 → 已结束且单击已确认 → 关闭 |
| 快速连按快捷键两次或更多 | Esc 一次 → 已结束且收到第二击 → 右 Alt 再开一次，就绪后只响开启音 |
| 输入法提前停录 | 直接接下一轮的右 Alt，不补停录，不发 Enter |
| 已关闭或切换后收到旧轮结束 | 不产生按键 |

真机检查按[产品验收边界](./PRODUCT.md#acceptance)判定。记录谁发起停录、本轮结束信号、YOLO 设置、hooto 实际按回车的次数和下一轮就绪时间。通用模式正常停录后，无论输入法是否出字，都按同一行规则验收。

**可复核的模型基准。** 本机 `silero-vad 6.3` 的 `silero_vad.onnx`，SHA-256 为 `F6F4407B41E05E277E7F5CFD9B9AE957B1DFE763C6076A934734C0B448E09B31`。用 Python ONNX Runtime 1.20.1 CPU 对全零输入连续推理三帧，得到 0.010820、0.013652、0.012060。清零状态再跑，结果重复。用作 C# 输入维度、状态传递和重置的对照，[音频测试](./tests/hooto.Tests/AudioTests.cs)允许的绝对误差为 0.0001。静音向量不能证明真实人声检测准确率。
