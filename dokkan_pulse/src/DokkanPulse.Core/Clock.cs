using System.Globalization;

namespace DokkanPulse.Core;

/// <summary>
/// The single source of "now" for every timestamp the app writes
/// (created_at / updated_at). Injected so tests can use a fixed time.
/// </summary>
public interface IClock
{
    DateTime Now { get; }
}

/// <summary>Real clock: local machine time.</summary>
public sealed class SystemClock : IClock
{
    public static readonly SystemClock Instance = new();
    public DateTime Now => DateTime.Now;
}

/// <summary>Clock that always returns the same time (for tests).</summary>
public sealed class FixedClock(DateTime now) : IClock
{
    public DateTime Now { get; set; } = now;
}

public static class Clock
{
    /// <summary>Matches the real datetimes already in the DB, e.g. 2026-11-30 17:09:00.</summary>
    public const string TimestampFormat = "yyyy-MM-dd HH:mm:ss";

    public static string Format(DateTime time) =>
        time.ToString(TimestampFormat, CultureInfo.InvariantCulture);

    /// <summary>Current timestamp string for created_at / updated_at.</summary>
    public static string Timestamp(this IClock clock) => Format(clock.Now);
}
