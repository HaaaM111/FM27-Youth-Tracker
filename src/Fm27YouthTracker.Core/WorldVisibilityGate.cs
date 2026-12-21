namespace Fm27YouthTracker.Core;

/// <summary>Shows the overlay after the game world and save have stayed ready.</summary>
public sealed class WorldVisibilityGate
{
    private readonly double _delaySeconds;
    private double? _readySince;

    public WorldVisibilityGate(double delaySeconds = 1.25)
    {
        if (!double.IsFinite(delaySeconds) || delaySeconds < 0)
            throw new ArgumentOutOfRangeException(nameof(delaySeconds));
        _delaySeconds = delaySeconds;
    }

    public bool Update(bool worldActive, bool saveReady, double elapsedSeconds)
    {
        if (!worldActive || !saveReady || !double.IsFinite(elapsedSeconds))
        {
            _readySince = null;
            return false;
        }

        if (_readySince is null || elapsedSeconds < _readySince.Value)
            _readySince = elapsedSeconds;
        return elapsedSeconds - _readySince.Value >= _delaySeconds;
    }
}
