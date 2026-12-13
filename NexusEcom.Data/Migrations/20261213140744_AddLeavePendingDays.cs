using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace NexusEcom.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddLeavePendingDays : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "PendingDays",
                table: "LeaveBalances",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            // Existing Pending requests already hold days: start each balance with the right reservation.
            migrationBuilder.Sql("""
                UPDATE "LeaveBalances" AS lb
                SET "PendingDays" = COALESCE((
                    SELECT SUM(l."TotalDays") FROM "Leaves" AS l
                    WHERE l."leaveBalanceId" = lb."leaveBalanceId" AND l."Status" = 'Pending'), 0);
                """);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "PendingDays",
                table: "LeaveBalances");
        }
    }
}
