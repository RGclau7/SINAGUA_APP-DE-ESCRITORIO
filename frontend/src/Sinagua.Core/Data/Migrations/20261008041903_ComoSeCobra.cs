using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class ComoSeCobra : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.RenameColumn(
                name: "MultaDiaLimite",
                table: "Ajustes",
                newName: "PeriodicidadMeses");

            migrationBuilder.AddColumn<int>(
                name: "Meses",
                table: "Periodos",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<int>(
                name: "Meses",
                table: "Cargos",
                type: "INTEGER",
                nullable: false,
                defaultValue: 1);

            migrationBuilder.AddColumn<bool>(
                name: "CobroFueraDeDias",
                table: "Ajustes",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<long>(
                name: "CuotaCents",
                table: "Ajustes",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "DiasPagoJson",
                table: "Ajustes",
                type: "TEXT",
                nullable: false,
                defaultValue: "[1,2,3,4,5,6,7,8,9,10]");

            // La columna del día límite pasó a ser la periodicidad: se cobra cada mes hasta que llegue lo del servidor.
            migrationBuilder.Sql("UPDATE Ajustes SET PeriodicidadMeses = 1");

            // Se vuelve a descargar todo para recibir cómo se cobra y los periodos de varios meses.
            migrationBuilder.Sql("UPDATE Settings SET Value = '0' WHERE Key = 'sync.pull_cursor'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Meses",
                table: "Periodos");

            migrationBuilder.DropColumn(
                name: "Meses",
                table: "Cargos");

            migrationBuilder.DropColumn(
                name: "CobroFueraDeDias",
                table: "Ajustes");

            migrationBuilder.DropColumn(
                name: "CuotaCents",
                table: "Ajustes");

            migrationBuilder.DropColumn(
                name: "DiasPagoJson",
                table: "Ajustes");

            migrationBuilder.RenameColumn(
                name: "PeriodicidadMeses",
                table: "Ajustes",
                newName: "MultaDiaLimite");
        }
    }
}
