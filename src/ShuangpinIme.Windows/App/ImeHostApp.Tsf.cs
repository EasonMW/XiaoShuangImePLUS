using System.Buffers.Binary;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using ShuangpinIme.Core.Models;
using ShuangpinIme.Core.Text;
using static ShuangpinIme.Windows.Native.Win32;

namespace ShuangpinIme.Windows.App;

internal sealed partial class ImeHostApp
{
    // The fixed little-endian request header and UTF-16 reply match TsfPipe.h.
    private const uint TsfMagic = 0x31545358; // XST1
    private const int TsfRequestSize = 52;
    private const int TsfTextLimit = 1024;
    private const int TsfSpellingLimit = 128;
    private const uint TsfCaretValid = 1, TsfShift = 2, TsfCaps = 4, TsfShortcut = 8;
    private const uint TsfChinese = 1, TsfEaten = 2, TsfCommit = 4, TsfWantLayout = 8;
    private const uint TsfSync = 1, TsfKey = 2, TsfToggle = 3;

    private readonly bool _useTsf;
    private TsfPeer? _tsfSession;
    private long _tsfLastSeen;
    private RECT? _tsfCaret;
    private TsfSelection? _tsfPending;

    private sealed record TsfPeer(uint ProcessId);
    private sealed record TsfSelection(int Index, int Page, string Text, bool Sent);
    private readonly record struct TsfRequest(uint Command, uint ThreadId, uint Flags, nint Window,
        long Deadline, uint Value, RECT Caret);
    private readonly record struct TsfReply(uint Flags, string Preedit, string Commit);

    private void StartTsfHost()
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not { } sid || !ProcessIdToSessionId((uint)Environment.ProcessId, out uint session))
            return;

        string pipeName = $@"LOCAL\XiaoShuangIme.Tsf.v1.{sid.Value}.{session}";
        var cancellation = _shutdown.Token;
        for (int i = 0; i < 4; i++)
            _ = Task.Run(() => TsfTransport.ListenAsync(this, pipeName, session, cancellation), cancellation);
    }

    private Task<TsfReply?> DispatchTsfAsync(TsfPeer peer, TsfRequest request)
    {
        var completion = new TaskCompletionSource<TsfReply?>(TaskCreationOptions.RunContinuationsAsynchronously);
        PostToUi(() =>
        {
            try
            {
                completion.SetResult(HandleTsfRequest(peer, request));
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.TraceError("TSF host request failed: {0}", ex.GetType().Name);
                ResetTsfSession();
                completion.TrySetResult(null);
            }
        });
        return completion.Task;
    }

    private TsfReply? HandleTsfRequest(TsfPeer peer, TsfRequest request)
    {
        long now = Environment.TickCount64;
        if (request.Deadline <= now || request.Deadline > now + 100 ||
            request.Command is < TsfSync or > TsfToggle)
            return null;

        RefreshInputTarget();
        if (request.Window == 0 || request.ThreadId == 0 ||
            GetWindowThreadProcessId(request.Window, out uint viewPid) != request.ThreadId ||
            viewPid != peer.ProcessId || FocusedInputWindow == 0 ||
            GetWindowThreadProcessId(FocusedInputWindow, out uint focusPid) != request.ThreadId ||
            viewPid != focusPid ||
            IsPasswordEdit(_inputTarget.Focus))
            return null;

        bool becameActive = !ReferenceEquals(_tsfSession, peer);
        if (becameActive)
        {
            ResetTsfSession();
            _tsfSession = peer;
            UpdateLearningTarget();
            UpdateTrayTip();
        }
        _tsfLastSeen = now;

        RECT? caret = (request.Flags & TsfCaretValid) != 0 ? request.Caret : null;
        bool redraw = becameActive || !Nullable.Equals(_tsfCaret, caret);
        _tsfCaret = caret;

        bool eaten = false;
        if (request.Command == TsfToggle)
        {
            ToggleTsfChinese();
            redraw = true;
        }
        else if (request.Command == TsfSync && request.Value != 0)
        {
            FinishTsfCommit(request.Value == 1);
            redraw = true;
        }

        bool chinese = _config.ImeEnabled && _engine.IsChineseMode;
        if (chinese && request.Command == TsfKey && _tsfPending?.Sent != true)
        {
            // A queued click already identifies the visible candidate. Let the DLL
            // fetch it on its own edit session unless this key supersedes the click.
            _tsfPending = null;
            eaten = HandleTsfKey(request.Value, request.Flags);
            redraw = true;
        }

        string commit = "";
        if (chinese && _tsfPending is { Sent: false } pending &&
            (request.Command == TsfSync || eaten))
        {
            commit = pending.Text;
            _tsfPending = pending with { Sent = true };
            redraw = true;
        }

        var state = _engine.GetViewState();
        string preedit = chinese && commit.Length == 0 && state.RawInput.Length > 0
            ? state.PreeditDisplay : "";
        if (preedit.Length > TsfTextLimit || commit.Length > TsfTextLimit)
            return null;

        if (redraw)
            PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);

        uint flags = (chinese ? TsfChinese : 0) | (eaten ? TsfEaten : 0) |
                     (commit.Length > 0 ? TsfCommit : 0) |
                     (chinese && (state.RawInput.Length > 0 || state.IsAssociationMode) ? TsfWantLayout : 0);
        return new TsfReply(flags, preedit, commit);
    }

    private bool HandleTsfKey(uint key, uint flags)
    {
        bool shift = (flags & TsfShift) != 0;
        bool composing = _engine.HasActiveComposition;
        if ((flags & TsfShortcut) != 0)
        {
            _engine.ResetInputContext();
            return false;
        }

        if (!shift && (((flags & TsfCaps) == 0 && key is >= 'A' and <= 'Z') ||
            (composing && key == VK_OEM_1 && _engine.ActiveScheme.ShowSemicolonKey) ||
            (composing && key == VK_OEM_7 && _engine.InputMode is
                InputMode.HybridShuangpinAndQuanpin or InputMode.QuanpinOnly or InputMode.WubiAndPinyin)))
        {
            if (_engine.RawInput.Length >= TsfSpellingLimit) return true;
            _stats.RecordKeystroke();
            _engine.ProcessChar(key switch { VK_OEM_1 => ';', VK_OEM_7 => '\'', _ => (char)(key + ('a' - 'A')) });
            return true;
        }

        var state = _engine.GetViewState();
        if (!shift && key is >= '1' and <= '9' &&
            (composing || state.IsAssociationMode))
        {
            QueueTsfCandidate((int)(key - '1'), state);
            return composing || _tsfPending is not null;
        }

        if (!composing)
        {
            if (key == VK_BACK)
            {
                _engine.NotifyPostCommitBackspace();
                _engine.DismissAssociation();
                return false;
            }

            _engine.EndHabitSentence();
            _engine.DismissAssociation();

            char? ascii = TryMapVkToAscii(key, shift);
            if (ascii is { } ch)
            {
                if (_config.ChinesePunctuation && _textTransform.MapChinesePunctuation(ch) is { } cnPunct)
                {
                    _tsfPending = new TsfSelection(-2, 0, cnPunct, false);
                    return true;
                }
                if (_config.FullWidthMode && (ch == ' ' || (ch >= 0x21 && ch <= 0x7E)))
                {
                    _tsfPending = new TsfSelection(-2, 0, TextTransform.ToFullWidth(ch.ToString()), false);
                    return true;
                }
            }
            return false;
        }

        switch (key)
        {
            case VK_SPACE when !shift && state.Candidates.Count > 0:
                QueueTsfCandidate(state.HighlightIndex, state);
                return true;
            case VK_RETURN or VK_SPACE when !shift:
                _tsfPending = new TsfSelection(-1, 0, _engine.RawInput, false);
                return true;
            case VK_ESCAPE:
                _engine.Clear();
                return true;
            case VK_BACK:
                _stats.RecordBackspace();
                _engine.Backspace();
                return true;
            case VK_OEM_MINUS or VK_OEM_COMMA or VK_OEM_4 or VK_PRIOR when !shift:
                _engine.PrevPage();
                return true;
            case VK_OEM_PLUS or VK_OEM_PERIOD or VK_OEM_6 or VK_NEXT when !shift:
                _engine.NextPage();
                return true;
            case VK_LEFT or VK_UP when !shift:
                _engine.MoveHighlight(-1);
                return true;
            case VK_RIGHT or VK_DOWN when !shift:
                _engine.MoveHighlight(1);
                return true;
            default:
                _engine.ResetInputContext();
                return false;
        }
    }

    private void QueueTsfCandidate(int index, ImeViewState state)
    {
        if (_tsfPending is null && (uint)index < (uint)state.Candidates.Count &&
            state.Candidates[index].Text is { Length: > 0 and <= TsfTextLimit } output)
            _tsfPending = new TsfSelection(index, state.PageIndex, output, false);
    }

    private void FinishTsfCommit(bool inserted)
    {
        if (_tsfPending is not { Sent: true } pending) return;
        _tsfPending = null;
        if (!inserted) { _engine.ResetInputContext(); return; }
        if (pending.Index == -2) return;
        if (pending.Index < 0) { _engine.CommitRawEnglish(); return; }

        var state = _engine.GetViewState();
        if (state.PageIndex == pending.Page &&
            _engine.SelectCandidate(pending.Index, output => output == pending.Text) is { } text)
        {
            _stats.RecordCommit(text.Length, isFirstChoice: pending.Page == 0 && pending.Index == 0);
            _stats.SaveIfDirty(_statsPath);
        }
        else
        {
            _engine.ResetInputContext();
        }
    }

    private void ToggleTsfChinese()
    {
        bool chinese = !_config.ImeEnabled || !_engine.IsChineseMode;
        _config.ImeEnabled = true;
        _tsfPending = null;
        ApplyChineseMode(chinese);
        UpdateTrayTip();
        SaveConfig();
        PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
    }

    private void ResetTsfSession()
    {
        if (_tsfSession is null) return;
        _tsfSession = null;
        _tsfCaret = null;
        _tsfPending = null;
        _engine.ResetInputContext();
        UpdateTrayTip();
        PostMessageW(_hudHwnd, WM_REFRESH_UI, 0, 0);
    }

    // Kept outside the unsafe window class so pipe reads can await I/O.
    private static partial class TsfTransport
    {
        public static async Task ListenAsync(ImeHostApp host, string name, uint session, CancellationToken cancellation)
        {
            while (!cancellation.IsCancellationRequested)
            {
                TsfPeer? peer = null;
                try
                {
                    using var pipe = new NamedPipeServerStream(name, PipeDirection.InOut, 4, PipeTransmissionMode.Byte,
                        PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                    await pipe.WaitForConnectionAsync(cancellation).ConfigureAwait(false);
                    if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out uint pid) || pid == 0 ||
                        !GetNamedPipeClientSessionId(pipe.SafePipeHandle, out uint clientSession) || clientSession != session)
                        continue;

                    peer = new TsfPeer(pid);
                    var request = new byte[TsfRequestSize];
                    while (!cancellation.IsCancellationRequested)
                    {
                        using var readTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
                        readTimeout.CancelAfter(1500);
                        await pipe.ReadExactlyAsync(request, readTimeout.Token).ConfigureAwait(false);
                        if (BinaryPrimitives.ReadUInt32LittleEndian(request) != TsfMagic) break;
                        var reply = await host.DispatchTsfAsync(peer, Decode(request))
                            .WaitAsync(TimeSpan.FromMilliseconds(100), cancellation).ConfigureAwait(false);
                        if (reply is not { } response) break;
                        readTimeout.CancelAfter(100);
                        await pipe.WriteAsync(Encode(response), readTimeout.Token).ConfigureAwait(false);
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or TimeoutException or OperationCanceledException)
                {
                    if (peer is null && !cancellation.IsCancellationRequested)
                    {
                        try { await Task.Delay(250, cancellation).ConfigureAwait(false); }
                        catch (OperationCanceledException) { }
                    }
                }
                finally
                {
                    if (peer is not null)
                    {
                        host.PostToUi(() =>
                        {
                            if (ReferenceEquals(host._tsfSession, peer)) host.ResetTsfSession();
                        });
                    }
                }
            }
        }

        private static TsfRequest Decode(ReadOnlySpan<byte> data) => new(
            BinaryPrimitives.ReadUInt32LittleEndian(data[4..]), BinaryPrimitives.ReadUInt32LittleEndian(data[8..]),
            BinaryPrimitives.ReadUInt32LittleEndian(data[12..]), (nint)BinaryPrimitives.ReadUInt64LittleEndian(data[16..]),
            BinaryPrimitives.ReadInt64LittleEndian(data[24..]), BinaryPrimitives.ReadUInt32LittleEndian(data[32..]), new RECT
            {
                Left = BinaryPrimitives.ReadInt32LittleEndian(data[36..]),
                Top = BinaryPrimitives.ReadInt32LittleEndian(data[40..]),
                Right = BinaryPrimitives.ReadInt32LittleEndian(data[44..]),
                Bottom = BinaryPrimitives.ReadInt32LittleEndian(data[48..])
            });

        private static byte[] Encode(TsfReply reply)
        {
            var data = new byte[16 + 2 * (reply.Preedit.Length + reply.Commit.Length)];
            BinaryPrimitives.WriteUInt32LittleEndian(data, TsfMagic);
            BinaryPrimitives.WriteUInt32LittleEndian(data.AsSpan(4), reply.Flags);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(8), reply.Preedit.Length);
            BinaryPrimitives.WriteInt32LittleEndian(data.AsSpan(12), reply.Commit.Length);
            Encoding.Unicode.GetBytes(reply.Preedit, data.AsSpan(16));
            Encoding.Unicode.GetBytes(reply.Commit, data.AsSpan(16 + 2 * reply.Preedit.Length));
            return data;
        }

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetNamedPipeClientProcessId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint pid);

        [LibraryImport("kernel32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetNamedPipeClientSessionId(Microsoft.Win32.SafeHandles.SafePipeHandle pipe, out uint session);
    }

    [LibraryImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool ProcessIdToSessionId(uint pid, out uint session);
}
