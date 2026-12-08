internal sealed record DesktopControlState(int Epoch, bool Available);

internal sealed class DesktopSessionGate
{
    DesktopControlState state = new(0, false);

    internal DesktopControlState State => Volatile.Read(ref state);

    // The host capture worker owns transitions. The receiver only reads the snapshot.
    internal DesktopControlState? Observe(DesktopAvailability availability)
    {
        bool available = availability == DesktopAvailability.Interactive;
        var previous = State;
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
