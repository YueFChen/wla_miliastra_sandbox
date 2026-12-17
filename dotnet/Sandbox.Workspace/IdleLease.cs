using System.Diagnostics;

// In-flight requests and a connected WPF editor take precedence over idle expiry.
internal sealed class IdleLease(TimeSpan timeout)
{
    private long lastActivity = Stopwatch.GetTimestamp();
    internal void Touch() => Interlocked.Exchange(ref lastActivity, Stopwatch.GetTimestamp());
    internal bool Expired(bool hasEditor) => !hasEditor && Stopwatch.GetElapsedTime(Interlocked.Read(ref lastActivity)) >= timeout;
}
