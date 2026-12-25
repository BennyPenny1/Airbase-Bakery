using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class InitialCreate : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AspNetRoles",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    UserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    PasswordHash = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    SecurityStamp = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PhoneNumber = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "bit", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "bit", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "bit", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BlockedDates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Date = table.Column<DateOnly>(type: "date", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlockedDates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CommonQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Question = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Answer = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommonQuestions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ContactChannels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ChannelType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Platform = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    Subtitle = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: true),
                    Value = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactChannels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomerProfiles",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    FullName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerProfiles", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "ManualPayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    UnitCostCents = table.Column<int>(type: "int", nullable: true),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    ProductName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    Customer = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PaymentMethod = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManualPayments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Orders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: false),
                    GuestName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    GuestEmail = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: true),
                    GuestKey = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    PickupDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    PaymentStatus = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    FulfillmentStatus = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    StripePaymentIntentId = table.Column<string>(type: "nvarchar(450)", nullable: true),
                    NotificationAttempts = table.Column<int>(type: "int", nullable: false),
                    NotificationSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    NotificationError = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    CustomerNotes = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    PromoCode = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: true),
                    DiscountCents = table.Column<long>(type: "bigint", nullable: false),
                    IsCustomOrder = table.Column<bool>(type: "bit", nullable: false),
                    CustomRequestId = table.Column<int>(type: "int", nullable: true),
                    PaidAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RefundStartedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RefundedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    RefundedCents = table.Column<long>(type: "bigint", nullable: false),
                    StripeRefundId = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    RefundReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    RefundedBy = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    ConfirmationCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    CustomerConfirmationSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    ReadyEmailSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PickupDays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    Title = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    PickupWindow = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Location = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Instructions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    OrderCutoffDate = table.Column<DateOnly>(type: "date", nullable: true),
                    FreeRefundDeadlineDate = table.Column<DateOnly>(type: "date", nullable: true),
                    OrdersClosedManually = table.Column<bool>(type: "bit", nullable: false),
                    CutoffNotificationSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    MaxTotalRolls = table.Column<int>(type: "int", nullable: true),
                    IsPublished = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    AnnouncementSentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupDays", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PickupSubscribers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    IsSubscribed = table.Column<bool>(type: "bit", nullable: false),
                    UnsubscribeToken = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SubscribedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    UnsubscribedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupSubscribers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Products",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    PriceCents = table.Column<int>(type: "int", nullable: false),
                    SalePriceCents = table.Column<int>(type: "int", nullable: true),
                    SaleStartDate = table.Column<DateOnly>(type: "date", nullable: true),
                    SaleEndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    RollingPriceStartQuantity = table.Column<int>(type: "int", nullable: true),
                    RollingAdditionalPriceCents = table.Column<int>(type: "int", nullable: true),
                    UnitCostCents = table.Column<int>(type: "int", nullable: true),
                    MinimumQuantity = table.Column<int>(type: "int", nullable: false),
                    IsAvailable = table.Column<bool>(type: "bit", nullable: false),
                    ImagePath = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    TopDownImagePath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    SeasonKeys = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    IsFavorite = table.Column<bool>(type: "bit", nullable: false),
                    DisplayOrder = table.Column<int>(type: "int", nullable: true),
                    ServingSize = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Allergens = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Ingredients = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Products", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PromoCodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Code = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    PercentOff = table.Column<int>(type: "int", nullable: true),
                    AmountOffCents = table.Column<int>(type: "int", nullable: true),
                    ExpiresOn = table.Column<DateOnly>(type: "date", nullable: true),
                    MaxUses = table.Column<int>(type: "int", nullable: true),
                    TimesUsed = table.Column<int>(type: "int", nullable: false),
                    IsActive = table.Column<bool>(type: "bit", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    IsRestrictedToRecipients = table.Column<bool>(type: "bit", nullable: false),
                    EmailSubject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    EmailBody = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: true),
                    EmailsUnsent = table.Column<int>(type: "int", nullable: false),
                    EmailSendingAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromoCodes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Purchases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Date = table.Column<DateOnly>(type: "date", nullable: false),
                    AmountCents = table.Column<long>(type: "bigint", nullable: false),
                    Description = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IncludedInBakeCosts = table.Column<bool>(type: "bit", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    Vendor = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Purchases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SavedThemePalettes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Name = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    PrimaryColor = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: false),
                    SurfaceColor = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: false),
                    AccentColor = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedThemePalettes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteCopy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    HomeAboutHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    HomeAboutBody = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    HomeAboutStampWord = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    HomeAboutStampTop = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    HomeAboutStampBottom = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    AboutHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    AboutIntro = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: false),
                    AboutBody = table.Column<string>(type: "nvarchar(max)", maxLength: 6000, nullable: false),
                    AboutVerse = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    AboutVerseReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    FooterAbout = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: false),
                    FooterVerse = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    FooterVerseReference = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    AnnouncementBar = table.Column<string>(type: "nvarchar(240)", maxLength: 240, nullable: true),
                    PickupInstructions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    HeroKickerTop = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    HeroHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    HeroKickerBottom = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    HeroDescription = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    MenuIntro = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    OrderingHeading = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    OrderingIntro = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    Step1Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Step1Body = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Step1StampWord = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    Step1StampTop = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Step1StampBottom = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Step2Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Step2Body = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Step2StampWord = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    Step2StampTop = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Step2StampBottom = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Step3Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Step3Body = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Step3StampWord = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    Step3StampTop = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Step3StampBottom = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Step4Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Step4Body = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    Step4StampWord = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    Step4StampTop = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    Step4StampBottom = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DropAlertsHeading = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    DropAlertsBody = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    DropAlertsStampWord = table.Column<string>(type: "nvarchar(12)", maxLength: 12, nullable: true),
                    DropAlertsStampTop = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    DropAlertsStampBottom = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: true),
                    CatalogHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    CatalogSubtitle = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    HeroPhotoPath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    DropAlertsPhotoPath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    AboutPhotoPath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    AboutPagePhotoPath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    AboutKickerTop = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    AboutKickerBottom = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Owner1Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Owner1Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Owner1Bio = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    Owner2Name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Owner2Title = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    Owner2Bio = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteCopy", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteThemes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false),
                    PrimaryColor = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: true),
                    SurfaceColor = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: true),
                    AccentColor = table.Column<string>(type: "nvarchar(7)", maxLength: 7, nullable: true),
                    LogoImagePath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    WideLogoImagePath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    FaviconImagePath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteThemes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StoreSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    MinimumNoticeDays = table.Column<int>(type: "int", nullable: false),
                    TimeZoneId = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CalendarFeedToken = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    VisitorPassToken = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    OrdersPaused = table.Column<bool>(type: "bit", nullable: false),
                    OrdersPausedMessage = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    SeasonalThemeEnabled = table.Column<bool>(type: "bit", nullable: false),
                    DisabledSeasonKeys = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    BasedLocation = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    CommonPickupLocation = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true),
                    LocationAddress = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    LocationMapUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    PrivacyLastUpdated = table.Column<DateOnly>(type: "date", nullable: true),
                    MaintenanceEnabled = table.Column<bool>(type: "bit", nullable: true),
                    MaintenanceBackDate = table.Column<DateTime>(type: "datetime2", nullable: true),
                    MaintenanceBadge = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: true),
                    MaintenanceHeading = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: true),
                    MaintenanceMessage = table.Column<string>(type: "nvarchar(600)", maxLength: 600, nullable: true),
                    MaintenanceFooterNote = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    OrderVerificationSecret = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StripeEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "nvarchar(450)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StripeEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Testimonials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Quote = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    Attribution = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Testimonials", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    RoleId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ClaimType = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ClaimValue = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoleClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetRoleClaims_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ClaimType = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    ClaimValue = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserClaims", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AspNetUserClaims_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserLogins",
                columns: table => new
                {
                    LoginProvider = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProviderKey = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserLogins", x => new { x.LoginProvider, x.ProviderKey });
                    table.ForeignKey(
                        name: "FK_AspNetUserLogins_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserRoles",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    RoleId = table.Column<string>(type: "nvarchar(450)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserRoles", x => new { x.UserId, x.RoleId });
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetRoles_RoleId",
                        column: x => x.RoleId,
                        principalTable: "AspNetRoles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AspNetUserRoles_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUserTokens",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    LoginProvider = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(450)", nullable: false),
                    Value = table.Column<string>(type: "nvarchar(max)", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUserTokens", x => new { x.UserId, x.LoginProvider, x.Name });
                    table.ForeignKey(
                        name: "FK_AspNetUserTokens_AspNetUsers_UserId",
                        column: x => x.UserId,
                        principalTable: "AspNetUsers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CustomRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    ApproximateDate = table.Column<DateOnly>(type: "date", nullable: true),
                    Description = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RequestType = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    OwnerResponse = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ApprovedPickupDate = table.Column<DateOnly>(type: "date", nullable: true),
                    ApprovedPickupWindow = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true),
                    ApprovedPickupLocation = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ApprovedPickupInstructions = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CatalogProductId = table.Column<int>(type: "int", nullable: true),
                    OrderId = table.Column<int>(type: "int", nullable: true),
                    QuotedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    CustomerRespondedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    QuoteToken = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    ServiceFeeCents = table.Column<int>(type: "int", nullable: true),
                    TargetPickupDayId = table.Column<int>(type: "int", nullable: true),
                    PaymentCutoffDate = table.Column<DateOnly>(type: "date", nullable: true),
                    HandledAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomRequests_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "OrderItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    OrderId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: true),
                    ProductName = table.Column<string>(type: "nvarchar(max)", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPriceCents = table.Column<int>(type: "int", nullable: false),
                    LineTotalCents = table.Column<long>(type: "bigint", nullable: true),
                    UnitCostCents = table.Column<int>(type: "int", nullable: true),
                    IsFee = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OrderItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_OrderItems_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "EmailCampaigns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PickupDayId = table.Column<int>(type: "int", nullable: true),
                    Subject = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Headline = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    MessageBody = table.Column<string>(type: "nvarchar(max)", maxLength: 5000, nullable: false),
                    Audience = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    HeroImagePath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: true),
                    CtaLabel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    IncludeMenu = table.Column<bool>(type: "bit", nullable: false),
                    IncludePickupInfo = table.Column<bool>(type: "bit", nullable: false),
                    RecipientCount = table.Column<int>(type: "int", nullable: false),
                    SentCount = table.Column<int>(type: "int", nullable: false),
                    FailedCount = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: false),
                    ErrorSummary = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailCampaigns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailCampaigns_PickupDays_PickupDayId",
                        column: x => x.PickupDayId,
                        principalTable: "PickupDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "NextOrderRequests",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomerId = table.Column<string>(type: "nvarchar(max)", nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    TargetPickupDayId = table.Column<int>(type: "int", nullable: true),
                    CustomBakeNotes = table.Column<string>(type: "nvarchar(max)", maxLength: 5000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ArchivedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NextOrderRequests", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NextOrderRequests_PickupDays_TargetPickupDayId",
                        column: x => x.TargetPickupDayId,
                        principalTable: "PickupDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PickupDayItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PickupDayId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    StockLimit = table.Column<int>(type: "int", nullable: true),
                    MaxPerOrder = table.Column<int>(type: "int", nullable: true),
                    SalePriceCents = table.Column<int>(type: "int", nullable: true),
                    RollingPriceStartQuantityOverride = table.Column<int>(type: "int", nullable: true),
                    RollingAdditionalPriceCentsOverride = table.Column<int>(type: "int", nullable: true),
                    DisableRollingPricing = table.Column<bool>(type: "bit", nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupDayItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PickupDayItems_PickupDays_PickupDayId",
                        column: x => x.PickupDayId,
                        principalTable: "PickupDays",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_PickupDayItems_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductImages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    ImagePath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductImages_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProductIngredients",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Quantity = table.Column<decimal>(type: "decimal(10,3)", precision: 10, scale: 3, nullable: false),
                    Unit = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    PerRolls = table.Column<int>(type: "int", nullable: false),
                    Category = table.Column<string>(type: "nvarchar(60)", maxLength: 60, nullable: false),
                    SortOrder = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProductIngredients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProductIngredients_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PromoCodeRecipients",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PromoCodeId = table.Column<int>(type: "int", nullable: false),
                    UserId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false),
                    CustomerName = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromoCodeRecipients", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PromoCodeRecipients_PromoCodes_PromoCodeId",
                        column: x => x.PromoCodeId,
                        principalTable: "PromoCodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "PromoEmailDelivery",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    PromoCodeId = table.Column<int>(type: "int", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(256)", maxLength: 256, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromoEmailDelivery", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PromoEmailDelivery_PromoCodes_PromoCodeId",
                        column: x => x.PromoCodeId,
                        principalTable: "PromoCodes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "Conversations",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    Token = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    CustomerId = table.Column<string>(type: "nvarchar(450)", maxLength: 450, nullable: true),
                    Name = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false),
                    Topic = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    OrderId = table.Column<int>(type: "int", nullable: true),
                    CustomRequestId = table.Column<int>(type: "int", nullable: true),
                    NeedsReply = table.Column<bool>(type: "bit", nullable: false),
                    CustomerUnread = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Conversations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Conversations_CustomRequests_CustomRequestId",
                        column: x => x.CustomRequestId,
                        principalTable: "CustomRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_Conversations_Orders_OrderId",
                        column: x => x.OrderId,
                        principalTable: "Orders",
                        principalColumn: "Id");
                });

            migrationBuilder.CreateTable(
                name: "CustomRequestImages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomRequestId = table.Column<int>(type: "int", nullable: false),
                    ImagePath = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomRequestImages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomRequestImages_CustomRequests_CustomRequestId",
                        column: x => x.CustomRequestId,
                        principalTable: "CustomRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CustomRequestItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    CustomRequestId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomRequestItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CustomRequestItems_CustomRequests_CustomRequestId",
                        column: x => x.CustomRequestId,
                        principalTable: "CustomRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_CustomRequestItems_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "EmailCampaignDelivery",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    EmailCampaignId = table.Column<int>(type: "int", nullable: false),
                    Email = table.Column<string>(type: "nvarchar(254)", maxLength: 254, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_EmailCampaignDelivery", x => x.Id);
                    table.ForeignKey(
                        name: "FK_EmailCampaignDelivery_EmailCampaigns_EmailCampaignId",
                        column: x => x.EmailCampaignId,
                        principalTable: "EmailCampaigns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "NextOrderRequestItems",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    NextOrderRequestId = table.Column<int>(type: "int", nullable: false),
                    ProductId = table.Column<int>(type: "int", nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_NextOrderRequestItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_NextOrderRequestItems_NextOrderRequests_NextOrderRequestId",
                        column: x => x.NextOrderRequestId,
                        principalTable: "NextOrderRequests",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_NextOrderRequestItems_Products_ProductId",
                        column: x => x.ProductId,
                        principalTable: "Products",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ConversationMessages",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    ConversationId = table.Column<int>(type: "int", nullable: false),
                    FromBakery = table.Column<bool>(type: "bit", nullable: false),
                    Body = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    EmailFailed = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ConversationMessages", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ConversationMessages_Conversations_ConversationId",
                        column: x => x.ConversationId,
                        principalTable: "Conversations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.InsertData(
                table: "CommonQuestions",
                columns: new[] { "Id", "Answer", "Question", "SortOrder" },
                values: new object[,]
                {
                    { 1, "I bake for scheduled pickup dates. Choose your preferred date on the Order page to see which flavors are available and how many rolls remain.", "How do pickup dates work?", 1 },
                    { 2, "Yes! Use the custom order form to share your date, headcount, flavors, and inspiration photos. Squadron breakfasts, baby showers, and holidays are always welcome.", "Do you offer custom flavors or large event trays?", 2 },
                    { 3, "Each bake lists its allergens and full ingredients in the lineup. Because everything is made in a home kitchen that handles wheat, dairy, eggs, and nuts, please reach out before ordering if you have a severe allergy.", "What about food allergies?", 3 },
                    { 4, "Online orders are for free local pickup. If you need local delivery or a short-notice bake, send me a message above first and I'll let you know if I can make it work.", "Can I get delivery instead of pickup?", 4 }
                });

            migrationBuilder.CreateIndex(
                name: "IX_AspNetRoleClaims_RoleId",
                table: "AspNetRoleClaims",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "RoleNameIndex",
                table: "AspNetRoles",
                column: "NormalizedName",
                unique: true,
                filter: "[NormalizedName] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserClaims_UserId",
                table: "AspNetUserClaims",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserLogins_UserId",
                table: "AspNetUserLogins",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_AspNetUserRoles_RoleId",
                table: "AspNetUserRoles",
                column: "RoleId");

            migrationBuilder.CreateIndex(
                name: "EmailIndex",
                table: "AspNetUsers",
                column: "NormalizedEmail");

            migrationBuilder.CreateIndex(
                name: "UserNameIndex",
                table: "AspNetUsers",
                column: "NormalizedUserName",
                unique: true,
                filter: "[NormalizedUserName] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_BlockedDates_Date",
                table: "BlockedDates",
                column: "Date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ContactChannels_SortOrder",
                table: "ContactChannels",
                column: "SortOrder");

            migrationBuilder.CreateIndex(
                name: "IX_ConversationMessages_ConversationId",
                table: "ConversationMessages",
                column: "ConversationId");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_CustomerId",
                table: "Conversations",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_CustomRequestId",
                table: "Conversations",
                column: "CustomRequestId",
                unique: true,
                filter: "[CustomRequestId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_OrderId",
                table: "Conversations",
                column: "OrderId",
                unique: true,
                filter: "[OrderId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_Token",
                table: "Conversations",
                column: "Token",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_CustomRequestImages_CustomRequestId",
                table: "CustomRequestImages",
                column: "CustomRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomRequestImages_ImagePath",
                table: "CustomRequestImages",
                column: "ImagePath");

            migrationBuilder.CreateIndex(
                name: "IX_CustomRequestItems_CustomRequestId",
                table: "CustomRequestItems",
                column: "CustomRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomRequestItems_ProductId",
                table: "CustomRequestItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomRequests_OrderId",
                table: "CustomRequests",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_CustomRequests_QuoteToken",
                table: "CustomRequests",
                column: "QuoteToken",
                unique: true,
                filter: "[QuoteToken] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_CustomRequests_Status",
                table: "CustomRequests",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_EmailCampaignDelivery_EmailCampaignId",
                table: "EmailCampaignDelivery",
                column: "EmailCampaignId");

            migrationBuilder.CreateIndex(
                name: "IX_EmailCampaigns_CreatedAt",
                table: "EmailCampaigns",
                column: "CreatedAt");

            migrationBuilder.CreateIndex(
                name: "IX_EmailCampaigns_PickupDayId",
                table: "EmailCampaigns",
                column: "PickupDayId");

            migrationBuilder.CreateIndex(
                name: "IX_ManualPayments_Date",
                table: "ManualPayments",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_NextOrderRequestItems_NextOrderRequestId",
                table: "NextOrderRequestItems",
                column: "NextOrderRequestId");

            migrationBuilder.CreateIndex(
                name: "IX_NextOrderRequestItems_ProductId",
                table: "NextOrderRequestItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_NextOrderRequests_ArchivedAt",
                table: "NextOrderRequests",
                column: "ArchivedAt");

            migrationBuilder.CreateIndex(
                name: "IX_NextOrderRequests_TargetPickupDayId",
                table: "NextOrderRequests",
                column: "TargetPickupDayId");

            migrationBuilder.CreateIndex(
                name: "IX_OrderItems_OrderId",
                table: "OrderItems",
                column: "OrderId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_ConfirmationCode",
                table: "Orders",
                column: "ConfirmationCode");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_CustomerId",
                table: "Orders",
                column: "CustomerId");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_PickupDate",
                table: "Orders",
                column: "PickupDate");

            migrationBuilder.CreateIndex(
                name: "IX_Orders_StripePaymentIntentId",
                table: "Orders",
                column: "StripePaymentIntentId",
                unique: true,
                filter: "[StripePaymentIntentId] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_PickupDayItems_PickupDayId_ProductId",
                table: "PickupDayItems",
                columns: new[] { "PickupDayId", "ProductId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickupDayItems_ProductId",
                table: "PickupDayItems",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PickupDays_Date",
                table: "PickupDays",
                column: "Date",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickupSubscribers_Email",
                table: "PickupSubscribers",
                column: "Email",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickupSubscribers_UnsubscribeToken",
                table: "PickupSubscribers",
                column: "UnsubscribeToken",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PickupSubscribers_UserId",
                table: "PickupSubscribers",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductImages_ImagePath",
                table: "ProductImages",
                column: "ImagePath");

            migrationBuilder.CreateIndex(
                name: "IX_ProductImages_ProductId",
                table: "ProductImages",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_ProductIngredients_ProductId",
                table: "ProductIngredients",
                column: "ProductId");

            migrationBuilder.CreateIndex(
                name: "IX_PromoCodeRecipients_PromoCodeId_Email",
                table: "PromoCodeRecipients",
                columns: new[] { "PromoCodeId", "Email" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PromoCodeRecipients_UserId",
                table: "PromoCodeRecipients",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_PromoCodes_Code",
                table: "PromoCodes",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_PromoEmailDelivery_PromoCodeId",
                table: "PromoEmailDelivery",
                column: "PromoCodeId");

            migrationBuilder.CreateIndex(
                name: "IX_Purchases_Date",
                table: "Purchases",
                column: "Date");

            migrationBuilder.CreateIndex(
                name: "IX_SavedThemePalettes_Name",
                table: "SavedThemePalettes",
                column: "Name");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AspNetRoleClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserClaims");

            migrationBuilder.DropTable(
                name: "AspNetUserLogins");

            migrationBuilder.DropTable(
                name: "AspNetUserRoles");

            migrationBuilder.DropTable(
                name: "AspNetUserTokens");

            migrationBuilder.DropTable(
                name: "BlockedDates");

            migrationBuilder.DropTable(
                name: "CommonQuestions");

            migrationBuilder.DropTable(
                name: "ContactChannels");

            migrationBuilder.DropTable(
                name: "ConversationMessages");

            migrationBuilder.DropTable(
                name: "CustomerProfiles");

            migrationBuilder.DropTable(
                name: "CustomRequestImages");

            migrationBuilder.DropTable(
                name: "CustomRequestItems");

            migrationBuilder.DropTable(
                name: "EmailCampaignDelivery");

            migrationBuilder.DropTable(
                name: "ManualPayments");

            migrationBuilder.DropTable(
                name: "NextOrderRequestItems");

            migrationBuilder.DropTable(
                name: "OrderItems");

            migrationBuilder.DropTable(
                name: "PickupDayItems");

            migrationBuilder.DropTable(
                name: "PickupSubscribers");

            migrationBuilder.DropTable(
                name: "ProductImages");

            migrationBuilder.DropTable(
                name: "ProductIngredients");

            migrationBuilder.DropTable(
                name: "PromoCodeRecipients");

            migrationBuilder.DropTable(
                name: "PromoEmailDelivery");

            migrationBuilder.DropTable(
                name: "Purchases");

            migrationBuilder.DropTable(
                name: "SavedThemePalettes");

            migrationBuilder.DropTable(
                name: "SiteCopy");

            migrationBuilder.DropTable(
                name: "SiteThemes");

            migrationBuilder.DropTable(
                name: "StoreSettings");

            migrationBuilder.DropTable(
                name: "StripeEvents");

            migrationBuilder.DropTable(
                name: "Testimonials");

            migrationBuilder.DropTable(
                name: "AspNetRoles");

            migrationBuilder.DropTable(
                name: "AspNetUsers");

            migrationBuilder.DropTable(
                name: "Conversations");

            migrationBuilder.DropTable(
                name: "EmailCampaigns");

            migrationBuilder.DropTable(
                name: "NextOrderRequests");

            migrationBuilder.DropTable(
                name: "Products");

            migrationBuilder.DropTable(
                name: "PromoCodes");

            migrationBuilder.DropTable(
                name: "CustomRequests");

            migrationBuilder.DropTable(
                name: "PickupDays");

            migrationBuilder.DropTable(
                name: "Orders");
        }
    }
}
