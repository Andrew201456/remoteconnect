internal enum DesktopPauseReason { Unspecified, Locked, SystemPrompt, Unavailable }

internal sealed record DesktopControlState(int Epoch, bool Available,
    [property: System.Text.Json.Serialization.JsonIgnore(Condition=System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    DesktopPauseReason Reason=DesktopPauseReason.Unspecified)
{
    internal DesktopControlState DescribePause(DesktopAvailability probe, bool? locked) =>
        Available ? this : this with
        {
            Reason = probe == DesktopAvailability.Unknown
                ? DesktopPauseReason.Unavailable
                : locked switch
                {
                    true => DesktopPauseReason.Locked,
                    false => DesktopPauseReason.SystemPrompt,
                    null => DesktopPauseReason.Unavailable
                }
        };

    // Display metadata only: a correction cannot open the input gate or change epoch.
    internal bool IsPauseCorrectionFor(DesktopControlState previous) =>
        !Available && !previous.Available && Epoch > 0 && Epoch == previous.Epoch &&
        Reason != previous.Reason && Reason is DesktopPauseReason.Locked or DesktopPauseReason.SystemPrompt or DesktopPauseReason.Unavailable;
}

internal sealed class DesktopSessionGate
{
    internal const int ResumeStableMs = 240;
    DesktopControlState state = new(0, false);
    long? interactiveSince;
    int readyEpoch;

    // Only the capture worker publishes readiness. A desktop probe alone cannot
    // authorize input before a fresh full frame exists for this epoch.
    internal void FrameReady(int epoch)
    {
        var current=State;
        if(current.Available&&epoch==current.Epoch)Volatile.Write(ref readyEpoch,epoch);
    }

    internal DesktopControlState State => Volatile.Read(ref state);

    // The host capture worker owns transitions. The receiver only reads the snapshot.
    // Protected still pauses the negotiated gate. Production probes keep UAC open by
    // reporting Interactive from DesktopAvailabilityCheck when the secure helper is present.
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
        return current.Available && Volatile.Read(ref readyEpoch)==current.Epoch && (!negotiated || epoch == current.Epoch);
    }
}
