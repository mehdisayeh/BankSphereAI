using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace BankSphere.Customers.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddCustomerDirectoryIndexes : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_CustomerContacts_ParentId",
                schema: "customers",
                table: "CustomerContacts");

            migrationBuilder.CreateIndex(
                name: "IX_Customers_KycStatus_Id",
                schema: "customers",
                table: "Customers",
                columns: new[] { "KycStatus", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Segment_Id",
                schema: "customers",
                table: "Customers",
                columns: new[] { "Segment", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Status_Id",
                schema: "customers",
                table: "Customers",
                columns: new[] { "Status", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_Customers_Type_Id",
                schema: "customers",
                table: "Customers",
                columns: new[] { "Type", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_CustomerContacts_ParentId",
                schema: "customers",
                table: "CustomerContacts",
                column: "ParentId")
                .Annotation("SqlServer:Include", new[] { "Type", "Value" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_Customers_KycStatus_Id",
                schema: "customers",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Segment_Id",
                schema: "customers",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Status_Id",
                schema: "customers",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_Customers_Type_Id",
                schema: "customers",
                table: "Customers");

            migrationBuilder.DropIndex(
                name: "IX_CustomerContacts_ParentId",
                schema: "customers",
                table: "CustomerContacts");

            migrationBuilder.CreateIndex(
                name: "IX_CustomerContacts_ParentId",
                schema: "customers",
                table: "CustomerContacts",
                column: "ParentId");
        }
    }
}
