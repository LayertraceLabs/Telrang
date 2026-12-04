using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Telrang.Web.Data.PostgresMigrations;

/// <inheritdoc />
public partial class FinalDate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FinalJson",
            table: "Polls",
            type: "text",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "FinalMailDueAt",
            table: "Polls",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "FinalMailedAt",
            table: "Polls",
            type: "bigint",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "FinalSeq",
            table: "Polls",
            type: "integer",
            nullable: false,
            defaultValue: 0);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropColumn(
            name: "FinalJson",
            table: "Polls");

        migrationBuilder.DropColumn(
            name: "FinalMailDueAt",
            table: "Polls");

        migrationBuilder.DropColumn(
            name: "FinalMailedAt",
            table: "Polls");

        migrationBuilder.DropColumn(
            name: "FinalSeq",
            table: "Polls");
    }
}
