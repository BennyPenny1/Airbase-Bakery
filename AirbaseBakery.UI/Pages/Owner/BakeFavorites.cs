using System.Data;
using AirbaseBakery.Core.Data;
using AirbaseBakery.Core.Models;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;

namespace AirbaseBakery.UI.Pages.Owner;

internal static class BakeFavorites
{
    public const int Limit = 3;
    public const string LimitMessage = "You can have up to three favorites. Unmark one before adding another.";

    public static async Task<bool> SaveAsync(StoreDbContext db, Product product)
    {
        if (!product.IsFavorite)
        {
            await db.SaveChangesAsync();
            return true;
        }

        return await db.Database.CreateExecutionStrategy()
            .ExecuteAsync(async () =>
            {
                await using IDbContextTransaction transaction =
                    await db.Database.BeginTransactionAsync(IsolationLevel.Serializable);
                int otherFavorites = await db.Products.CountAsync(p => p.IsFavorite && p.Id != product.Id);
                if (otherFavorites >= Limit)
                {
                    return false;
                }

                await db.SaveChangesAsync(false);
                await transaction.CommitAsync();
                db.ChangeTracker.AcceptAllChanges();
                return true;
            });
    }
}