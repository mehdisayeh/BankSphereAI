using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Compliance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddComplianceCaseDirectoryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Cases_CustomerId_OpenedAtUtc_Id",
                schema: "compliance",
                table: "Cases",
                columns: new[] { "CustomerId", "OpenedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_DueAtUtc_Id",
                schema: "compliance",
                table: "Cases",
                columns: new[] { "DueAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_OpenedAtUtc_Id",
                schema: "compliance",
                table: "Cases",
                columns: new[] { "OpenedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_Status_OpenedAtUtc_Id",
                schema: "compliance",
                table: "Cases",
                columns: new[] { "Status", "OpenedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Cases_CustomerId_OpenedAtUtc_Id",
                schema: "compliance",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_DueAtUtc_Id",
                schema: "compliance",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_OpenedAtUtc_Id",
                schema: "compliance",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_Status_OpenedAtUtc_Id",
                schema: "compliance",
                table: "Cases");
        }
    }
}
