namespace SotoLabs.Game;

public enum GameState
{
    Ready,
    Playing,
    GameOver
}

public sealed class Gate
{
    public double X { get; set; }
    public double GapCenter { get; init; }
    public bool Passed { get; set; }

    public double GapTop => GapCenter - RocketHopEngine.GapSize / 2;
    public double GapBottom => GapCenter + RocketHopEngine.GapSize / 2;
}

/// <summary>
/// Game rules for Rocket Hop: gravity pulls the rocket down, thrust pushes it up,
/// and the player scores a point for every barrier gap they fly through.
/// All units are in the 400 × 600 game world; time is in seconds.
/// </summary>
public sealed class RocketHopEngine
{
    public const double Width = 400;
    public const double Height = 600;
    public const double GroundY = 540;

    public const double RocketX = 110;
    public const double RocketRadius = 13;

    public const double GateWidth = 64;
    public const double GapSize = 165;
    public const double GateSpacing = 220;

    private const double Gravity = 1400;
    private const double ThrustVelocity = -400;
    private const double MaxFallSpeed = 650;
    private const double ScrollSpeed = 150;
    private const double MaxFrameTime = 1.0 / 30;
    private const double RestartDelay = 0.6;
    private const double ThrustFlameTime = 0.15;
    private const double EdgeMargin = 70;
    private const double MaxGapShift = 180;
    private const double HitboxForgiveness = 0.85;

    private readonly Random random = new();
    private readonly List<Gate> gates = [];
    private double gameOverTime;
    private double thrustTimer;

    public RocketHopEngine() => Reset();

    public GameState State { get; private set; }
    public double RocketY { get; private set; }
    public double Velocity { get; private set; }
    public int Score { get; private set; }

    /// <summary>Total distance scrolled, used for parallax scenery.</summary>
    public double Distance { get; private set; }

    public double Time { get; private set; }
    public IReadOnlyList<Gate> Gates => gates;

    public bool IsThrusting { get; private set; }
    public bool CanRestart => State == GameState.GameOver && Time - gameOverTime >= RestartDelay;
    public double TimeSinceGameOver => State == GameState.GameOver ? Time - gameOverTime : 0;

    /// <summary>Rocket rotation in degrees: nose up when climbing, nose down when falling.</summary>
    public double Tilt => State == GameState.Ready ? 0 : Math.Clamp(Velocity / 12, -25, 70);

    public void Thrust()
    {
        switch (State)
        {
            case GameState.Ready:
                State = GameState.Playing;
                ApplyThrust();
                break;
            case GameState.Playing:
                ApplyThrust();
                break;
            case GameState.GameOver when CanRestart:
                Reset();
                break;
        }
    }

    public void Reset()
    {
        gates.Clear();
        State = GameState.Ready;
        RocketY = Height / 2 - 40;
        Velocity = 0;
        Score = 0;
        thrustTimer = 0;
        IsThrusting = false;
    }

    /// <summary>Advances the game by <paramref name="deltaSeconds"/>. Returns true on the frame the rocket crashes.</summary>
    public bool Update(double deltaSeconds)
    {
        // Clamp long frames (e.g. after switching tabs) so the rocket can't tunnel through barriers.
        var dt = Math.Clamp(deltaSeconds, 0, MaxFrameTime);
        Time += dt;
        thrustTimer = Math.Max(0, thrustTimer - dt);
        IsThrusting = thrustTimer > 0;

        switch (State)
        {
            case GameState.Ready:
                Distance += ScrollSpeed * dt;
                RocketY = Height / 2 - 40 + Math.Sin(Time * 3) * 8;
                return false;

            case GameState.GameOver:
                // Let the wreck drop to the ground.
                Velocity = Math.Min(Velocity + Gravity * dt, MaxFallSpeed);
                RocketY = Math.Min(RocketY + Velocity * dt, GroundY - RocketRadius);
                return false;
        }

        Distance += ScrollSpeed * dt;

        Velocity = Math.Min(Velocity + Gravity * dt, MaxFallSpeed);
        RocketY += Velocity * dt;
        if (RocketY - RocketRadius < 0)
        {
            RocketY = RocketRadius;
            Velocity = 0;
        }

        MoveGates(dt);

        if (RocketY + RocketRadius >= GroundY)
        {
            RocketY = GroundY - RocketRadius;
            EndGame();
            return true;
        }

        if (gates.Any(HitsGate))
        {
            EndGame();
            return true;
        }

        return false;
    }

    private void ApplyThrust()
    {
        Velocity = ThrustVelocity;
        thrustTimer = ThrustFlameTime;
        IsThrusting = true;
    }

    private void MoveGates(double dt)
    {
        foreach (var gate in gates)
        {
            gate.X -= ScrollSpeed * dt;
            if (!gate.Passed && gate.X + GateWidth < RocketX - RocketRadius)
            {
                gate.Passed = true;
                Score++;
            }
        }

        gates.RemoveAll(g => g.X + GateWidth < 0);

        if (gates.Count == 0)
        {
            SpawnGate(Width + 60, previousGap: null);
        }
        else if (gates[^1].X <= Width - GateSpacing)
        {
            SpawnGate(gates[^1].X + GateSpacing, gates[^1].GapCenter);
        }
    }

    private void SpawnGate(double x, double? previousGap)
    {
        var min = EdgeMargin + GapSize / 2;
        var max = GroundY - EdgeMargin - GapSize / 2;

        // Keep consecutive gaps within reach of each other.
        if (previousGap is { } previous)
        {
            min = Math.Max(min, previous - MaxGapShift);
            max = Math.Min(max, previous + MaxGapShift);
        }

        gates.Add(new Gate { X = x, GapCenter = min + random.NextDouble() * (max - min) });
    }

    private bool HitsGate(Gate gate) =>
        CircleHitsRect(gate.X, 0, gate.GapTop) ||
        CircleHitsRect(gate.X, gate.GapBottom, GroundY);

    private bool CircleHitsRect(double left, double top, double bottom)
    {
        var radius = RocketRadius * HitboxForgiveness;
        var nearestX = Math.Clamp(RocketX, left, left + GateWidth);
        var nearestY = Math.Clamp(RocketY, top, bottom);
        var dx = RocketX - nearestX;
        var dy = RocketY - nearestY;
        return dx * dx + dy * dy < radius * radius;
    }

    private void EndGame()
    {
        State = GameState.GameOver;
        gameOverTime = Time;
        IsThrusting = false;
        thrustTimer = 0;
    }
}
