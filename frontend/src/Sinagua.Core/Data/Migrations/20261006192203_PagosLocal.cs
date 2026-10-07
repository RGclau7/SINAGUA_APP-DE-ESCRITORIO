using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class PagosLocal : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "Pagos",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    FamiliaId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ViviendaId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CobradorId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CobradorName = table.Column<string>(type: "TEXT", nullable: true),
                    Folio = table.Column<string>(type: "TEXT", nullable: false),
                    TotalCents = table.Column<long>(type: "INTEGER", nullable: false),
                    PaidAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LinesJson = table.Column<string>(type: "TEXT", nullable: false),
                    CreatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    VoidedAt = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    VoidedBy = table.Column<Guid>(type: "TEXT", nullable: true),
                    VoidReason = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Pagos", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Pagos_FamiliaId",
                table: "Pagos",
                column: "FamiliaId");

            migrationBuilder.CreateIndex(
                name: "IX_Pagos_Folio",
                table: "Pagos",
                column: "Folio");

            // Se vuelve a descargar todo para recibir los pagos (los appliers son idempotentes).
            migrationBuilder.Sql("UPDATE Settings SET Value = '0' WHERE Key = 'sync.pull_cursor'");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "Pagos");
        }
    }
}
