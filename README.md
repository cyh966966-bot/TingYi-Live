# 听译 · TingYi Live

在 Windows 11 上看日语或英语 YouTube 直播时，把主播的声音实时翻译成简体中文。即使直播没有自带字幕，也可以使用。

**[下载 Windows x64 便携版](https://github.com/cyh966966-bot/TingYi-Live/releases/download/v1.1.0/TingYi-Live-v1.1.0-win-x64.zip)** · [版本说明](https://github.com/cyh966966-bot/TingYi-Live/releases/tag/v1.1.0) · [使用说明](使用说明.txt)

![听译双语悬浮字幕预览](overlay.png)

## 开始使用

1. 下载上方的便携版，解压到可写入的文件夹。保留同目录下的 `assets` 文件夹。
2. 双击 `听译.exe`，打开 **设置**，填写自己的 [DeepSeek API 密钥](https://platform.deepseek.com/api_keys)，测试连接后保存。
3. 在浏览器中打开直播并播放声音。回到听译，点击声音来源旁的刷新按钮，选择正在播放的浏览器。
4. 在 **直播语言** 中选择日语或英语，点击 **开始翻译**。拖动悬浮字幕到合适的位置，即可最小化主窗口。

![听译主窗口，英语转简体中文](preview.png)

## 选哪种模式

| 模式 | 字幕表现 |
| --- | --- |
| 极速 | 持续说话约 1.2 秒时开始尝试识别，边说边更新同一行。句末可能修正之前的翻译。 |
| 均衡 | 积累更长的语音后再译，通常能减少临时改动和请求次数。 |

首字延迟包括收音、识别和网络请求。网络状况、背景音乐和多人同时说话都会影响效果。可切换双语或纯中文，调整字号和背景，并为日语、英语分别配置专名表。需要保留字幕时，请在退出前点击 **导出**。

## 隐私和费用

- 使用 Windows WASAPI 播放回环，无需麦克风。选择浏览器会包含该浏览器其他标签页的声音，选择系统声音会包含默认输出设备上所有应用的声音。请暂停无关音源。
- 本地运行语音检测和识别。DeepSeek Flash 接收当前识别文本、上一句原文和当前语言的术语表，按 [API 实际用量](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/) 计费。
- 下载包不带密钥。密钥使用 Windows 当前账户的 DPAPI 加密保存在 `assets/user.dat`。个人配置和术语保存在 `assets/options.json`。请勿分享这两个文件。

## 从源码构建

在 Windows 11 x64 上解压本仓库的源码，把同版本便携包里的 **整份** `assets` 放在仓库根目录。关闭运行中的听译，在该目录的 PowerShell 中运行 `./build.ps1`。脚本使用系统自带的 .NET Framework 64 位 C# 编译器生成 `听译.exe`。

GitHub 自动生成的 Source code 压缩包只含源码和文档。模型及原生运行库随 Windows 便携版提供。

## 依赖和致谢

- [SenseVoiceSmall](https://huggingface.co/FunAudioLLM/SenseVoiceSmall) 由 FunAudioLLM / FunASR、Alibaba Group 提供。使用 [sherpa-onnx 转换的 2024-07-17 多语言 INT8 模型](https://github.com/k2-fsa/sherpa-onnx/releases/tag/asr-models)。[模型授权与说明](https://github.com/QwenAudio/SenseVoice/blob/main/MODEL_LICENSE.md)
- [Silero VAD](https://github.com/snakers4/silero-vad) 负责语音检测，[sherpa-onnx 2.0.4](https://github.com/k2-fsa/sherpa-onnx) 和 [ONNX Runtime](https://github.com/microsoft/onnxruntime) 负责本地推理。

便携包中的 `assets/licenses` 保留了模型及第三方组件的授权文件。

