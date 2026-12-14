<!-- [Gemini] -->
# [Gemini] v3.4.1 语音听写质量与悬浮窗体验优化

## 变更内容

1. **彻底消除结尾英文单词幻觉（`Yeah.` / `Okay.`）**
   - [Program.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Voice/Program.cs)：
     - SenseVoice 默认解码语言改为 `zh`（仍完整支持中英混说），关闭多语言自动检测在尾噪上触发的英语幻觉分类。
     - 升级音频前处理为逐帧（20 ms）持续语音活动校验（要求 `activeFrames >= 4`、`maxConsecutiveActive >= 3`、`peak >= 0.016`、`rms >= 0.0032`），过滤键盘敲击与呼气短脉冲；Soft AGC 上限由 6× 收敛至 3× 且仅对有效轻声人声生效。
   - [ImeHostApp.Dictation.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Dictation.cs)：
     - `VoiceSegments` 新增连续有效语音帧判定（`speechRun >= 4` 才标记 `hasSpeech`），丢弃切段后的纯静音/按键尾段；停顿切分门限调整为 640 ms（满 2.8 s）。

2. **新增基于雾凇词库的同音/近音成语与固定词组后纠错**
   - [VoicePhraseCorrector.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Core/Text/VoicePhraseCorrector.cs)：
     - 直接复用内存中的 `LexiconStore`（雾凇 100 万词库）懒加载构建汉字拼音反查表，支持四字成语/固定词组精确同音与单处近音（平翘舌、前后鼻音、n/l、f/h）纠错，以及高置信三字熟语纠错。
     - 内置多重防误杀保护（原词保护、2+2/1+3/3+1 词组保护、左右跨界词保护、候选显著性比值保护），耗时 < 1 ms、零额外模型体积。
   - [ImeHostApp.Dictation.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Dictation.cs) 与 [ImeHostApp.Voice.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Voice.cs)：接入听写后处理管线（位于自定义纠错词表之前，用户自定义词表保持最高优先级）。

3. **悬浮窗快速出现、上屏即瞬隐**
   - [ImeHostApp.VoiceOverlay.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.VoiceOverlay.cs)、[ImeHostApp.Dictation.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.Dictation.cs)、[ImeHostApp.VoiceKeys.cs](file:///c:/Users/admin/Desktop/小双输入法PLUS/src/ShuangpinIme.Windows/App/ImeHostApp.VoiceKeys.cs)：
     - 去掉「已上屏」2.1 秒残留提示和 350 ms 退出延迟，新增 `HideVoiceOverlay()` 在文本上屏或按 Esc 取消后立即隐藏悬浮窗；刷新定时器提速至 60 ms。

## 验证

- `tests/ShuangpinIme.Core.Tests`：**189 passed, 0 failed**（含 16 项真实雾凇大词库成语/熟语纠错与日常口语零误杀回归测试）。
- Windows Native AOT + `XiaoShuangVoice.exe` + 正式版 `XiaoShuangImePLUS_Setup_3.4.1.exe` 构建通过。
