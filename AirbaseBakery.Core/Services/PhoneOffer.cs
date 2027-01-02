using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Services;

/// <summary>The bar that offers to put the site on someone's phone: only for accounts, and only until they answer it once.</summary>
public class PhoneOffer(StoreDbContext db, TimeProvider clock)
{
    public async Task<bool> IsOpenAsync(string userId, CancellationToken cancellationToken = default) =>
        !await db.PhoneOfferAnswers.AnyAsync(a => a.UserId == userId, cancellationToken);

    public async Task CloseAsync(string userId, CancellationToken cancellationToken = default)
    {
        if (!await IsOpenAsync(userId, cancellationToken))
        {
            return;
        }

        var answer = new PhoneOfferAnswer { UserId = userId, AnsweredAt = clock.GetUtcNow() };
        db.PhoneOfferAnswers.Add(answer);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
        }
        catch (DbUpdateException)
        {
            // Two tabs at once: the other one already saved it.
            db.Entry(answer).State = EntityState.Detached;
            if (await IsOpenAsync(userId, cancellationToken))
            {
                throw;
            }
        }
    }
}
