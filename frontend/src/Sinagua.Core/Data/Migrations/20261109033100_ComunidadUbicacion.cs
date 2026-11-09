using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ComunidadUbicacion : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContactPhone",
                table: "Ajustes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Locality",
                table: "Ajustes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Municipality",
                table: "Ajustes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "State",
                table: "Ajustes",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Zone",
                table: "Ajustes",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ContactPhone",
                table: "Ajustes");

            migrationBuilder.DropColumn(
                name: "Locality",
                table: "Ajustes");

            migrationBuilder.DropColumn(
                name: "Municipality",
                table: "Ajustes");

            migrationBuilder.DropColumn(
                name: "State",
                table: "Ajustes");

            migrationBuilder.DropColumn(
                name: "Zone",
                table: "Ajustes");
        }
    }
}
