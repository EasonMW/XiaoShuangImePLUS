<!-- [GPT] -->
# [GPT] 语音输入 r5 交接记录

电脑设置中心的「语音输入」统一管理快捷键、手机连接和配对。安卓主页根据等待配对、确认目标、连接中、待命及录音状态调整操作。网页端和配对组件的提示跟随自定义快捷键，不再写死按键名称。

## 改动文件

- src/ShuangpinIme.Core/Models/ImeModels.cs
- src/ShuangpinIme.Windows/App/ 下的 ImeHostApp.cs、ImeHostApp.Voice.cs、ImeHostApp.PhoneMic.cs、SettingsWindow.cs、SettingsWindow.PhoneMic.cs
- src/ShuangpinIme.Voice/Program.cs
- src/ShuangpinIme.PhoneMic/ 下的 DesktopPanel.cs、Program.cs、Phone.html
- platforms/android-phone-mic/app/build.gradle 及其 src/main/java/com/xiaoshuang/phonemic/ 下的 MainActivity.java、MicService.java
- installer/XiaoShuangImeVoicePreview.iss
- docs/windows-phone-mic.md、docs/windows-voice-input.md、docs/voice-r5-changes.md

## 验证

Windows 原生编译及安卓 APK 构建通过。核心回归测试 140 项通过。用隔离的配置文件验证组合键注册、单独 F7、保存重读及冲突回退。浅色和深色预览均使用实际设置窗口绘制代码及模拟连接状态，见 artifacts/voice-Light.png、artifacts/voice-Dark.png。

用 voice-smoke.wav 的同一段 16 kHz PCM 在本机对比。旧版两次冷启动识别分别为 1658 和 1673 毫秒。新版进程启动并加载模型后的多轮识别约 112 至 163 毫秒，输出与原版一致。静音后再次识别通过。测量从发送音频到获得文本为止，未计入真实手机传输、焦点切换或上屏时间。首次冷启动仍需要加载模型。听写停止后模型最多保留约 3 分钟，以内存换取重复调用速度。

未覆盖现有安装，未实际调用麦克风，未使用安卓真机验收新页面或在运行中的输入法中执行全局快捷键上屏。
