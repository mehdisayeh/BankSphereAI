using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Compliance.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddComplianceWorkflowAudit : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Actor",
                schema: "compliance",
                table: "ComplianceCaseDocuments",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "OpenedBy",
                schema: "compliance",
                table: "Cases",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Actor",
                schema: "compliance",
                table: "ComplianceCaseDocuments");

            migrationBuilder.DropColumn(
                name: "OpenedBy",
                schema: "compliance",
                table: "Cases");
        }
    }
}
