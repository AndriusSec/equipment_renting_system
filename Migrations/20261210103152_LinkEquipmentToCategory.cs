using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PROJEKTAS.Migrations
{
    /// <inheritdoc />
    public partial class LinkEquipmentToCategory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_EquipmentItems_CategoryId",
                table: "EquipmentItems",
                column: "CategoryId");

            migrationBuilder.AddForeignKey(
                name: "FK_EquipmentItems_EquipmentCategories_CategoryId",
                table: "EquipmentItems",
                column: "CategoryId",
                principalTable: "EquipmentCategories",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EquipmentItems_EquipmentCategories_CategoryId",
                table: "EquipmentItems");

            migrationBuilder.DropIndex(
                name: "IX_EquipmentItems_CategoryId",
                table: "EquipmentItems");
        }
    }
}
