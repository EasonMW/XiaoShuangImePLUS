<!-- [Gemini] -->
# [Gemini] 语音输入 r10：微信防标点吞字、识别提速与纠错词表、安卓锁屏保活与界面升级

## 1. 微信标点后文字被替换成符号的原因与修复

- **现象**：在微信 4.0（Qt6）中听写含标点语句时，标点紧邻的后一个汉字经常被重复替换成前一个标点（例如 `啊，你会用吗？怎么可能？` 变成 `啊，，会用吗？？么可能？`）。
- **根因**：
  1. 原上屏逻辑通过 `SendInput(KEYEVENTF_UNICODE)` 一次性向窗口灌入整段 `VK_PACKET` 事件流。微信 Qt6 窗口在处理全角标点（如 `，0xFF0C`、`？0xFF1F`）后的下一条 `VK_PACKET` 时会发生 `WM_CHAR` 配对错位/重复消费，把标点后的第一个字覆盖成标点本身。
  2. 此外，使用含 `Alt` 的默认快捷键（`Ctrl+Alt+V`）结束听写时，若热识别过快而修饰键尚未完全松开，或 `Alt` 松开触发菜单焦点，也可能造成首字丢失或误触发快捷键。
- **修复**：
  - [Win32.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/Native/Win32.cs) 与 [ImeHostApp.Dictation.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Dictation.cs)：
    - 上屏前非阻塞等待快捷键修饰键（Ctrl/Alt/Shift/Win）全部松开；拦截含 `Alt`/`Win` 的听写快捷键时发送虚键 mask（`0xE8`）避免菜单焦点干扰。
    - 对 GUI 应用（含微信、浏览器、飞书、编辑器等）改为**无痕剪贴板粘贴**：完整备份原剪贴板内存格式 → 写入目标文本并附带 `ExcludeClipboardContentFromMonitorProcessing`、`CanIncludeInClipboardHistory = 0`、`CanUploadToCloudClipboard = 0` 屏蔽 Win+V 历史记录污染 → 发送 `Ctrl+V` 原子上屏 → 240 ms 后校验序列号未变更再无感恢复原剪贴板。
    - 对老式终端（`ConsoleWindowClass`）或剪贴板被占用时自动回退到按标点分片、带短暂间隔的 `SendUnicodeTextSafe`。

## 2. 识别速度与识别效果优化

- **音频前处理与首尾字保护**（[Program.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Voice/Program.cs)）：
  - 增加去直流偏置（DC Removal）与底噪能量门限，避免静音/空调声产生幻觉文字。
  - 增加温和自动增益（Soft AGC，最高 6×，防止爆音），提升轻声/远场识别率。
  - 统一给每段音频首尾各填充 **200 ms 静音**，从根源消除 SenseVoice LFR 特征窗在起音与收尾处截断首/尾字及误吐句首标点的问题，同时省去旧版出错后的二次重复推理耗时。
  - 推理线程调整为 `Clamp(ProcessorCount / 2, 2, 6)` 并显式配置 `Language = "auto"`；电脑采集缓冲由 40 ms 降至 25 ms。
- **分段与预热提速**（[ImeHostApp.Dictation.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Dictation.cs)、[ImeHostApp.Voice.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Voice.cs)、[ImeHostApp.PhoneMic.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.PhoneMic.cs)）：
  - 手机连上后自动 `PrewarmVoice()` 静默预热识别进程，空闲保留延长至 5 分钟，首句即可享受百毫秒级热识别。
  - 停顿分段改用 RMS 能量检测，停顿 520 ms 且满 2.4 秒即可送入后台并行识别；手机音频拉取周期由 120 ms 缩短至 70 ms。

## 3. 新增语音纠错 / 模糊替换词表

- [DictationText.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Core/Text/DictationText.cs)、[ImeModels.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Core/Models/ImeModels.cs)、[ImeHostApp.Voice.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Voice.cs)：
  - 支持将易识别错的词或同音字映射到正确词，一行支持多词变体（如 `小霜/小爽=小双`、`gbt=GPT`、`微新/威信=微信`）。
  - 采用**最长匹配优先 + 单遍前向扫描**，不会出现链式误替换；纯英文规则忽略大小写且校验单词边界（如 `ai=AI` 不误伤 `mail`）。
  - 词表保存于用户配置目录 `voice_corrections.txt`，记事本修改保存后自动热加载生效；设置中心新增「语音输入 → 纠错词表」子页，支持开关、查看分页、一键删除、记事本编辑、剪贴板快速导入和填入示例。

## 4. 安卓 App 后台与锁屏保活（v0.6.0）

- [MicSession.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.PhoneMic/MicSession.cs)：
  - 取消 20 分钟硬断线限制：心跳（`Poll`）与音频上传（`Append`）均自动滑动续期 2 小时并刷新在线心跳时间（修复持续上传音频超过 10 秒因 `pollAt` 未刷新被误判离线导致录音自动中断的问题）；在线判活容忍窗由 3 秒放宽至 10 秒；待命长轮询延长至 4 秒（电脑按快捷键仍 0 ms 立即唤醒），显著降低锁屏唤醒耗电。
- [AndroidManifest.xml](file:///c:/Users/admin/Desktop/小双输入法PLUS/platforms/android-phone-mic/app/src/main/AndroidManifest.xml)、[PinnedApi.java](file:///c:/Users/admin/Desktop/小双输入法PLUS/platforms/android-phone-mic/app/src/main/java/com/xiaoshuang/phonemic/PinnedApi.java)、[MicService.java](file:///c:/Users/admin/Desktop/小双输入法PLUS/platforms/android-phone-mic/app/src/main/java/com/xiaoshuang/phonemic/MicService.java)、[MainActivity.java](file:///c:/Users/admin/Desktop/小双输入法PLUS/platforms/android-phone-mic/app/src/main/java/com/xiaoshuang/phonemic/MainActivity.java)：
  - **修复 Keep-Alive 连接复用**：移除每次请求末尾强制 `disconnect()` 拆 TLS Socket 的问题，延迟与耗电大幅下降。
  - **采集与上传解耦 + 硬件降噪/AGC**：独立上传线程 + 缓冲队列，网络抖动不丢帧；自动启用系统 `NoiseSuppressor` 和 `AutomaticGainControl`。
  - **锁屏双锁与自愈重连**：`PARTIAL_WAKE_LOCK` 自动周期续期 + `WifiLock (WIFI_MODE_FULL_LOW_LATENCY)` 防止锁屏 Wi-Fi 休眠；Android 14/15 规范 3 参数 `startForeground(..., FOREGROUND_SERVICE_TYPE_MICROPHONE)`；临时网络抖动时自动指数退避重连最长 2 分钟（不再一次超时直接退出服务）。
  - **一键忽略电池优化引导**：主页显示保活状态卡片，未豁免时一键跳转系统忽略电池优化授权。

## 5. 设置中心与悬浮窗体验改进

- [SettingsWindow.PhoneMic.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/SettingsWindow.PhoneMic.cs)、[SettingsWindow.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/SettingsWindow.cs)：
  - 弱化「联想键」按钮权重，恢复听写快捷键卡片通用说明。
  - 多选开关统一加 `✓ / ○` 状态标识，循环选项加 `▾` 指示；非「智能混合」模式自动置灰禁用「长按判定」。
- [ImeHostApp.VoiceOverlay.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.VoiceOverlay.cs)：
  - 手动确认模式与长句已上屏预览自动将悬浮窗宽度由 316 px 扩至 440 px，最多展示 34 字。
- [ImeHostApp.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.cs)：
  - 托盘「手机麦克风...」菜单改为仅在安装对应组件时显示。

## 6. 验证结果

- `tests/ShuangpinIme.Core.Tests`：**173 passed, 0 failed**（含新增的 6 项语音模糊纠错词表测试）。
- `tests/PhoneMic.Serial`：Java/C# 串口加密帧、65 秒连续取音、4 秒长轮询 0 ms 唤醒与断开测试全部通过。
- Windows Native AOT（`XiaoShuangIme.exe`）+ `XiaoShuangVoice.exe` + `XiaoShuangPhoneMic.exe` 发布通过，安装包构建完成：`artifacts/XiaoShuangImePLUS_VoicePreview_Setup_3.3.1-r10_win-x64.exe`。
- 安卓 0.6.0 APK 构建通过：`artifacts/XiaoShuang-PhoneMic-0.6.0-debug.apk`。
- 未覆盖现有已安装版本，实机微信上屏与真机锁屏待命待你安装 r10 与 0.6.0 后实测反馈。
