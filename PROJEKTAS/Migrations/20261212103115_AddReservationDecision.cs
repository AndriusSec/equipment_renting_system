using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace PROJEKTAS.Migrations
{
    /// <inheritdoc />
    public partial class AddReservationDecision : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "DecidedAtUtc",
                table: "EquipmentReservations",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DecidedByUserId",
                table: "EquipmentReservations",
                type: "nvarchar(450)",
                maxLength: 450,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "Decision",
                table: "EquipmentReservations",
                type: "int",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DecidedAtUtc",
                table: "EquipmentReservations");

            migrationBuilder.DropColumn(
                name: "DecidedByUserId",
                table: "EquipmentReservations");

            migrationBuilder.DropColumn(
                name: "Decision",
                table: "EquipmentReservations");
        }
    }
}
