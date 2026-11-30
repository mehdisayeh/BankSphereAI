using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Accounts.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddAccountDirectoryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [accounts].[Accounts] WHERE DATALENGTH([ProductCode]) > 500)
                    THROW 50001, 'Account product codes exceed the domain limit. Reconcile them before applying this migration.', 1;
                """);

            migrationBuilder.AlterColumn<string>(
                name: "ProductCode",
                schema: "accounts",
                table: "Accounts",
                type: "nvarchar(250)",
                maxLength: 250,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(2000)",
                oldMaxLength: 2000);

            migrationBuilder.CreateIndex(
                name: "IX_BankAccountOwnerships_CustomerId_ParentId_StartDateUtc",
                schema: "accounts",
                table: "BankAccountOwnerships",
                columns: new[] { "CustomerId", "ParentId", "StartDateUtc" })
                .Annotation("SqlServer:Include", new[] { "EndDateUtc", "Type" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_Currency_Id",
                schema: "accounts",
                table: "Accounts",
                columns: new[] { "Currency", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_OpeningDateUtc_Id",
                schema: "accounts",
                table: "Accounts",
                columns: new[] { "OpeningDateUtc", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_ProductCode_Id",
                schema: "accounts",
                table: "Accounts",
                columns: new[] { "ProductCode", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_Status_Id",
                schema: "accounts",
                table: "Accounts",
                columns: new[] { "Status", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Accounts_Type_Id",
                schema: "accounts",
                table: "Accounts",
                columns: new[] { "Type", "Id" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_BankAccountOwnerships_CustomerId_ParentId_StartDateUtc",
                schema: "accounts",
                table: "BankAccountOwnerships");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_Currency_Id",
                schema: "accounts",
                table: "Accounts");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_OpeningDateUtc_Id",
                schema: "accounts",
                table: "Accounts");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_ProductCode_Id",
                schema: "accounts",
                table: "Accounts");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_Status_Id",
                schema: "accounts",
                table: "Accounts");

            migrationBuilder.DropIndex(
                name: "IX_Accounts_Type_Id",
                schema: "accounts",
                table: "Accounts");

            migrationBuilder.AlterColumn<string>(
                name: "ProductCode",
                schema: "accounts",
                table: "Accounts",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "nvarchar(250)",
                oldMaxLength: 250);
        }
    }
}
