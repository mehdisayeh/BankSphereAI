using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Identity.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAdministrationAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AdministrationAudits",
                schema: "identity",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    ActorId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    EntityId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    Action = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Outcome = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    PreviousState = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true),
                    ResultingState = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AdministrationAudits", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AdministrationAudits_ActorId_OccurredAtUtc",
                schema: "identity",
                table: "AdministrationAudits",
                columns: new[] { "ActorId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AdministrationAudits_CorrelationId",
                schema: "identity",
                table: "AdministrationAudits",
                column: "CorrelationId");

            migrationBuilder.CreateIndex(
                name: "IX_AdministrationAudits_EntityId_OccurredAtUtc",
                schema: "identity",
                table: "AdministrationAudits",
                columns: new[] { "EntityId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AdministrationAudits_OccurredAtUtc_Id",
                schema: "identity",
                table: "AdministrationAudits",
                columns: new[] { "OccurredAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AdministrationAudits",
                schema: "identity");
        }
    }
}
