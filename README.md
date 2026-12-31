# <img src="./assets/brand/hooto-animated-64.webp" width="36" height="36" alt=""> hooto

**简体中文** · [English](./README.en.md) · [快速上手](#start) · [从源码运行](#build) · [MIT 许可](./LICENSE)

**[下载最新版 · Windows x64](https://github.com/samueliuu/hooto/releases/latest)**　展开 Assets，下载 `hooto-v…-win-x64.zip`，完整解压后运行 `hooto.exe`。

**按一次右 Ctrl，就能连续听写。** 用鼠标点选输入位置，说完一句，停顿几秒。输入法把文字填进去，hooto 自动开始听下一句。换个窗口也不用重新按键。

hooto 是 Windows x64 上的语音输入法扩展，支持通用听写模式和独立的 Hex 模式。用鼠标中键或侧键也能开关听写、重说本句。

<table>
  <tr>
    <th>听写</th>
    <th>常规</th>
  </tr>
  <tr>
    <td valign="top" width="50%"><a href="./assets/screenshots/dictation-zh.png"><img src="./assets/screenshots/dictation-zh.png" width="388" alt="听写设置，包含控制键、停顿时长、输入法模式和自动回车"></a></td>
    <td valign="top" width="50%"><a href="./assets/screenshots/general-zh.png"><img src="./assets/screenshots/general-zh.png" width="388" alt="常规设置，包含使用时长、提示音、听写光效和启动选项"></a></td>
  </tr>
</table>

<a id="start"></a>

## 快速上手

1. **准备输入法。** 启动一款语音输入法，先让它保持空闲。通用模式适用于用同一快捷键开始和结束听写、用 Esc 取消、收音时显示独立悬浮窗并在处理完后隐藏的输入法。请开启自动上屏。
2. **启动 hooto。** 完整解压 `hooto-v<版本号>-win-x64.zip`，保留同一目录下的所有文件，运行 `hooto.exe`。发布包自带 .NET 运行时。如果手里只有源码，请看[从源码运行](#build)。
3. **选择模式。** 右击系统托盘里的小脸，打开 **设置 → 听写**。使用 Hex 选 **Hex**，其他符合上述操作方式的输入法选 **Universal**。把输入法听写键设成与输入法相同的快捷键，默认是 **右 Alt**，也可以使用组合键。

> **在聊天窗口使用前，先检查自动回车。** Universal 默认开启 **YOLO**，按下回车可能直接发出消息。只想填入文字就关掉它。hooto 不会检查输入框里有没有新文字。Hex 模式下由 Hex 自己决定是否回车。

**先在空白记事本里试两句。** 点一下空白处，轻按 **右 Ctrl**，听到开启音后说第一句。默认停顿 **5 秒** 后，输入法填入文字。等它恢复收音，直接说第二句。自动续听时不会再响开启音。全部说完，等文字出现后再轻按 **右 Ctrl** 关闭听写。

## 听写时怎么操作

| 操作 | 会发生什么 |
| --- | --- |
| 轻按右 Ctrl，或左击托盘小脸 | 开关听写。红脸表示运行中，黑脸表示待机。 |
| 收音时连按两下右 Ctrl | 取消正在说的这句，听到开启音后重新说。已经填入的文字会保留。 |
| 收音时按住右 Ctrl | 停顿不结束本句。松开时如果还没接着说，停顿时间从松手开始重新计算。 |

**想只用鼠标？** 在 **听写 → hooto 控制键** 的鼠标菜单里选中键或侧键。单击、双击、按住和上表的操作一样，键盘仍然可用。绑定会替代原来的点击或前进、后退功能，滚轮仍可滚动。选回 **未设置** 即可恢复。

**想自己决定一句说到哪儿结束？** 打开 **允许手动结束本句**（默认关闭）。收音时按一下 **右 Alt**，这一句就等你再按一次才结束。下一句自动恢复按停顿结束。这个操作不改变自动回车设置。

<details>
<summary>改键、调整时长和听写光效</summary>

- **快捷键**　先关闭听写，再在 **听写** 页选 **自定义**。hooto 控制键和输入法听写键不能相同，后者要和输入法里的设置一致。按住手势只支持右 Ctrl 和已绑定的鼠标键。
- **停顿和闲置**　**停顿结束本句** 可设为 3 至 10 秒，开口说话后才会计时。连续无人说话且没有键鼠操作时，默认 10 分钟后停止听写，可设为 1 至 60 分钟。两处都可点 **自定义**，用滚轮、加减按钮或键盘改数字。
- **听写光效**　在 **常规** 页选 **顶部呼吸**，四周的波浪会逐渐收至顶部。选 **四周环绕**，波浪会一直沿屏幕边缘流动。两种样式都随声音变化。悬停可看样式名，点彩色圆点可换色。关闭光效会保留颜色和样式。
- **声音和启动**　在 **常规** 页分别设置提示音、随 Windows 启动和启动即听写。左下角可切换语言和外观，默认跟随系统。当前版本不支持在线更新。

</details>

<details>
<summary>托盘状态、计时和输入法气泡</summary>

- 出现黄色感叹号时，悬停查看状态。显示「正在恢复」时，hooto 会自动重试一次。若变成「异常」，请确认输入法正在运行、麦克风可用，再按控制键重试。
- 右击小脸可查看当前状态持续了多久。自动续听不会重置计时。**常规** 里的累计时长和今日轨迹只记录运行期间，退出和电脑睡眠期间不计入待机。
- Universal 会尝试隐藏录音气泡。首次识别或输入法重新创建窗口时，气泡可能短暂出现。按一下右 Alt 改为手动时，气泡重新出现，光效收起。下一句恢复自动。Hex 保留自己的界面。
- 关闭或重说会取消当前收音和 hooto 尚未执行的自动回车。已经交给 Hex 识别的内容或由 Hex 安排的回车，hooto 无法撤回。

</details>

## 数据和隐私

hooto 用麦克风在本机判断人声和停顿，不保存录音，也不读取输入框文字。设置和使用时长保存在 `%LOCALAPPDATA%\hooto\` 下的 `settings.json` 和 `usage.json`。语音识别和文字上屏由所选输入法完成，音频和文字的处理方式请查看该输入法的隐私说明。

<a id="build"></a>

## 从源码运行

在 Windows x64 上安装 .NET 10 SDK，退出托盘中已运行的 hooto。在项目根目录打开 PowerShell。

```powershell
dotnet restore hooto.slnx --locked-mode
dotnet test hooto.slnx -c Release --no-restore
dotnet run --project src/hooto/hooto.csproj -c Release --no-restore
```

启动后按[快速上手](#start)选择输入法模式。要验证真实输入法和麦克风的配合，请看[实机检查指南](./tests/README.md)。

<a id="release"></a>

## 发布新版本

版本号采用 `0.1.N`。每次发版把 [hooto.csproj](./src/hooto/hooto.csproj) 中 `Version` 的最后一段加一，功能和修复共用同一序列。例如 `0.1.99` 的下一版是 `0.1.100`。

还原依赖后运行 `./publish.ps1`，生成 `dist/hooto-v<版本号>-win-x64.zip`。脚本核对 Git 主线中的版本变更和本地压缩包，防止跳号或覆盖。打包失败时，修复后用原号重试。

[产品定位](./POSITIONING.md) · [产品设计](./PRODUCT.md) · [架构和验证](./ARCHITECTURE.md) · [品牌素材](./assets/brand/README.md) · [MIT 许可](./LICENSE) · [第三方材料](./THIRD_PARTY.md)
