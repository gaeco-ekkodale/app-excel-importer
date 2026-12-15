using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.ExcelImporter.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProjectionContentHash : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "content_hash",
                table: "usecase_use_case",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "content_hash",
                table: "guideline_guideline",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AlterColumn<string>(
                name: "content_hash",
                table: "guideline_classification",
                type: "text",
                nullable: false,
                defaultValue: "",
                oldClrType: typeof(string),
                oldType: "text",
                oldNullable: true);

            migrationBuilder.AddColumn<string>(
                name: "content_hash",
                table: "access_user_group",
                type: "text",
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "content_hash",
                table: "access_classification_rights",
                type: "text",
                nullable: false,
                defaultValue: "");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "content_hash",
                table: "usecase_use_case");

            migrationBuilder.DropColumn(
                name: "content_hash",
                table: "guideline_guideline");

            migrationBuilder.DropColumn(
                name: "content_hash",
                table: "access_user_group");

            migrationBuilder.DropColumn(
                name: "content_hash",
                table: "access_classification_rights");

            migrationBuilder.AlterColumn<string>(
                name: "content_hash",
                table: "guideline_classification",
                type: "text",
                nullable: true,
                oldClrType: typeof(string),
                oldType: "text");
        }
    }
}
