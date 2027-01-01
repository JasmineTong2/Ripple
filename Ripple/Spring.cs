namespace Ripple;

/// <summary>A damped spring; a damping ratio below 1 gives the slight overshoot.</summary>
internal sealed class Spring(double value, double stiffness, double dampingRatio)
{
    private readonly double _damping = 2 * dampingRatio * Math.Sqrt(stiffness);
    private double _velocity;

    public double Value { get; private set; } = value;
    public double Target { get; set; } = value;
    public bool Settled => Value == Target && _velocity == 0;

    /// <summary>Gives it a shove; it swings back to the target by itself.</summary>
    public void Push(double velocity) => _velocity += velocity;

    public void Step(double seconds)
    {
        const double h = 1 / 480.0; // small fixed steps keep it stable at any refresh rate
        for (double t = 0; t < seconds; t += h)
        {
            double dt = Math.Min(h, seconds - t);
            _velocity += ((Target - Value) * stiffness - _velocity * _damping) * dt;
            Value += _velocity * dt;
        }
        if (Math.Abs(Target - Value) < 0.05 && Math.Abs(_velocity) < 0.5)
        {
            Value = Target;
            _velocity = 0;
        }
    }
}
