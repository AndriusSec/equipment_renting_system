using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PROJEKTAS.Migrations
{
    /// <inheritdoc />
    public partial class AddReservationCancellationHistory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EquipmentReservations_EquipmentItems_EquipmentId",
                table: "EquipmentReservations");

            migrationBuilder.AlterColumn<int>(
                name: "EquipmentId",
                table: "EquipmentReservations",
                type: "int",
                nullable: true,
                oldClrType: typeof(int),
                oldType: "int");

            migrationBuilder.AddColumn<string>(
                name: "ArchivedEquipmentName",
                table: "EquipmentReservations",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ArchivedInventoryNumber",
                table: "EquipmentReservations",
                type: "nvarchar(max)",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "CancelledAtUtc",
                table: "EquipmentReservations",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_EquipmentReservations_EquipmentItems_EquipmentId",
                table: "EquipmentReservations",
                column: "EquipmentId",
                principalTable: "EquipmentItems",
                principalColumn: "Id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_EquipmentReservations_EquipmentItems_EquipmentId",
                table: "EquipmentReservations");

            migrationBuilder.DropColumn(
                name: "ArchivedEquipmentName",
                table: "EquipmentReservations");

            migrationBuilder.DropColumn(
                name: "ArchivedInventoryNumber",
                table: "EquipmentReservations");

            migrationBuilder.DropColumn(
                name: "CancelledAtUtc",
                table: "EquipmentReservations");

            migrationBuilder.AlterColumn<int>(
                name: "EquipmentId",
                table: "EquipmentReservations",
                type: "int",
                nullable: false,
                defaultValue: 0,
                oldClrType: typeof(int),
                oldType: "int",
                oldNullable: true);

            migrationBuilder.AddForeignKey(
                name: "FK_EquipmentReservations_EquipmentItems_EquipmentId",
                table: "EquipmentReservations",
                column: "EquipmentId",
                principalTable: "EquipmentItems",
                principalColumn: "Id",
                onDelete: ReferentialAction.Cascade);
        }
    }
}
