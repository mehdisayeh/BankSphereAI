using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.CreditAssessment.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCreditApplicationDirectoryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Applications_CustomerId_SubmittedAtUtc_Id",
                schema: "credit",
                table: "Applications",
                columns: new[] { "CustomerId", "SubmittedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Applications_Status_SubmittedAtUtc_Id",
                schema: "credit",
                table: "Applications",
                columns: new[] { "Status", "SubmittedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Applications_SubmittedAtUtc_Id",
                schema: "credit",
                table: "Applications",
                columns: new[] { "SubmittedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Applications_CustomerId_SubmittedAtUtc_Id",
                schema: "credit",
                table: "Applications");

            migrationBuilder.DropIndex(
                name: "IX_Applications_Status_SubmittedAtUtc_Id",
                schema: "credit",
                table: "Applications");

            migrationBuilder.DropIndex(
                name: "IX_Applications_SubmittedAtUtc_Id",
                schema: "credit",
                table: "Applications");
        }
    }
}
