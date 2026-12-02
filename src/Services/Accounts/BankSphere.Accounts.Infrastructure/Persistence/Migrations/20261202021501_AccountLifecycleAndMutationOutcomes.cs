using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Accounts.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AccountLifecycleAndMutationOutcomes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Action",
                schema: "accounts",
                table: "BankAccountStatusHistory",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "RestrictionId",
                schema: "accounts",
                table: "BankAccountStatusHistory",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "Version",
                schema: "accounts",
                table: "BankAccountStatusHistory",
                type: "bigint",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "MutationOutcomes",
                schema: "accounts",
                columns: table => new
                {
                    Scope = table.Column<string>(type: "char(64)", maxLength: 2000, nullable: false),
                    Fingerprint = table.Column<string>(type: "char(64)", maxLength: 2000, nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    StatusCode = table.Column<int>(type: "int", nullable: false),
                    Location = table.Column<string>(type: "nvarchar(512)", maxLength: 512, nullable: true),
                    ContentType = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    Body = table.Column<byte[]>(type: "varbinary(max)", nullable: false),
                    RequiresRead = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_MutationOutcomes", x => x.Scope);
                });

            migrationBuilder.CreateIndex(
                name: "IX_MutationOutcomes_ExpiresAtUtc",
                schema: "accounts",
                table: "MutationOutcomes",
                column: "ExpiresAtUtc");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "MutationOutcomes",
                schema: "accounts");

            migrationBuilder.DropColumn(
                name: "Action",
                schema: "accounts",
                table: "BankAccountStatusHistory");

            migrationBuilder.DropColumn(
                name: "RestrictionId",
                schema: "accounts",
                table: "BankAccountStatusHistory");

            migrationBuilder.DropColumn(
                name: "Version",
                schema: "accounts",
                table: "BankAccountStatusHistory");
        }
    }
}
