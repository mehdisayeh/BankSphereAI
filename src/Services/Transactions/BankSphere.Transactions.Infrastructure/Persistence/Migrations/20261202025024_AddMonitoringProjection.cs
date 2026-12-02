using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Transactions.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddMonitoringProjection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Alerts",
                schema: "transactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AccountId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    DetectedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Rule = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    RiskScore = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Alerts", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "InboxMessages",
                schema: "transactions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ProcessedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_InboxMessages", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "MonitoringCases",
                schema: "transactions",
                columns: table => new
                {
                    CaseId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    AlertId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    TransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    RiskLevel = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true),
                    Severity = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MonitoringCases", x => x.CaseId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_DetectedAtUtc_Id",
                schema: "transactions",
                table: "Alerts",
                columns: new[] { "DetectedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_TransactionId_DetectedAtUtc_Id",
                schema: "transactions",
                table: "Alerts",
                columns: new[] { "TransactionId", "DetectedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_MonitoringCases_AlertId_TransactionId",
                schema: "transactions",
                table: "MonitoringCases",
                columns: new[] { "AlertId", "TransactionId" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Alerts",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "InboxMessages",
                schema: "transactions");

            migrationBuilder.DropTable(
                name: "MonitoringCases",
                schema: "transactions");
        }
    }
}
