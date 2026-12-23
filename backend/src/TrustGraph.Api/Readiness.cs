using TrustGraph.Infrastructure;

namespace TrustGraph.Api;

/// <summary>
/// Whether the database can be reached, asked at most once a second however many want to know: the question is open
/// to anyone, and each answer costs the database a connection.
/// </summary>
internal sealed class Readiness(IServiceScopeFactory scopes, TimeProvider clock)
{
    private static readonly TimeSpan Age = TimeSpan.FromSeconds(1);
    private readonly Lock _lock = new();
    private Task<bool>? _answer;
    private long _asked;

    public Task<bool> AskAsync()
    {
        lock (_lock)
        {
            if (_answer is null || (_answer.IsCompleted && clock.GetElapsedTime(_asked) >= Age))
            {
                _asked = clock.GetTimestamp();
                _answer = CheckAsync();
            }

            return _answer;
        }
    }

    // Shared by every caller waiting for it, so no one caller can cancel it. The connection has its own timeout.
    private async Task<bool> CheckAsync()
    {
        await Task.Yield(); // connect outside the lock
        await using var scope = scopes.CreateAsyncScope();
        return await scope.ServiceProvider.GetRequiredService<TrustGraphDbContext>().Database.CanConnectAsync();
    }
}
