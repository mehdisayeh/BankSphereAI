using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Transactions.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddTransactionDirectoryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_Transactions_CustomerId_TransactionDateUtc_Id",
                schema: "transactions",
                table: "Transactions",
                columns: new[] { "CustomerId", "TransactionDateUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_ExternalTransactionReference",
                schema: "transactions",
                table: "Transactions",
                column: "ExternalTransactionReference");

            migrationBuilder.CreateIndex(
                name: "IX_Transactions_TransactionDateUtc_Id",
                schema: "transactions",
                table: "Transactions",
                columns: new[] { "TransactionDateUtc", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Transactions_CustomerId_TransactionDateUtc_Id",
                schema: "transactions",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_ExternalTransactionReference",
                schema: "transactions",
                table: "Transactions");

            migrationBuilder.DropIndex(
                name: "IX_Transactions_TransactionDateUtc_Id",
                schema: "transactions",
                table: "Transactions");
        }
    }
}
