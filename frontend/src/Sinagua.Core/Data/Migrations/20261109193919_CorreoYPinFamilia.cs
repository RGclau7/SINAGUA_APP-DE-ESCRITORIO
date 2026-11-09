using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Sinagua.Core.Data.Migrations
{
    /// <inheritdoc />
    public partial class CorreoYPinFamilia : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Email",
                table: "Familias",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "PinSentAt",
                table: "Familias",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Email",
                table: "Familias");

            migrationBuilder.DropColumn(
                name: "PinSentAt",
                table: "Familias");
        }
    }
}
