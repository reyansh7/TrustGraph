using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.EntityFrameworkCore;
using TrustGraph.Infrastructure;

namespace TrustGraph.Api;

/// <summary>
/// Browser sessions, kept in PostgreSQL (ADR 0011) so that signing out ends them and every API instance sees
/// the same ones. The cookie holds a random key; the database holds only its hash, and the ticket encrypted.
/// </summary>
internal sealed class SessionStore(
    IServiceScopeFactory scopes, IDataProtectionProvider protection, TimeProvider clock, ApiSettings settings) : ITicketStore
{
    private readonly IDataProtector _protector = protection.CreateProtector("TrustGraph.Session");

    public async Task<string> StoreAsync(AuthenticationTicket ticket)
    {
        // New on every sign-in, so a key planted in a browser beforehand is never the one that becomes a session.
        var key = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(32));
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TrustGraphDbContext>();

        await database.Sessions.Where(session => session.ExpiresAt <= now).ExecuteDeleteAsync();
        database.Sessions.Add(new Session
        {
            Id = Hash(key),
            Subject = ticket.Principal.FindFirst("sub")!.Value,
            Issuer = ticket.Principal.FindFirst("iss")!.Value,
            Ticket = Seal(ticket),
            CreatedAt = now,
            LastSeenAt = now,
            ExpiresAt = now + settings.SessionLifetime,
        });
        await database.SaveChangesAsync();
        return key;
    }

    public async Task<AuthenticationTicket?> RetrieveAsync(string key)
    {
        var id = Hash(key);
        var now = clock.GetUtcNow();
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TrustGraphDbContext>();
        var row = database.Sessions.Where(session => session.Id == id);

        var found = await row.AsNoTracking().SingleOrDefaultAsync();
        if (found is null)
        {
            return null;
        }

        // Two limits: how long it may lie unused, and how long it may live however much it is used.
        if (found.ExpiresAt <= now || now - found.LastSeenAt >= settings.SessionIdle)
        {
            await row.ExecuteDeleteAsync();
            return null;
        }

        await row.ExecuteUpdateAsync(update => update.SetProperty(session => session.LastSeenAt, now));
        return TicketSerializer.Default.Deserialize(_protector.Unprotect(found.Ticket));
    }

    // What the cookie handler calls. It keeps the key of a session it could retrieve and renews that one when
    // someone signs in, so a browser arriving at the sign-in callback with a session has it ended here instead:
    // otherwise an old or planted cookie would carry over to whoever signs in next.
    public async Task<AuthenticationTicket?> RetrieveAsync(
        string key, HttpContext context, CancellationToken cancellationToken)
    {
        if (context.Request.Path != BrowserSignIn.CallbackPath)
        {
            return await RetrieveAsync(key);
        }

        await RemoveAsync(key);
        return null;
    }

    public async Task RenewAsync(string key, AuthenticationTicket ticket)
    {
        var id = Hash(key);
        var sealedTicket = Seal(ticket);
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TrustGraphDbContext>();
        await database.Sessions.Where(session => session.Id == id)
            .ExecuteUpdateAsync(update => update.SetProperty(session => session.Ticket, sealedTicket));
    }

    public async Task RemoveAsync(string key)
    {
        var id = Hash(key);
        await using var scope = scopes.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<TrustGraphDbContext>();
        await database.Sessions.Where(session => session.Id == id).ExecuteDeleteAsync();
    }

    private byte[] Seal(AuthenticationTicket ticket) => _protector.Protect(TicketSerializer.Default.Serialize(ticket));

    // The key is 256 random bits, so a plain hash is enough: there is nothing to guess.
    private static byte[] Hash(string key) => SHA256.HashData(Encoding.UTF8.GetBytes(key));
}
