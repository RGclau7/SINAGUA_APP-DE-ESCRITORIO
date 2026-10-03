using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class MultasLocal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<Guid>(
                name: "PeriodoId",
                table: "Cargos",
                type: "TEXT",
                nullable: true,
                oldClrType: typeof(Guid),
                oldType: "TEXT");

            migrationBuilder.AddColumn<string>(
                name: "Concept",
                table: "Cargos",
                type: "TEXT",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "Description",
                table: "Cargos",
                type: "TEXT",
                nullable: true);

            // Los cargos que ya había son todos de cuota.
            migrationBuilder.Sql("UPDATE Cargos SET Concept = 'cuota' WHERE Concept = ''");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Concept",
                table: "Cargos");

            migrationBuilder.DropColumn(
                name: "Description",
                table: "Cargos");

            migrationBuilder.AlterColumn<Guid>(
                name: "PeriodoId",
                table: "Cargos",
                type: "TEXT",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"),
                oldClrType: typeof(Guid),
                oldType: "TEXT",
                oldNullable: true);
        }
    }
}
