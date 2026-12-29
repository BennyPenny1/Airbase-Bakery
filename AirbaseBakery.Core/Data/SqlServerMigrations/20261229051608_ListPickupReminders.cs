using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AirbaseBakery.Core.Data.SqlServerMigrations
{
    /// <inheritdoc />
    public partial class ListPickupReminders : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SentReminders_OrderId_PickupDate_DaysBefore",
                table: "SentReminders");

            migrationBuilder.AddColumn<int>(
                name: "Minutes",
                table: "SentReminders",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Times",
                table: "PickupReminderChoices",
                type: "nvarchar(max)",
                nullable: false,
                defaultValue: "[{\"DaysBefore\":1,\"Minutes\":1080}]");

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "TimesChangedAt",
                table: "PickupReminderChoices",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SentReminders_OrderId_PickupDate_DaysBefore_Minutes",
                table: "SentReminders",
                columns: new[] { "OrderId", "PickupDate", "DaysBefore", "Minutes" },
                unique: true,
                filter: "[Minutes] IS NOT NULL");

            // The times people chose stay. One on the pickup day was a morning hour: it now counts back from pickup, which usually starts at 9.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE PickupReminderChoices SET Times = ''['' + SUBSTRING(CASE WHEN TwoDaysBeforeHour IS NULL THEN '''' ELSE '',{"DaysBefore":2,"Minutes":'' + CAST(TwoDaysBeforeHour * 60 AS nvarchar(10)) + ''}'' END + CASE WHEN DayBeforeHour IS NULL THEN '''' ELSE '',{"DaysBefore":1,"Minutes":'' + CAST(DayBeforeHour * 60 AS nvarchar(10)) + ''}'' END + CASE WHEN SameDayHour IS NULL THEN '''' ELSE '',{"DaysBefore":0,"Minutes":'' + CAST((9 - SameDayHour) * 60 AS nvarchar(10)) + ''}'' END, 2, 400) + '']''')
                """);

            // Whoever said no to news doesn't start getting it on a phone they add later.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE PickupReminderChoices SET NewsByPhone = 0 WHERE (EXISTS (SELECT 1 FROM PushDevices d WHERE d.UserId = PickupReminderChoices.UserId AND d.WantsNews = 0) OR EXISTS (SELECT 1 FROM PickupSubscribers s WHERE s.UserId = PickupReminderChoices.UserId AND s.IsSubscribed = 0)) AND NOT EXISTS (SELECT 1 FROM PushDevices d WHERE d.UserId = PickupReminderChoices.UserId AND d.WantsNews = 1)')
                """);

            migrationBuilder.Sql("""
                EXEC(N'INSERT INTO PickupReminderChoices (UserId, Times, ByEmail, ByPhone, NewsByPhone) SELECT u.Id, ''[{"DaysBefore":1,"Minutes":1080}]'', 1, 1, 0 FROM AspNetUsers u WHERE NOT EXISTS (SELECT 1 FROM PickupReminderChoices c WHERE c.UserId = u.Id) AND (EXISTS (SELECT 1 FROM PushDevices d WHERE d.UserId = u.Id AND d.WantsNews = 0) OR EXISTS (SELECT 1 FROM PickupSubscribers s WHERE s.UserId = u.Id AND s.IsSubscribed = 0)) AND NOT EXISTS (SELECT 1 FROM PushDevices d WHERE d.UserId = u.Id AND d.WantsNews = 1)')
                """);

            migrationBuilder.DropColumn(
                name: "DayBeforeHour",
                table: "PickupReminderChoices");

            migrationBuilder.DropColumn(
                name: "SameDayHour",
                table: "PickupReminderChoices");

            migrationBuilder.DropColumn(
                name: "TwoDaysBeforeHour",
                table: "PickupReminderChoices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_SentReminders_OrderId_PickupDate_DaysBefore_Minutes",
                table: "SentReminders");

            migrationBuilder.DropColumn(
                name: "Minutes",
                table: "SentReminders");

            migrationBuilder.DropColumn(
                name: "Times",
                table: "PickupReminderChoices");

            migrationBuilder.DropColumn(
                name: "TimesChangedAt",
                table: "PickupReminderChoices");

            migrationBuilder.AddColumn<int>(
                name: "DayBeforeHour",
                table: "PickupReminderChoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "SameDayHour",
                table: "PickupReminderChoices",
                type: "int",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "TwoDaysBeforeHour",
                table: "PickupReminderChoices",
                type: "int",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_SentReminders_OrderId_PickupDate_DaysBefore",
                table: "SentReminders",
                columns: new[] { "OrderId", "PickupDate", "DaysBefore" },
                unique: true);
        }
    }
}
