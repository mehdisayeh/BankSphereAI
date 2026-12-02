using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.FraudInvestigation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOperationalAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OperationalAudit",
                schema: "fraudinvestigation",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<string>(type: "nvarchar(100)", maxLength: 100, nullable: false),
                    Domain = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Action = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    EntityType = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PreviousState = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ResultingState = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OperationalAudit", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_OperationalAudit_ActorId_OccurredAtUtc",
                schema: "fraudinvestigation",
                table: "OperationalAudit",
                columns: new[] { "ActorId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_OperationalAudit_CorrelationId",
                schema: "fraudinvestigation",
                table: "OperationalAudit",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_OperationalAudit_EntityId_OccurredAtUtc_Id",
                schema: "fraudinvestigation",
                table: "OperationalAudit",
                columns: new[] { "EntityId", "OccurredAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OperationalAudit",
                schema: "fraudinvestigation");
        }
    }
}
