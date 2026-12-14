internal enum DesktopPauseReason { Unspecified, Locked, SystemPrompt, Unavailable }

internal sealed record DesktopControlState(int Epoch, bool Available,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    DesktopPauseReason Reason=DesktopPauseReason.Unspecified)
{
    internal DesktopControlState DescribePause(DesktopAvailability probe, bool locked) =>
        Available ? this : this with { Reason = locked ? DesktopPauseReason.Locked :
            probe == DesktopAvailability.Protected ? DesktopPauseReason.SystemPrompt : DesktopPauseReason.Unavailable };
}

internal sealed class DesktopSessionGate
{
    internal const int ResumeStableMs = 240;
    DesktopControlState state = new(0, false);
    long? interactiveSince;

    internal DesktopControlState State => Volatile.Read(ref state);

    // The host capture worker owns transitions. The receiver only reads the snapshot.
    internal DesktopControlState? Observe(DesktopAvailability availability, long now)
    {
        bool available = availability == DesktopAvailability.Interactive;
        var previous = State;
        if (!available)
            interactiveSince = null;
        else if (previous is { Epoch: > 0, Available: false }) {
            // The input desktop can briefly look available while sign-in or UAC is switching.
            interactiveSince ??= now;
            if (now - interactiveSince.Value < ResumeStableMs) return null;
        }
        if (previous.Epoch != 0 && previous.Available == available) return null;
        var next = new DesktopControlState(checked(previous.Epoch + 1), available);
        Volatile.Write(ref state, next);
        return next;
    }

    internal bool AllowsInput(int epoch, bool negotiated)
    {
        var current = State;
        return current.Available && (!negotiated || epoch == current.Epoch);
    }
}
