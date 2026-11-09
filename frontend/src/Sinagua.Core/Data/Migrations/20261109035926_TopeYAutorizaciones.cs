using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class TopeYAutorizaciones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsPending",
                table: "Users",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "AutorizacionId",
                table: "Gastos",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "TopeEgresoCents",
                table: "Ajustes",
                type: "INTEGER",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsPending",
                table: "Users");

            migrationBuilder.DropColumn(
                name: "AutorizacionId",
                table: "Gastos");

            migrationBuilder.DropColumn(
                name: "TopeEgresoCents",
                table: "Ajustes");
        }
    }
}
