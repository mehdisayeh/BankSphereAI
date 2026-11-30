using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.FraudInvestigation.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddInvestigationDirectoryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_FraudCaseTransactionLinks_TransactionId",
                schema: "fraudinvestigation",
                table: "FraudCaseTransactionLinks",
                column: "TransactionId");

            migrationBuilder.CreateIndex(
                name: "IX_Cases_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases",
                columns: new[] { "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_CustomerId_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases",
                columns: new[] { "CustomerId", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_Status_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases",
                columns: new[] { "Status", "CreatedAtUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Cases_TransactionId_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases",
                columns: new[] { "TransactionId", "CreatedAtUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_FraudCaseTransactionLinks_TransactionId",
                schema: "fraudinvestigation",
                table: "FraudCaseTransactionLinks");

            migrationBuilder.DropIndex(
                name: "IX_Cases_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_CustomerId_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_Status_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases");

            migrationBuilder.DropIndex(
                name: "IX_Cases_TransactionId_CreatedAtUtc_Id",
                schema: "fraudinvestigation",
                table: "Cases");
        }
    }
}
