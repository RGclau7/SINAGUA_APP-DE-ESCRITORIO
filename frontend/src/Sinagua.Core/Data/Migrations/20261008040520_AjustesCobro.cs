using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AjustesCobro : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Cobradores",
                table: "Pagos",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CuotaEspecialCents",
                table: "Familias",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "Ajustes",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CommunityName = table.Column<string>(type: "TEXT", nullable: false),
                    MultaCents = table.Column<long>(type: "INTEGER", nullable: false),
                    MultaDiaLimite = table.Column<int>(type: "INTEGER", nullable: false),
                    MesesAdelanto = table.Column<int>(type: "INTEGER", nullable: false),
                    CobradoresJson = table.Column<string>(type: "TEXT", nullable: false),
                    CuotasJson = table.Column<string>(type: "TEXT", nullable: false),
                    ServerUpdatedAt = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Ajustes", x => x.Id);
                });

            // Se vuelve a descargar todo para recibir los ajustes y las cuotas especiales.
            migrationBuilder.Sql("UPDATE Settings SET Value = '0' WHERE Key = 'sync.pull_cursor'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Ajustes");

            migrationBuilder.DropColumn(
                name: "Cobradores",
                table: "Pagos");

            migrationBuilder.DropColumn(
                name: "CuotaEspecialCents",
                table: "Familias");
        }
    }
}
