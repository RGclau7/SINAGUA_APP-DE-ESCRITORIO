using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class AsignacionesLocal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Asignaciones",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CobradorId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ViviendaId = table.Column<Guid>(type: "TEXT", nullable: false),
                    StartsOn = table.Column<string>(type: "TEXT", nullable: false),
                    EndsOn = table.Column<string>(type: "TEXT", nullable: true),
                    ServerUpdatedAt = table.Column<string>(type: "TEXT", nullable: true),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Asignaciones", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Asignaciones_CobradorId_EndsOn",
                table: "Asignaciones",
                columns: new[] { "CobradorId", "EndsOn" });

            migrationBuilder.CreateIndex(
                name: "IX_Asignaciones_ViviendaId",
                table: "Asignaciones",
                column: "ViviendaId");

            // Se vuelve a descargar todo para recibir las asignaciones (los appliers son idempotentes).
            migrationBuilder.Sql("UPDATE Settings SET Value = '0' WHERE Key = 'sync.pull_cursor'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Asignaciones");
        }
    }
}
