namespace TwoTone.Core.Detection;

/// <summary>
/// Turns per-frame samples of one slot into a stable <see cref="SlotState"/>.
/// </summary>
/// <remarks>
/// Two guards against flicker: hysteresis (a lit slot stays lit down to <see cref="DetectionThresholds.LitOff"/>)
/// and debouncing (unlit and unknown must hold for <see cref="DetectionThresholds.StableFrames"/> frames in a row).
/// Lit is accepted on the first frame: a buffered Varied Combo can light its slot for only a frame or two, and a
/// slot is never ≥ 30% prompt color by accident.
/// </remarks>
public sealed class SlotFilter
{
    private SlotState _candidate = SlotState.Unknown;
    private int _candidateFrames;

    public SlotFilter(DetectionThresholds thresholds) => Thresholds = thresholds;

    public DetectionThresholds Thresholds { get; set; }

    public SlotState State { get; private set; } = SlotState.Unknown;

    public SlotState Update(SlotSample sample)
    {
        SlotState raw = Classify(sample);
        if (raw == State)
        {
            _candidateFrames = 0;
            return State;
        }

        if (raw != _candidate)
        {
            _candidate = raw;
            _candidateFrames = 0;
        }

        int needed = raw == SlotState.Lit ? 1 : Thresholds.StableFrames;
        if (++_candidateFrames >= needed)
        {
            State = raw;
            _candidateFrames = 0;
        }

        return State;
    }

    /// <summary>
    /// Forgets the current state, e.g. after the game was in the background and the last reading is stale.
    /// </summary>
    public void Reset()
    {
        State = SlotState.Unknown;
        _candidate = SlotState.Unknown;
        _candidateFrames = 0;
    }

    private SlotState Classify(SlotSample sample)
    {
        double litThreshold = State == SlotState.Lit ? Thresholds.LitOff : Thresholds.LitOn;
        if (sample.ColorShare >= litThreshold) return SlotState.Lit;
        if (sample.GreyShare >= Thresholds.UnlitMinGrey) return SlotState.Unlit;
        return SlotState.Unknown;
    }
}
