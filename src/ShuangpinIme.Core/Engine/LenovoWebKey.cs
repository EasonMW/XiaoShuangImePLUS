namespace ShuangpinIme.Core.Engine;

// Recognize only the timed Win+R, Alt-numpad URL and Enter sequence of the Lenovo web key.
// No text buffer. Each numeric group is compared with the next constant character.
public sealed class LenovoWebKey
{
    public enum Action { Pass, MaskWin, Eat, ReplayRun, ReplayHeldR, Complete }
    private const string Firmware = "https://oneclick.lenovo.com.cn";
    private const string Alternate = "https://xbb.lenovo.com.cn";
    private const uint Win = 91, R = 82, Enter = 13;
    private long winTime = -1, last;
    private bool winDown, rDown, waiting, alt, enterUp;
    private int position, digits, number;
    private string address = Firmware;

    public bool Pending => waiting;
    public bool NeedsRelease => enterUp || rDown || alt;

    private void Reset()
    {
        waiting = false;
        digits = number = position = 0;
        address = Firmware;
    }

    public Action Timeout(long now)
    {
        if (!waiting || now - last <= (position == 0 && !alt ? 370 : 220)) return Action.Pass;
        bool replay = position == 0;
        Reset();
        if (!replay) return Action.Pass;
        if (!winDown) return Action.ReplayRun;
        if (rDown) { rDown = false; return Action.ReplayHeldR; }
        return Action.ReplayRun;
    }

    public Action Feed(uint key, bool down, long now, bool plainWin = true)
    {
        if (key == Enter && enterUp)
        {
            if (!down) enterUp = false;
            return Action.Eat;
        }
        if (key == Win || key == 92)
        {
            if (down)
            {
                if (!winDown) winTime = plainWin ? now : -1;
                winDown = true;
                // On repeated presses the keyboard can cut the previous URL short.
                if (position > 0) Reset();
            }
            else
            {
                winDown = false;
                winTime = -1;
                if (waiting && position == 0) last = now;
            }
            return Action.Pass;
        }
        if (key == R && rDown)
        {
            if (!down) rDown = false;
            return Action.Eat;
        }
        if (down && key == R && winDown && plainWin && winTime >= 0 && now-winTime is >= 12 and <= 65)
        {
            Reset();
            waiting = rDown = true;
            last = now;
            winTime = -1;
            return Action.MaskWin;
        }
        if (down) winTime = -1;
        if (!waiting)
        {
            if (alt && !down && key is 18 or 164 or 165) { alt = false; return Action.Eat; }
            return Action.Pass;
        }

        if (key is 18 or 164 or 165)
        {
            if (down && !winDown && !rDown && (position != 0 || now-last is >= 115 and <= 370))
            {
                alt = true;
                digits = number = 0;
                last = now;
                return Action.Eat;
            }
            if (!down && alt)
            {
                alt = false;
                last = now;
                char c = char.ToLowerInvariant((char)number);
                if (position == 8 && c == 'x') address = Alternate;
                if (digits is >= 2 and <= 4 &&
                    (position < address.Length ? address[position] == c : position == address.Length && c == '/'))
                {
                    position++;
                    return Action.Eat;
                }
                Reset();
                return Action.Eat;
            }
        }
        if (alt && key is >= 96 and <= 105)
        {
            if (down && ++digits <= 4) number = number * 10 + (int)key - 96;
            last = now;
            return Action.Eat;
        }
        if (down && key == Enter && !alt && position >= address.Length)
        {
            Reset();
            enterUp = true;
            return Action.Complete;
        }
        if (!down) return Action.Pass;
        bool ordinary = position == 0 && !alt;
        Reset();
        return ordinary ? Action.ReplayRun : Action.Pass;
    }
}
