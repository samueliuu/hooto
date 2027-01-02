# hooto 使用的第三方材料

- [Silero VAD](https://github.com/snakers4/silero-vad) 提供人声检测模型，采用 [MIT 许可](./src/hooto/Audio/Models/Silero.LICENSE)。
- [NAudio](https://github.com/naudio/NAudio) 用于音频采集，采用 [MIT 许可](./src/hooto/Audio/NAudio.LICENSE)。
- 语音识别原生库所需的 [Microsoft Visual C++ 运行库](https://aka.ms/vs/18/release/vc_redist.x64.exe)（`msvcp140.dll`、`msvcp140_1.dll`、`vcruntime140.dll`、`vcruntime140_1.dll`）随包直接附带，免去用户另行安装 VC++ 运行库，采用 [Microsoft Visual C++ 许可条款](./src/hooto/Runtime/VC/VC.LICENSE)。
- [.NET](https://github.com/dotnet/runtime)、[Windows Desktop](https://github.com/dotnet/windowsdesktop) 和 [ONNX Runtime](https://github.com/microsoft/onnxruntime) 的运行时许可与第三方声明由发布脚本从还原的依赖包复制到 `Licenses`。
- 开启音 `Ready.wav` 和关闭音 `Closed.wav` 剪自 Nekkowe 的 [Tape Deck Buttons and Switches](https://freesound.org/people/Nekkowe/sounds/403247/)，原录音标注为 [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/)。分别取自约 0.26 秒和 2.86 秒处，调整了音量并在结尾淡出。警示音 `Fault.wav` 为程序合成的双音。
