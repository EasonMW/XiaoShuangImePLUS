<!-- [GPT] -->
# Windows 本地语音输入（试用）

<!-- [GPT] -->
## 听写设置（r6）

在设置中心打开「语音输入 → 听写设置」，点「修改」，按下再松开要使用的键。支持单键、带修饰键的组合、F1 到 F24、浏览器键、多媒体键和鼠标侧键。Esc 取消。绑定单键可能使原功能不可用，遇到冲突请核对提示。厂商键必须由 Windows 报告为独立按键。若厂商驱动直接启动网页或发送一串宏，可在厂商软件中将它映射为未使用的 F13 等键后再绑定。无法保证系统保留键可用。

点击切换模式按一次开始、再按一次结束。按住说话模式按下录音、松开识别。默认智能混合模式在按下时立即录音，短按按点击切换处理，按住至少 300 毫秒后松开自动识别。点击时长可以循环调整阈值。

<!-- [GPT] -->
默认不限时，也可以选 30 秒、1 分钟、3 分钟或 5 分钟。录音时语音处理进程分批识别。开启停顿分段后会优先在停顿处切分，连续说话时最长每 24 秒处理一次。长句可能在词中间切开。开启自动标点时去除错误的前导标点和重复句号，简短聊天短语不强加句号。关闭后还会清理常见语句标点，保留小数点、时间和网址中的常用分隔符。关闭自动上屏时，回车确认、Esc 放弃。切换输入位置会停止录音，并禁止把结果发送到其他窗口。

自动选择优先使用在线手机，未连接时使用电脑。点设备名称循环选择麦克风，点击「测试音量」只测电平，最长 10 秒。悬浮提示默认开启，显示录音时间、音量及识别状态。关闭后仍保留手动确认提示。音频在本机识别，程序不写入录音文件。

<!-- [GPT] -->
在仓库根目录执行。先退出已运行的小双输入法，然后运行发布目录里的测试版；不必覆盖已安装的版本。

```powershell
dotnet publish src/ShuangpinIme.Windows -c Release -r win-x64 -p:RuntimeFrameworkVersion=10.0.16
$hostDir = Join-Path $PWD 'src\ShuangpinIme.Windows\bin\Release\net10.0-windows\win-x64\publish'
$voiceDir = Join-Path $hostDir 'voice'
dotnet publish src/ShuangpinIme.Voice -c Release -r win-x64 --self-contained true -p:RuntimeFrameworkVersion=10.0.16 -o $voiceDir
$modelDir = Join-Path $voiceDir 'model'
New-Item -ItemType Directory -Path $modelDir -Force | Out-Null
$existing = Join-Path $HOME 'Desktop\输入\data\models\sense-voice'
Copy-Item -LiteralPath (Join-Path $existing 'model.int8.onnx'),(Join-Path $existing 'tokens.txt') -Destination $modelDir
```

可先用已有 16 kHz、16 位、单声道 PCM WAV（不超过 30 秒）验证音频到文字，不打开麦克风：

```powershell
& (Join-Path $voiceDir 'XiaoShuangVoice.exe') $modelDir '你的测试.wav'
```

返回 TEXT 和 Base64 编码的 UTF-8 文本（仅用于进程间传输）。再用记事本测试完整快捷键流程和切换焦点后的行为。手机连接方式见 windows-phone-mic.md。

<!-- [GPT] -->
## 内测 r5 性能

第一次听写时并行加载模型，后续听写复用同一个识别进程。空闲约 3 分钟或退出输入法后释放模型。录音期间不会持续输出文字。模型未就绪时，首次短句仍可能需要等待。


<!-- [GPT] -->
## 联想网址键（r7）

在「语音输入 → 听写设置」的快捷键卡片右下角点击「联想键」切换模式。r7 默认「只屏蔽」阻止联想网址宏；「听写」在完整宏结束时切换录音；「原功能」关闭该识别逻辑。绑定听写模式时仍可使用原快捷键。小双退出后不会修改键盘固件或系统设置。r8 默认保留键盘原功能。

实测键盘先发 Win+R，再用 Alt 数字码输入 https://oneclick.lenovo.com.cn 并回车。完整宏约 1.9 秒，按一次触发一次，无法按物理松开时间确认。该逻辑按信号序列匹配，不按键盘设备 ID 区分。相似时序的手动 Win+R 最多需多等约 0.4 秒。普通网址输入和直接访问网站不受限制。


<!-- [GPT] -->
## 听写起点（r8）

手机端配合安卓 0.5.0 使用。按下快捷键后，等待悬浮窗从「麦克风准备中」变成「正在录音」再开始说话。电脑收到首个音频块后才显示录音状态。手机在待命期间等待开始指令，不提前录制。未采集到的声音无法从识别文本恢复。
