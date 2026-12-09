using AirbaseBakery.Core.Models;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace AirbaseBakery.Core.Data;

public class StoreDbContext : IdentityDbContext
{
    public StoreDbContext(DbContextOptions<StoreDbContext> options) : base(options) { }
    protected StoreDbContext(DbContextOptions options) : base(options) { }
    public DbSet<SiteCopy> SiteCopy => Set<SiteCopy>();
    public DbSet<Testimonial> Testimonials => Set<Testimonial>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<BlockedDate> BlockedDates => Set<BlockedDate>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<StripeEvent> StripeEvents => Set<StripeEvent>();
    public DbSet<CustomRequest> CustomRequests => Set<CustomRequest>();
    public DbSet<GalleryImage> GalleryImages => Set<GalleryImage>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<CustomRequestImage> CustomRequestImages => Set<CustomRequestImage>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<ManualPayment> ManualPayments => Set<ManualPayment>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<SiteCopy>().Property(c => c.Id).ValueGeneratedNever();
        builder.Entity<BlockedDate>().HasIndex(x => x.Date).IsUnique();
        builder.Entity<Order>().HasIndex(x => x.StripePaymentIntentId).IsUnique();
        builder.Entity<Order>().Ignore(x => x.SubtotalCents);
        builder.Entity<Order>().Ignore(x => x.TotalCents);
        builder.Entity<PromoCode>().HasIndex(x => x.Code).IsUnique();
        builder.Entity<OrderItem>()
            .HasOne(x => x.Order)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<GalleryImage>().HasIndex(x => x.SortOrder);
        builder.Entity<ProductImage>()
            .HasOne(x => x.Product)
            .WithMany(x => x.Images)
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProductImage>().HasIndex(x => x.ImagePath);
        builder.Entity<CustomRequestImage>()
            .HasOne<CustomRequest>()
            .WithMany(x => x.Images)
            .HasForeignKey(x => x.CustomRequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CustomRequestImage>().HasIndex(x => x.ImagePath);
        builder.Entity<ManualPayment>().HasIndex(x => x.Date);
        builder.Entity<Purchase>().HasIndex(x => x.Date);
    }
}