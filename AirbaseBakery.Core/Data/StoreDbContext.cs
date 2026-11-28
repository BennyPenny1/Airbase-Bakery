using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Data;

public class StoreDbContext : IdentityDbContext
{
    public StoreDbContext(DbContextOptions<StoreDbContext> options) : base(options) { }
    protected StoreDbContext(DbContextOptions options) : base(options) { }
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<BlockedDate> BlockedDates => Set<BlockedDate>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<StripeEvent> StripeEvents => Set<StripeEvent>();
    public DbSet<CustomRequest> CustomRequests => Set<CustomRequest>();
    public DbSet<GalleryImage> GalleryImages => Set<GalleryImage>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<BlockedDate>().HasIndex(x => x.Date).IsUnique();
        builder.Entity<Order>().HasIndex(x => x.StripeSessionId).IsUnique();
        builder.Entity<Order>().Ignore(x => x.TotalCents);
        builder.Entity<OrderItem>().HasOne(x => x.Order).WithMany(x => x.Items)
            .HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<GalleryImage>().HasIndex(x => x.SortOrder);
    }
}
