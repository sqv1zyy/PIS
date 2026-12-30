using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Patentator.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class HardenPaymentLockAndDivisionDistricts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.UpdateData(
                table: "divisions",
                keyColumn: "id",
                keyValue: 1,
                column: "serviced_districts",
                value: "Тюмень:Центральный, Тюмень:Калининский, Тюмень:Ленинский, Тюмень:Восточный");

            migrationBuilder.UpdateData(
                table: "divisions",
                keyColumn: "id",
                keyValue: 2,
                column: "serviced_districts",
                value: "Тюмень:Центральный, Тюмень:Калининский, Тюмень:Ленинский, Тюмень:Восточный");

            migrationBuilder.CreateIndex(
                name: "IX_ndfl_payments_active_application_id",
                table: "ndfl_payments",
                column: "active_application_id",
                unique: true,
                filter: "\"active_application_id\" IS NOT NULL");

            migrationBuilder.AddForeignKey(
                name: "FK_ndfl_payments_patent_applications_active_application_id",
                table: "ndfl_payments",
                column: "active_application_id",
                principalTable: "patent_applications",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_ndfl_payments_patent_applications_active_application_id",
                table: "ndfl_payments");

            migrationBuilder.DropIndex(
                name: "IX_ndfl_payments_active_application_id",
                table: "ndfl_payments");

            migrationBuilder.UpdateData(
                table: "divisions",
                keyColumn: "id",
                keyValue: 1,
                column: "serviced_districts",
                value: "Центральный, Калининский, Ленинский, Восточный");

            migrationBuilder.UpdateData(
                table: "divisions",
                keyColumn: "id",
                keyValue: 2,
                column: "serviced_districts",
                value: "Центральный, Калининский, Ленинский, Восточный");
        }
    }
}
