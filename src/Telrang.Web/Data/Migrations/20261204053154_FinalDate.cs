using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Telrang.Web.Data.Migrations;

/// <inheritdoc />
public partial class FinalDate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AddColumn<string>(
            name: "FinalJson",
            table: "Polls",
            type: "TEXT",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "FinalMailDueAt",
            table: "Polls",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<long>(
            name: "FinalMailedAt",
            table: "Polls",
            type: "INTEGER",
            nullable: true);

        migrationBuilder.AddColumn<int>(
            name: "FinalSeq",
            table: "Polls",
            type: "INTEGER",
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
