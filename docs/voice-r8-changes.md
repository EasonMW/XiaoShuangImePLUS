<!-- [GPT] -->
# [GPT] r8 听写首字与标点修复

使用本机离线合成语音对照。完整的「语音输入测试」可识别出「语」，去掉起音后 180 毫秒则得到「音输入测试」。这说明丢失开头音频可以引发该现象，未拿到截图对应录音，无法确认当次错字的唯一原因。合成语音没有复现句首句号，已针对截图中的错误文本添加清理测试。没有根据后文猜补首字。

## 变更文件

- src/ShuangpinIme.Core/Text/DictationText.cs、src/ShuangpinIme.Windows/App/ImeHostApp.Dictation.cs 在拼段及上屏前清理错误标点。自动标点开启时，十字以内、无内部中文句读的聊天短句去掉末尾句号，保留问号和感叹号。关闭时去除常用句读，保护小数点和网址等常用格式。
- src/ShuangpinIme.Windows/App/ImeHostApp.VoiceOverlay.cs 在收到首块音频后显示正在录音。
- src/ShuangpinIme.PhoneMic/MicSession.cs、Program.cs、Phone.html、PcmWorklet.js 在待命时等待开始信号，并缩短首个音频块。
- platforms/android-phone-mic/app/build.gradle 与 src/main/java/com/xiaoshuang/phonemic/ 下的 PinnedApi.java、MicService.java 更新为 0.5.0，启用等待开始信号和 40 毫秒首包。没有开启待命预录。
- tests/ShuangpinIme.Core.Tests/Program.cs、tests/PhoneMic.Serial/Program.cs 增加标点及开始信号测试。
- src/ShuangpinIme.Core/Models/ImeModels.cs 默认保留键盘原功能。上一轮未部署的 r7 代码保留在工作区，涉及 src/ShuangpinIme.Core/Engine/LenovoWebKey.cs、src/ShuangpinIme.Windows/App/ 下的 ImeHostApp.cs、ImeHostApp.Lenovo.cs 和 SettingsWindow.PhoneMic.cs。
- installer/XiaoShuangImeVoicePreview.iss、docs/windows-voice-input.md、docs/windows-phone-mic.md、docs/voice-r8-changes.md 更新发布名和使用说明。

## 验证

161 项核心测试通过。串口互通、连续取音、等待开始和断开测试通过。荣耀手机通过 USB 直连，实际执行新版手机网络代码，从电脑发出开始指令到收到 1280 字节合成音频并确认，用时 16 毫秒。未打开真实麦克风，该测量不包含设备启动、采集、识别和上屏时间。未替换已安装版本。
