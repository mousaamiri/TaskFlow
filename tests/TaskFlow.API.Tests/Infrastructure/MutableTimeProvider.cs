namespace TaskFlow.API.Tests.Infrastructure;

/// <summary>Controllable clock used to advance grant expiry without sleeping or expiring the JWT.</summary>
internal sealed class MutableTimeProvider(DateTimeOffset start) : TimeProvider
{
    private DateTimeOffset _now = start;

    public override DateTimeOffset GetUtcNow() => _now;

    public void Advance(TimeSpan delta) => _now = _now.Add(delta);
}
