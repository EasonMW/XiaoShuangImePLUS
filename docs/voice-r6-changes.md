<!-- [GPT] -->
# [GPT] 语音听写 r6 交接记录

按本轮要求加入识别悬浮窗，复用设置中心的主题。默认开启悬浮提示、智能混合触发、300 毫秒长按判定和不限时听写。实际使用方式见 windows-voice-input.md 和 windows-phone-mic.md。

## 变更文件

- src/ShuangpinIme.Core/Models/ImeModels.cs 保存听写选项。
- src/ShuangpinIme.Windows/App/ 下的 ImeHostApp.cs、ImeHostApp.Voice.cs、ImeHostApp.Dictation.cs、ImeHostApp.PhoneMic.cs、ImeHostApp.VoiceKeys.cs、ImeHostApp.VoiceOverlay.cs 处理触发、音频、焦点保护和悬浮窗。
- 同目录 SettingsWindow.cs、SettingsWindow.PhoneMic.cs 提供听写设置和手机配对。
- src/ShuangpinIme.Voice/Program.cs 分离采集和识别。src/ShuangpinIme.PhoneMic/ 下的 Program.cs、MicSession.cs、Phone.html 支持不断开手机的分批取音。
- platforms/android-phone-mic/app/build.gradle 和 src/main/java/com/xiaoshuang/phonemic/MicService.java 更新版本及长录音续期。
- tests/PhoneMic.Serial/Program.cs 增加持续取音测试。installer/XiaoShuangImeVoicePreview.iss 更新发布名。
- docs/windows-voice-input.md、docs/windows-phone-mic.md、docs/voice-r6-changes.md 更新说明。

## 验证结果

Windows 原生编译及 r6 安装包、安卓 0.4.0 调试 APK 构建通过。核心测试 140 项通过。验证了跨语言串口帧、65 秒等量 PCM 分批读取、35 秒实时回环传输和分段、触发阈值、特殊按键名称与五种手机连接方式的面板测试。悬浮窗实际显示时前台窗口未变化。artifacts/voice-r6-*.png 使用产品绘制代码和示例状态生成。

未覆盖现有安装。测试时 Windows 录音设备为零，ADB 未连接手机，未验证真机长时间录音或实际听写上屏。厂商网站按键需提供独立按下与释放事件，尚未对该实体键实测。标点选项只补句末句号，分段文字在结束后统一输出。
