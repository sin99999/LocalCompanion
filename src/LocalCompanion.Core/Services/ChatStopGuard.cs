namespace LocalCompanion.Services;

public enum ChatStopReason
{
    ButtonClick,
    EscapeKey,
    WindowClosing,
    NewSend
}

/// <summary>送信直後の誤操作（連打・フォーカス移動・Esc 誤打）による即停止を防ぐ。</summary>
public static class ChatStopGuard
{
    public static readonly TimeSpan AccidentalGracePeriod = TimeSpan.FromMilliseconds(600);

    public static bool ShouldIgnoreAccidentalStop(
        ChatStopReason reason,
        long startedTickMs,
        long nowTickMs,
        TimeSpan? gracePeriod = null)
    {
        if (reason is not (ChatStopReason.ButtonClick or ChatStopReason.EscapeKey))
            return false;

        if (startedTickMs <= 0)
            return false;

        var elapsedMs = nowTickMs - startedTickMs;
        if (elapsedMs < 0)
            return false;

        var windowMs = (gracePeriod ?? AccidentalGracePeriod).TotalMilliseconds;
        return elapsedMs < windowMs;
    }
}
