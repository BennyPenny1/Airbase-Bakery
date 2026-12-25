using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace AirbaseBakery.Core.Data.Migrations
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
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    NormalizedName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetRoles", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetUsers",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false),
                    UserName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    NormalizedUserName = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    NormalizedEmail = table.Column<string>(type: "TEXT", maxLength: 256, nullable: true),
                    EmailConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    PasswordHash = table.Column<string>(type: "TEXT", nullable: true),
                    SecurityStamp = table.Column<string>(type: "TEXT", nullable: true),
                    ConcurrencyStamp = table.Column<string>(type: "TEXT", nullable: true),
                    PhoneNumber = table.Column<string>(type: "TEXT", nullable: true),
                    PhoneNumberConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    TwoFactorEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    LockoutEnd = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LockoutEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    AccessFailedCount = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AspNetUsers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "BlockedDates",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlockedDates", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CommonQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Question = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Answer = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CommonQuestions", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ContactChannels",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ChannelType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Platform = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Subtitle = table.Column<string>(type: "TEXT", maxLength: 240, nullable: true),
                    Value = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ContactChannels", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "CustomerProfiles",
                columns: table => new
                {
                    UserId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: false),
                    FullName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CustomerProfiles", x => x.UserId);
                });

            migrationBuilder.CreateTable(
                name: "ManualPayments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    AmountCents = table.Column<long>(type: "INTEGER", nullable: false),
                    UnitCostCents = table.Column<int>(type: "INTEGER", nullable: true),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: true),
                    ProductName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    Customer = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    PaymentMethod = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ManualPayments", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Orders",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CustomerId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: false),
                    GuestName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    GuestEmail = table.Column<string>(type: "TEXT", maxLength: 254, nullable: true),
                    GuestKey = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    PickupDate = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    PaymentStatus = table.Column<string>(type: "TEXT", nullable: false),
                    FulfillmentStatus = table.Column<string>(type: "TEXT", nullable: false),
                    StripePaymentIntentId = table.Column<string>(type: "TEXT", nullable: true),
                    NotificationAttempts = table.Column<int>(type: "INTEGER", nullable: false),
                    NotificationSentAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    NotificationError = table.Column<string>(type: "TEXT", nullable: true),
                    CustomerNotes = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    PromoCode = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    DiscountCents = table.Column<long>(type: "INTEGER", nullable: false),
                    IsCustomOrder = table.Column<bool>(type: "INTEGER", nullable: false),
                    CustomRequestId = table.Column<int>(type: "INTEGER", nullable: true),
                    PaidAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    RefundStartedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    RefundedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    RefundedCents = table.Column<long>(type: "INTEGER", nullable: false),
                    StripeRefundId = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    RefundReason = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    RefundedBy = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    ConfirmationCode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: true),
                    CustomerConfirmationSentAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    ReadyEmailSentAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Orders", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PickupDays",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 160, nullable: true),
                    PickupWindow = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Location = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Instructions = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    OrderCutoffDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    FreeRefundDeadlineDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    OrdersClosedManually = table.Column<bool>(type: "INTEGER", nullable: false),
                    CutoffNotificationSentAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    MaxTotalRolls = table.Column<int>(type: "INTEGER", nullable: true),
                    IsPublished = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    AnnouncementSentAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupDays", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PickupSubscribers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    UserId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IsSubscribed = table.Column<bool>(type: "INTEGER", nullable: false),
                    UnsubscribeToken = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SubscribedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UnsubscribedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PickupSubscribers", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Products",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    PriceCents = table.Column<int>(type: "INTEGER", nullable: false),
                    SalePriceCents = table.Column<int>(type: "INTEGER", nullable: true),
                    SaleStartDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    SaleEndDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    RollingPriceStartQuantity = table.Column<int>(type: "INTEGER", nullable: true),
                    RollingAdditionalPriceCents = table.Column<int>(type: "INTEGER", nullable: true),
                    UnitCostCents = table.Column<int>(type: "INTEGER", nullable: true),
                    MinimumQuantity = table.Column<int>(type: "INTEGER", nullable: false),
                    IsAvailable = table.Column<bool>(type: "INTEGER", nullable: false),
                    ImagePath = table.Column<string>(type: "TEXT", nullable: true),
                    TopDownImagePath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    SeasonKeys = table.Column<string>(type: "TEXT", nullable: false),
                    IsFavorite = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisplayOrder = table.Column<int>(type: "INTEGER", nullable: true),
                    ServingSize = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Allergens = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Ingredients = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Products", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "PromoCodes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Code = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    PercentOff = table.Column<int>(type: "INTEGER", nullable: true),
                    AmountOffCents = table.Column<int>(type: "INTEGER", nullable: true),
                    ExpiresOn = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    MaxUses = table.Column<int>(type: "INTEGER", nullable: true),
                    TimesUsed = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    IsRestrictedToRecipients = table.Column<bool>(type: "INTEGER", nullable: false),
                    EmailSubject = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    EmailBody = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: true),
                    EmailsUnsent = table.Column<int>(type: "INTEGER", nullable: false),
                    EmailSendingAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PromoCodes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Purchases",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Date = table.Column<DateOnly>(type: "TEXT", nullable: false),
                    AmountCents = table.Column<long>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    IncludedInBakeCosts = table.Column<bool>(type: "INTEGER", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    Vendor = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Purchases", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SavedThemePalettes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    PrimaryColor = table.Column<string>(type: "TEXT", maxLength: 7, nullable: false),
                    SurfaceColor = table.Column<string>(type: "TEXT", maxLength: 7, nullable: false),
                    AccentColor = table.Column<string>(type: "TEXT", maxLength: 7, nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SavedThemePalettes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteCopy",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    HomeAboutHeading = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    HomeAboutBody = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    HomeAboutStampWord = table.Column<string>(type: "TEXT", maxLength: 12, nullable: true),
                    HomeAboutStampTop = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    HomeAboutStampBottom = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    AboutHeading = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    AboutIntro = table.Column<string>(type: "TEXT", maxLength: 600, nullable: false),
                    AboutBody = table.Column<string>(type: "TEXT", maxLength: 6000, nullable: false),
                    AboutVerse = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    AboutVerseReference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    FooterAbout = table.Column<string>(type: "TEXT", maxLength: 600, nullable: false),
                    FooterVerse = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    FooterVerseReference = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    AnnouncementBar = table.Column<string>(type: "TEXT", maxLength: 240, nullable: true),
                    PickupInstructions = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    HeroKickerTop = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    HeroHeading = table.Column<string>(type: "TEXT", maxLength: 160, nullable: true),
                    HeroKickerBottom = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    HeroDescription = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    MenuIntro = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    OrderingHeading = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    OrderingIntro = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    Step1Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Step1Body = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    Step1StampWord = table.Column<string>(type: "TEXT", maxLength: 12, nullable: true),
                    Step1StampTop = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Step1StampBottom = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Step2Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Step2Body = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    Step2StampWord = table.Column<string>(type: "TEXT", maxLength: 12, nullable: true),
                    Step2StampTop = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Step2StampBottom = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Step3Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Step3Body = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    Step3StampWord = table.Column<string>(type: "TEXT", maxLength: 12, nullable: true),
                    Step3StampTop = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Step3StampBottom = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Step4Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Step4Body = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    Step4StampWord = table.Column<string>(type: "TEXT", maxLength: 12, nullable: true),
                    Step4StampTop = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    Step4StampBottom = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    DropAlertsHeading = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    DropAlertsBody = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    DropAlertsStampWord = table.Column<string>(type: "TEXT", maxLength: 12, nullable: true),
                    DropAlertsStampTop = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    DropAlertsStampBottom = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    CatalogHeading = table.Column<string>(type: "TEXT", maxLength: 160, nullable: true),
                    CatalogSubtitle = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    HeroPhotoPath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    DropAlertsPhotoPath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    AboutPhotoPath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    AboutPagePhotoPath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    AboutKickerTop = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    AboutKickerBottom = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Owner1Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Owner1Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Owner1Bio = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    Owner2Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Owner2Title = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    Owner2Bio = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteCopy", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "SiteThemes",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false),
                    PrimaryColor = table.Column<string>(type: "TEXT", maxLength: 7, nullable: true),
                    SurfaceColor = table.Column<string>(type: "TEXT", maxLength: 7, nullable: true),
                    AccentColor = table.Column<string>(type: "TEXT", maxLength: 7, nullable: true),
                    LogoImagePath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    WideLogoImagePath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    FaviconImagePath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SiteThemes", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StoreSettings",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    MinimumNoticeDays = table.Column<int>(type: "INTEGER", nullable: false),
                    TimeZoneId = table.Column<string>(type: "TEXT", nullable: false),
                    CalendarFeedToken = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    VisitorPassToken = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    OrdersPaused = table.Column<bool>(type: "INTEGER", nullable: false),
                    OrdersPausedMessage = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    SeasonalThemeEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    DisabledSeasonKeys = table.Column<string>(type: "TEXT", nullable: false),
                    BasedLocation = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    CommonPickupLocation = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true),
                    LocationAddress = table.Column<string>(type: "TEXT", maxLength: 400, nullable: true),
                    LocationMapUrl = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    PrivacyLastUpdated = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    MaintenanceEnabled = table.Column<bool>(type: "INTEGER", nullable: true),
                    MaintenanceBackDate = table.Column<DateTime>(type: "TEXT", nullable: true),
                    MaintenanceBadge = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    MaintenanceHeading = table.Column<string>(type: "TEXT", maxLength: 160, nullable: true),
                    MaintenanceMessage = table.Column<string>(type: "TEXT", maxLength: 600, nullable: true),
                    MaintenanceFooterNote = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    OrderVerificationSecret = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StoreSettings", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "StripeEvents",
                columns: table => new
                {
                    Id = table.Column<string>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_StripeEvents", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Testimonials",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Quote = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    Attribution = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Testimonials", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AspNetRoleClaims",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RoleId = table.Column<string>(type: "TEXT", nullable: false),
                    ClaimType = table.Column<string>(type: "TEXT", nullable: true),
                    ClaimValue = table.Column<string>(type: "TEXT", nullable: true)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    ClaimType = table.Column<string>(type: "TEXT", nullable: true),
                    ClaimValue = table.Column<string>(type: "TEXT", nullable: true)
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
                    LoginProvider = table.Column<string>(type: "TEXT", nullable: false),
                    ProviderKey = table.Column<string>(type: "TEXT", nullable: false),
                    ProviderDisplayName = table.Column<string>(type: "TEXT", nullable: true),
                    UserId = table.Column<string>(type: "TEXT", nullable: false)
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
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    RoleId = table.Column<string>(type: "TEXT", nullable: false)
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
                    UserId = table.Column<string>(type: "TEXT", nullable: false),
                    LoginProvider = table.Column<string>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Value = table.Column<string>(type: "TEXT", nullable: true)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CustomerId = table.Column<string>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", nullable: false),
                    Email = table.Column<string>(type: "TEXT", nullable: false),
                    ApproximateDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    Description = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    RequestType = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    OwnerResponse = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    ApprovedPickupDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    ApprovedPickupWindow = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true),
                    ApprovedPickupLocation = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ApprovedPickupInstructions = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CatalogProductId = table.Column<int>(type: "INTEGER", nullable: true),
                    OrderId = table.Column<int>(type: "INTEGER", nullable: true),
                    QuotedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    CustomerRespondedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    QuoteToken = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ServiceFeeCents = table.Column<int>(type: "INTEGER", nullable: true),
                    TargetPickupDayId = table.Column<int>(type: "INTEGER", nullable: true),
                    PaymentCutoffDate = table.Column<DateOnly>(type: "TEXT", nullable: true),
                    HandledAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    OrderId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: true),
                    ProductName = table.Column<string>(type: "TEXT", nullable: false),
                    Quantity = table.Column<int>(type: "INTEGER", nullable: false),
                    UnitPriceCents = table.Column<int>(type: "INTEGER", nullable: false),
                    LineTotalCents = table.Column<long>(type: "INTEGER", nullable: true),
                    UnitCostCents = table.Column<int>(type: "INTEGER", nullable: true),
                    IsFee = table.Column<bool>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PickupDayId = table.Column<int>(type: "INTEGER", nullable: true),
                    Subject = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Headline = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    MessageBody = table.Column<string>(type: "TEXT", maxLength: 5000, nullable: false),
                    Audience = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    HeroImagePath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    CtaLabel = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    IncludeMenu = table.Column<bool>(type: "INTEGER", nullable: false),
                    IncludePickupInfo = table.Column<bool>(type: "INTEGER", nullable: false),
                    RecipientCount = table.Column<int>(type: "INTEGER", nullable: false),
                    SentCount = table.Column<int>(type: "INTEGER", nullable: false),
                    FailedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ErrorSummary = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CustomerId = table.Column<string>(type: "TEXT", nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    TargetPickupDayId = table.Column<int>(type: "INTEGER", nullable: true),
                    CustomBakeNotes = table.Column<string>(type: "TEXT", maxLength: 5000, nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ArchivedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PickupDayId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: false),
                    StockLimit = table.Column<int>(type: "INTEGER", nullable: true),
                    MaxPerOrder = table.Column<int>(type: "INTEGER", nullable: true),
                    SalePriceCents = table.Column<int>(type: "INTEGER", nullable: true),
                    RollingPriceStartQuantityOverride = table.Column<int>(type: "INTEGER", nullable: true),
                    RollingAdditionalPriceCentsOverride = table.Column<int>(type: "INTEGER", nullable: true),
                    DisableRollingPricing = table.Column<bool>(type: "INTEGER", nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: false),
                    ImagePath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Quantity = table.Column<decimal>(type: "TEXT", precision: 10, scale: 3, nullable: false),
                    Unit = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    PerRolls = table.Column<int>(type: "INTEGER", nullable: false),
                    Category = table.Column<string>(type: "TEXT", maxLength: 60, nullable: false),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PromoCodeId = table.Column<int>(type: "INTEGER", nullable: false),
                    UserId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true),
                    Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false),
                    CustomerName = table.Column<string>(type: "TEXT", maxLength: 120, nullable: true)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PromoCodeId = table.Column<int>(type: "INTEGER", nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 256, nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Token = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CustomerId = table.Column<string>(type: "TEXT", maxLength: 450, nullable: true),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false),
                    Topic = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    OrderId = table.Column<int>(type: "INTEGER", nullable: true),
                    CustomRequestId = table.Column<int>(type: "INTEGER", nullable: true),
                    NeedsReply = table.Column<bool>(type: "INTEGER", nullable: false),
                    CustomerUnread = table.Column<bool>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CustomRequestId = table.Column<int>(type: "INTEGER", nullable: false),
                    ImagePath = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    CustomRequestId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: false),
                    Quantity = table.Column<int>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    EmailCampaignId = table.Column<int>(type: "INTEGER", nullable: false),
                    Email = table.Column<string>(type: "TEXT", maxLength: 254, nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    NextOrderRequestId = table.Column<int>(type: "INTEGER", nullable: false),
                    ProductId = table.Column<int>(type: "INTEGER", nullable: false),
                    Quantity = table.Column<int>(type: "INTEGER", nullable: false)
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
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    ConversationId = table.Column<int>(type: "INTEGER", nullable: false),
                    FromBakery = table.Column<bool>(type: "INTEGER", nullable: false),
                    Body = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    SentAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    EmailFailed = table.Column<bool>(type: "INTEGER", nullable: false)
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
                unique: true);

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
                unique: true);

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
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Conversations_OrderId",
                table: "Conversations",
                column: "OrderId",
                unique: true);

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
                unique: true);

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
                unique: true);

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
