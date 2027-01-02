using System.Text.Json;
using AirbaseBakery.Core.Models;
using AirbaseBakery.Core.Services;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace AirbaseBakery.Core.Data;

public class StoreDbContext : IdentityDbContext
{
    public StoreDbContext(DbContextOptions<StoreDbContext> options) : base(options) { }
    protected StoreDbContext(DbContextOptions options) : base(options) { }
    public DbSet<SiteCopy> SiteCopy => Set<SiteCopy>();
    public DbSet<Testimonial> Testimonials => Set<Testimonial>();
    public DbSet<CommonQuestion> CommonQuestions => Set<CommonQuestion>();
    public DbSet<Product> Products => Set<Product>();
    public DbSet<StoreSettings> StoreSettings => Set<StoreSettings>();
    public DbSet<Order> Orders => Set<Order>();
    public DbSet<OrderItem> OrderItems => Set<OrderItem>();
    public DbSet<StripeEvent> StripeEvents => Set<StripeEvent>();
    public DbSet<CustomRequest> CustomRequests => Set<CustomRequest>();
    public DbSet<NextOrderRequest> NextOrderRequests => Set<NextOrderRequest>();
    public DbSet<NextOrderRequestItem> NextOrderRequestItems => Set<NextOrderRequestItem>();
    public DbSet<ProductImage> ProductImages => Set<ProductImage>();
    public DbSet<CustomRequestImage> CustomRequestImages => Set<CustomRequestImage>();
    public DbSet<Purchase> Purchases => Set<Purchase>();
    public DbSet<ManualPayment> ManualPayments => Set<ManualPayment>();
    public DbSet<PromoCode> PromoCodes => Set<PromoCode>();
    public DbSet<LoyaltyProgram> LoyaltyPrograms => Set<LoyaltyProgram>();
    public DbSet<LoyaltyReward> LoyaltyRewards => Set<LoyaltyReward>();
    public DbSet<LoyaltyEntry> LoyaltyEntries => Set<LoyaltyEntry>();
    public DbSet<PromoCodeRecipient> PromoCodeRecipients => Set<PromoCodeRecipient>();
    public DbSet<CustomerProfile> CustomerProfiles => Set<CustomerProfile>();
    public DbSet<CustomRequestItem> CustomRequestItems => Set<CustomRequestItem>();
    public DbSet<PickupDay> PickupDays => Set<PickupDay>();
    public DbSet<PickupDayItem> PickupDayItems => Set<PickupDayItem>();
    public DbSet<PickupSubscriber> PickupSubscribers => Set<PickupSubscriber>();
    public DbSet<PushDevice> PushDevices => Set<PushDevice>();
    public DbSet<PhoneOfferAnswer> PhoneOfferAnswers => Set<PhoneOfferAnswer>();
    public DbSet<PickupReminderChoice> PickupReminderChoices => Set<PickupReminderChoice>();
    public DbSet<SentReminder> SentReminders => Set<SentReminder>();
    public DbSet<SeasonMessage> SeasonMessages => Set<SeasonMessage>();
    public DbSet<EmailWords> EmailWords => Set<EmailWords>();
    public DbSet<SeasonShift> SeasonShifts => Set<SeasonShift>();
    public DbSet<EmailCampaign> EmailCampaigns => Set<EmailCampaign>();
    public DbSet<Conversation> Conversations => Set<Conversation>();
    public DbSet<ConversationMessage> ConversationMessages => Set<ConversationMessage>();
    public DbSet<SiteTheme> SiteThemes => Set<SiteTheme>();
    public DbSet<SavedThemePalette> SavedThemePalettes => Set<SavedThemePalette>();
    public DbSet<ProductIngredient> ProductIngredients => Set<ProductIngredient>();
    public DbSet<RecipePart> RecipeParts => Set<RecipePart>();
    public DbSet<PantryItem> PantryItems => Set<PantryItem>();
    public DbSet<DismissedCleanup> DismissedCleanups => Set<DismissedCleanup>();
    public DbSet<AiSettings> AiSettings => Set<AiSettings>();
    public DbSet<ContactChannelConfig> ContactChannels => Set<ContactChannelConfig>();

    /// <summary>The store's one row of settings, to change and then save. A new store gets it here.</summary>
    public async Task<StoreSettings> SettingsForEditAsync(CancellationToken cancellationToken = default)
    {
        StoreSettings? settings = await StoreSettings.OrderBy(x => x.Id).FirstOrDefaultAsync(cancellationToken);
        if (settings is null)
        {
            StoreSettings.Add(settings = new StoreSettings());
        }

        return settings;
    }

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.Entity<SiteCopy>().Property(c => c.Id).ValueGeneratedNever();
        builder.Entity<CommonQuestion>().HasData(CommonQuestion.StartingQuestions);
        builder.Entity<SiteTheme>().Property(t => t.Id).ValueGeneratedNever();
        builder.Entity<Order>().HasIndex(x => x.StripePaymentIntentId).IsUnique();
        // Every order list and the live stock counts look orders up by one of these.
        builder.Entity<Order>().Property(x => x.CustomerId).HasMaxLength(450);
        builder.Entity<Order>().HasIndex(x => x.CustomerId);
        builder.Entity<Order>().HasIndex(x => x.PickupDate);
        builder.Entity<Order>().Ignore(x => x.SubtotalCents);
        builder.Entity<Order>().Ignore(x => x.TotalCents);
        builder.Entity<Order>().Property(x => x.Boxes).HasConversion(
            boxes => JsonSerializer.Serialize(boxes, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<List<List<PackedItem>>>(json, JsonSerializerOptions.Default)!,
            new ValueComparer<List<List<PackedItem>>>(
                (a, b) => a!.Count == b!.Count && a.Zip(b).All(p => p.First.SequenceEqual(p.Second)),
                l => l.SelectMany(b => b).Aggregate(l.Count, (h, i) => HashCode.Combine(h, i)),
                l => l.Select(b => b.ToList()).ToList()));
        builder.Entity<PromoCode>().HasIndex(x => x.Code).IsUnique();
        builder.Entity<Product>().Property(x => x.Type).HasConversion<string>().HasMaxLength(30);
        builder.Entity<PromoCode>().Property(x => x.MoreSteps).HasConversion(
            steps => JsonSerializer.Serialize(steps, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<List<PromoStep>>(json, JsonSerializerOptions.Default)!,
            new ValueComparer<List<PromoStep>>((a, b) => a!.SequenceEqual(b!), l => l.Aggregate(0, (h, s) => HashCode.Combine(h, s)), l => l.ToList()));
        builder.Entity<LoyaltyEntry>().HasIndex(x => x.Key).IsUnique();
        builder.Entity<LoyaltyEntry>().HasIndex(x => x.UserId);
        builder.Entity<OrderItem>().Property(x => x.Notes).HasConversion(
            notes => JsonSerializer.Serialize(notes, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<List<ItemNote>>(json, JsonSerializerOptions.Default)!,
            new ValueComparer<List<ItemNote>>((a, b) => a!.SequenceEqual(b!), l => l.Aggregate(0, (h, n) => HashCode.Combine(h, n)), l => l.ToList()));
        builder.Entity<OrderItem>()
            .HasOne(x => x.Order)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.Cascade);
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

        builder.Entity<PickupDay>().HasIndex(x => x.Date).IsUnique();
        builder.Entity<PickupDayItem>()
            .HasOne(x => x.PickupDay)
            .WithMany(x => x.Items)
            .HasForeignKey(x => x.PickupDayId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PickupDayItem>()
            .HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PickupDayItem>().HasIndex(x => new { x.PickupDayId, x.ProductId }).IsUnique();

        builder.Entity<PickupSubscriber>().HasIndex(x => x.Email).IsUnique();
        builder.Entity<PickupSubscriber>().HasIndex(x => x.UserId);
        builder.Entity<PickupSubscriber>().HasIndex(x => x.UnsubscribeToken).IsUnique();

        builder.Entity<PushDevice>().HasIndex(x => x.EndpointHash).IsUnique();
        builder.Entity<PushDevice>()
            .HasOne<Microsoft.AspNetCore.Identity.IdentityUser>()
            .WithMany()
            .HasForeignKey(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<PhoneOfferAnswer>()
            .HasOne<Microsoft.AspNetCore.Identity.IdentityUser>()
            .WithOne()
            .HasForeignKey<PhoneOfferAnswer>(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<PickupReminderChoice>()
            .HasOne<Microsoft.AspNetCore.Identity.IdentityUser>()
            .WithOne()
            .HasForeignKey<PickupReminderChoice>(x => x.UserId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PickupReminderChoice>().Ignore(x => x.Active);
        builder.Entity<PickupReminderChoice>().Property(x => x.Times).HasConversion(
            times => JsonSerializer.Serialize(times, JsonSerializerOptions.Default),
            json => JsonSerializer.Deserialize<List<ReminderTime>>(json, JsonSerializerOptions.Default)!,
            new ValueComparer<List<ReminderTime>>((a, b) => a!.SequenceEqual(b!), l => l.Aggregate(0, (h, t) => HashCode.Combine(h, t)), l => l.ToList()));
        builder.Entity<Testimonial>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.SetNull);
        builder.Entity<Testimonial>().HasIndex(x => x.OrderId).IsUnique(); // one review an order
        builder.Entity<SentReminder>().HasOne<Order>().WithMany().HasForeignKey(x => x.OrderId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<SentReminder>().HasIndex(x => new { x.OrderId, x.PickupDate, x.DaysBefore, x.Minutes }).IsUnique();

        builder.Entity<EmailCampaign>()
            .HasOne(x => x.PickupDay)
            .WithMany()
            .HasForeignKey(x => x.PickupDayId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<EmailCampaign>().HasIndex(x => x.CreatedAt);
        builder.Entity<EmailCampaign>()
            .HasMany(x => x.Deliveries)
            .WithOne()
            .HasForeignKey(x => x.EmailCampaignId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<Conversation>().HasIndex(x => x.Token).IsUnique();
        builder.Entity<Conversation>().HasIndex(x => x.CustomerId);
        builder.Entity<Conversation>().HasIndex(x => x.OrderId).IsUnique();
        builder.Entity<Conversation>().HasIndex(x => x.CustomRequestId).IsUnique();
        builder.Entity<Conversation>()
            .HasOne(x => x.Order)
            .WithMany()
            .HasForeignKey(x => x.OrderId)
            // An order already reaches a conversation through its custom request. SQL Server versions differ on two such paths.
            .OnDelete(DeleteBehavior.ClientSetNull);
        builder.Entity<Conversation>()
            .HasOne(x => x.CustomRequest)
            .WithMany()
            .HasForeignKey(x => x.CustomRequestId)
            .OnDelete(DeleteBehavior.SetNull);

        builder.Entity<ProductIngredient>()
            .HasOne(x => x.Product)
            .WithMany(x => x.RecipeIngredients)
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<ProductIngredient>().Property(x => x.Quantity).HasPrecision(10, 3);
        builder.Entity<ProductIngredient>().HasIndex(x => x.ProductId);

        builder.Entity<RecipePart>().HasMany(x => x.Lines).WithOne(x => x.Part).HasForeignKey(x => x.PartId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<RecipePart>().HasMany(x => x.Products).WithMany(x => x.Parts).UsingEntity<ProductRecipePart>(
            link => link.HasOne(x => x.Bake).WithMany(x => x.PartLinks).HasForeignKey(x => x.ProductsId),
            link => link.HasOne(x => x.Part).WithMany().HasForeignKey(x => x.PartsId),
            link => link.ToTable("ProductRecipeParts").HasKey(x => new { x.PartsId, x.ProductsId }));
        builder.Entity<RecipePartIngredient>().Property(x => x.Quantity).HasPrecision(10, 3);
        builder.Entity<PantryItem>().HasIndex(x => x.Name).IsUnique();
        builder.Entity<DismissedCleanup>().HasIndex(x => x.Key).IsUnique();
        builder.Entity<PantryItem>().Property(x => x.PackageAmount).HasPrecision(10, 3);

        builder.Entity<AiSettings>().Property(x => x.Id).ValueGeneratedNever();

        builder.Entity<ContactChannelConfig>().HasIndex(x => x.SortOrder);
        builder.Entity<SavedThemePalette>().HasIndex(x => x.Name);

        builder.Entity<CustomRequest>()
            .HasOne(x => x.Order)
            .WithMany()
            .HasForeignKey(x => x.OrderId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<CustomRequest>().HasIndex(x => x.QuoteToken).IsUnique();
        builder.Entity<CustomRequest>().HasIndex(x => x.Status);

        builder.Entity<NextOrderRequest>()
            .HasOne(x => x.TargetPickupDay)
            .WithMany()
            .HasForeignKey(x => x.TargetPickupDayId)
            .OnDelete(DeleteBehavior.SetNull);
        builder.Entity<NextOrderRequest>().HasIndex(x => x.ArchivedAt);

        builder.Entity<NextOrderRequestItem>()
            .HasOne(x => x.NextOrderRequest)
            .WithMany(r => r.Items)
            .HasForeignKey(x => x.NextOrderRequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<NextOrderRequestItem>()
            .HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Cascade);

        builder.Entity<CustomerProfile>().HasKey(p => p.UserId);
        builder.Entity<Order>().HasIndex(x => x.ConfirmationCode);

        builder.Entity<PromoCode>().HasMany(x => x.EmailDeliveries).WithOne().HasForeignKey(x => x.PromoCodeId).OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PromoCodeRecipient>()
            .HasOne(x => x.PromoCode)
            .WithMany(p => p.Recipients)
            .HasForeignKey(x => x.PromoCodeId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<PromoCodeRecipient>().HasIndex(x => new { x.PromoCodeId, x.Email }).IsUnique();
        builder.Entity<PromoCodeRecipient>().HasIndex(x => x.UserId);

        builder.Entity<CustomRequestItem>()
            .HasOne(x => x.CustomRequest)
            .WithMany(r => r.RequestedItems)
            .HasForeignKey(x => x.CustomRequestId)
            .OnDelete(DeleteBehavior.Cascade);
        builder.Entity<CustomRequestItem>()
            .HasOne(x => x.Product)
            .WithMany()
            .HasForeignKey(x => x.ProductId)
            .OnDelete(DeleteBehavior.Restrict);
    }
}