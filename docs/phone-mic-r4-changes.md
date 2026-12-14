<!-- [GPT] -->
# [GPT] 手机麦克风 r4 交接记录

沿用设置中心的按钮、卡片和主题。在安卓 App 的连接方式下增加 USB 直连和蓝牙串口。网页模式继续使用网络连接。

## 改动文件

- src/ShuangpinIme.Windows/App/ 下的 SettingsWindow.cs、SettingsWindow.PhoneMic.cs、ImeHostApp.PhoneMic.cs
- src/ShuangpinIme.PhoneMic/ 下的 ShuangpinIme.PhoneMic.csproj、Program.cs、DesktopPanel.cs、DesktopPanel.Direct.cs、DesktopPanel.Embedded.cs、SerialMic.cs
- platforms/android-phone-mic/app/ 下的 build.gradle、src/main/AndroidManifest.xml，以及 src/main/java/com/xiaoshuang/phonemic/ 下的 MainActivity.java、Pairing.java、PinnedApi.java、MicService.java、SerialApi.java、SerialCodec.java
- tests/PhoneMic.Serial/ 下的 PhoneMic.Serial.csproj、Program.cs、SerialProbe.java、Test-Serial.ps1
- installer/XiaoShuangImeVoicePreview.iss、docs/windows-phone-mic.md、docs/phone-mic-r4-changes.md

## 验证与限制

Windows Native AOT 发布、安装包编译、安卓 APK 构建和签名比对通过。五种连接方式的组件测试通过。荣耀 GT Pro 通过 USB 转发、手机端配对解析及证书校验，回传 3,200 字节合成音频，转发已清理。COM59 可打开和释放。Java 与 C# 回环测试通过一秒合成音频及篡改拒绝检查。

尚未实测适配器的无线 SPP 双向透传、真实麦克风听写及新安装包的界面。串口采用 115200 8N1，需确认适配器支持该速率和经典蓝牙 SPP。USB 模式使用外部 adb.exe，本机已有该工具。保留现有安装版本。
