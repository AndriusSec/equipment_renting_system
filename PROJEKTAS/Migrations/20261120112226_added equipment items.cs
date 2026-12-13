using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

#pragma warning disable CA1814 // Prefer jagged arrays over multidimensional

namespace PROJEKTAS.Migrations
{
    /// <inheritdoc />
    public partial class addedequipmentitems : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "EquipmentItems",
                columns: new[] { "Id", "CategoryId", "Description", "InventoryNumber", "Name" },
                values: new object[,]
                {
                    { 1, 1, "Gręžtuvas su dviem akumuliatoriais ir įkrovikliu.", "IR-001", "Akumuliatorinis gręžtuvas" },
                    { 2, 1, "Akumuliatorinis suktuvas varžtams sukti.", "IR-002", "Smūginis suktuvas" },
                    { 3, 2, "Elektrinis diskinis pjūklas medienai pjauti.", "IR-003", "Diskinis pjūklas" },
                    { 4, 2, "Elektrinis siaurapjūklis tiesiems ir lenktiems pjūviams.", "IR-004", "Siaurapjūklis" }
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "EquipmentItems",
                keyColumn: "Id",
                keyValue: 1);

            migrationBuilder.DeleteData(
                table: "EquipmentItems",
                keyColumn: "Id",
                keyValue: 2);

            migrationBuilder.DeleteData(
                table: "EquipmentItems",
                keyColumn: "Id",
                keyValue: 3);

            migrationBuilder.DeleteData(
                table: "EquipmentItems",
                keyColumn: "Id",
                keyValue: 4);
        }
    }
}
