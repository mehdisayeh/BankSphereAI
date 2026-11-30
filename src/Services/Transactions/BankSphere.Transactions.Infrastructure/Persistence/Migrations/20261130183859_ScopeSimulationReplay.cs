using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Transactions.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ScopeSimulationReplay : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_Source_ExternalTransactionReference",
                schema: "transactions",
                table: "Transactions");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_AccountId_CustomerId_Source_ExternalTransactionReference",
                schema: "transactions",
                table: "Transactions",
                columns: new[] { "AccountId", "CustomerId", "Source", "ExternalTransactionReference" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_AccountId_CustomerId_Source_ExternalTransactionReference",
                schema: "transactions",
                table: "Transactions");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_Source_ExternalTransactionReference",
                schema: "transactions",
                table: "Transactions",
                columns: new[] { "Source", "ExternalTransactionReference" },
                unique: true);
        }
    }
}
